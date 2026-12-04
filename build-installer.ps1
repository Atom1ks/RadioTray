$ErrorActionPreference = 'Stop'

$compiler = (Get-Command 'ISCC.exe' -ErrorAction SilentlyContinue | Select-Object -First 1).Source

if (-not $compiler) {
    $installDirectories = @($env:ProgramFiles, ${env:ProgramFiles(x86)}, (Join-Path $env:LOCALAPPDATA 'Programs')) | Where-Object { $_ }
    foreach ($directory in $installDirectories) {
        $candidate = Join-Path $directory 'Inno Setup 6\ISCC.exe'
        if (Test-Path $candidate) {
            $compiler = $candidate
            break
        }
    }
}

if (-not $compiler) {
    throw 'Inno Setup 6 Compiler (ISCC.exe) was not found. Install Inno Setup 6 or add ISCC.exe to PATH.'
}

& dotnet publish (Join-Path $PSScriptRoot 'RadioTray.csproj') -c Release -r win-x64 --self-contained true
if ($LASTEXITCODE -ne 0) {
    throw 'Application publishing failed.'
}

& $compiler (Join-Path $PSScriptRoot 'setup.iss')
if ($LASTEXITCODE -ne 0) {
    throw 'Installer compilation failed.'
}