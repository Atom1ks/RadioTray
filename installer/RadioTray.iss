#ifndef MyAppVersion
#define MyAppVersion "1.0.2"
#endif

[Setup]
AppId={{A7B39C48-6B47-4E80-9F54-4C3D7C2C12D1}
AppName=RadioTray
AppVersion={#MyAppVersion}
AppVerName=RadioTray {#MyAppVersion}
AppPublisher=Atom1ks
DefaultDirName={autopf}\RadioTray
DefaultGroupName=RadioTray
DisableProgramGroupPage=yes
UninstallDisplayName=RadioTray version {#MyAppVersion}
PrivilegesRequired=admin
ArchitecturesAllowed=x64
ArchitecturesInstallIn64BitMode=x64
OutputDir=..\Output
OutputBaseFilename=RadioTray-Setup
SetupIconFile=..\Assets\radio.ico
WizardStyle=modern stellar includetitlebar hidebevels
WizardBackColor=#101216
Compression=lzma2/ultra64
SolidCompression=yes
CloseApplications=force
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"

[Tasks]
Name: "desktopicon"; Description: "Создать значок на рабочем столе"; GroupDescription: "Дополнительные задачи:"; Flags: unchecked

[Files]
Source: "..\Output\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\RadioTray"; Filename: "{app}\RadioTray.exe"; WorkingDir: "{app}"; IconFilename: "{app}\Assets\radio.ico"
Name: "{autodesktop}\RadioTray"; Filename: "{app}\RadioTray.exe"; WorkingDir: "{app}"; IconFilename: "{app}\Assets\radio.ico"; Tasks: desktopicon

[Run]
Filename: "{app}\RadioTray.exe"; Description: "Запустить RadioTray"; Flags: nowait postinstall