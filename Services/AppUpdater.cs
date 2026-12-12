using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

namespace RadioTray;

internal sealed record AppRelease(Version Version, Uri InstallerUrl, string? Sha256, DateTimeOffset? PublishedAt);
internal sealed record InstallerDownloadProgress(long BytesReceived, long? TotalBytes);
internal sealed record AppUpdateCheckResult(AppRelease? Release, AppRelease? LatestRelease, bool IsUpToDate, string? Error);

internal static class AppUpdater
{
    private const string ReleasesUrl = "https://api.github.com/repos/Atom1ks/RadioTray/releases?per_page=100";
    private const string ReleasesFeedUrl = "https://github.com/Atom1ks/RadioTray/releases.atom";
    private const string InstallerFileName = "RadioTray-Setup.exe";
    private const long MaximumInstallerSize = 256L * 1024 * 1024;
    private static readonly HttpClient Http = CreateHttpClient();
    private static readonly object StartupCheckLock = new();
    private static Task<AppUpdateCheckResult>? startupCheckTask;

    internal static Version CurrentVersion => NormalizeVersion(
        Assembly.GetEntryAssembly()?.GetName().Version ?? new Version(1, 0, 0, 0));

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("RadioTray", "1.0"));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    internal static async Task<AppRelease> GetLatestReleaseAsync(CancellationToken cancellationToken = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        using var response = await Http.GetAsync(ReleasesUrl, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        if (response.StatusCode == System.Net.HttpStatusCode.Forbidden && await IsRateLimitedAsync(response, timeout.Token))
            return await GetLatestReleaseFromFeedAsync(timeout.Token);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            throw new InvalidOperationException("GitHub Releases не найдены или репозиторий недоступен. Для автообновления нужен публичный релиз с установщиком.");
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: timeout.Token);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("GitHub вернул некорректный список релизов.");

        foreach (var release in root.EnumerateArray())
        {
            if (release.TryGetProperty("prerelease", out var prereleaseElement) && prereleaseElement.ValueKind == JsonValueKind.True)
                continue;
            if (!release.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
                continue;

            var asset = assets.EnumerateArray().FirstOrDefault(item =>
                item.TryGetProperty("name", out var name) &&
                string.Equals(name.GetString(), InstallerFileName, StringComparison.OrdinalIgnoreCase));
            if (asset.ValueKind != JsonValueKind.Object)
                continue;

            var tag = release.TryGetProperty("tag_name", out var tagElement) ? tagElement.GetString() : null;
            if (string.IsNullOrWhiteSpace(tag) || !TryParseVersion(tag, out var version))
                throw new InvalidDataException("В GitHub Release указана некорректная версия.");

            var downloadUrlText = asset.TryGetProperty("browser_download_url", out var urlElement) ? urlElement.GetString() : null;
            if (!Uri.TryCreate(downloadUrlText, UriKind.Absolute, out var downloadUrl) || downloadUrl.Scheme != Uri.UriSchemeHttps)
                throw new InvalidDataException("В релизе указан некорректный адрес установщика.");

            var sha256 = ReadSha256(asset);
            var publishedAt = release.TryGetProperty("published_at", out var publishedAtElement) &&
                publishedAtElement.TryGetDateTimeOffset(out var parsedPublishedAt)
                    ? parsedPublishedAt
                    : (DateTimeOffset?)null;
            return new AppRelease(version, downloadUrl, sha256, publishedAt);
        }

        throw new InvalidDataException("В опубликованных GitHub Release отсутствует файл RadioTray-Setup.exe.");
    }

    private static async Task<bool> IsRateLimitedAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.Headers.TryGetValues("X-RateLimit-Remaining", out var remaining) && remaining.FirstOrDefault() == "0")
            return true;

        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        return body.Contains("rate limit", StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<AppRelease> GetLatestReleaseFromFeedAsync(CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, ReleasesFeedUrl);
        request.Headers.Accept.Clear();
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/atom+xml"));
        using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var reader = XmlReader.Create(stream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = 1_000_000
        });
        var document = XDocument.Load(reader);
        XNamespace atomNamespace = "http://www.w3.org/2005/Atom";
        var candidates = new List<(Version Version, Uri InstallerUrl, DateTimeOffset? PublishedAt)>();

        foreach (var entry in document.Root?.Elements(atomNamespace + "entry") ?? Enumerable.Empty<XElement>())
        {
            var tag = entry.Element(atomNamespace + "id")?.Value
                .Split('/', StringSplitOptions.RemoveEmptyEntries)
                .LastOrDefault();
            if (string.IsNullOrWhiteSpace(tag) || !TryParseVersion(tag, out var version))
                continue;

            var installerUrl = new Uri($"https://github.com/Atom1ks/RadioTray/releases/download/{Uri.EscapeDataString(tag)}/{InstallerFileName}");
            var publishedText = entry.Element(atomNamespace + "published")?.Value ?? entry.Element(atomNamespace + "updated")?.Value;
            var publishedAt = DateTimeOffset.TryParse(publishedText, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsedPublishedAt)
                ? parsedPublishedAt
                : (DateTimeOffset?)null;
            candidates.Add((version, installerUrl, publishedAt));
        }

        foreach (var candidate in candidates.OrderByDescending(candidate => candidate.Version))
        {
            using var installerRequest = new HttpRequestMessage(HttpMethod.Head, candidate.InstallerUrl);
            using var installerResponse = await Http.SendAsync(installerRequest, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (installerResponse.StatusCode == System.Net.HttpStatusCode.NotFound)
                continue;

            installerResponse.EnsureSuccessStatusCode();
            return new AppRelease(candidate.Version, candidate.InstallerUrl, null, candidate.PublishedAt);
        }

        throw new InvalidDataException("В ленте GitHub Releases не найден Windows-установщик RadioTray-Setup.exe.");
    }

    internal static bool IsNewer(AppRelease release) => release.Version > CurrentVersion;

    internal static Task<AppUpdateCheckResult> CheckForUpdatesAtStartupAsync()
    {
        lock (StartupCheckLock)
            return startupCheckTask ??= CheckForUpdatesAtStartupCoreAsync();
    }

    private static async Task<AppUpdateCheckResult> CheckForUpdatesAtStartupCoreAsync()
    {
        try
        {
            var release = await GetLatestReleaseAsync().ConfigureAwait(false);
            var isNewer = IsNewer(release);
            return new AppUpdateCheckResult(isNewer ? release : null, release, !isNewer, null);
        }
        catch (Exception ex)
        {
            return new AppUpdateCheckResult(null, null, false, ex.Message);
        }
    }

    internal static async Task<string> DownloadInstallerAsync(
        AppRelease release,
        IProgress<InstallerDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(10));
        using var response = await Http.GetAsync(release.InstallerUrl, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        response.EnsureSuccessStatusCode();
        var contentLength = response.Content.Headers.ContentLength;
        if (contentLength > MaximumInstallerSize)
            throw new InvalidDataException("Размер установщика превышает допустимый предел.");
        if (contentLength <= 0) contentLength = null;

        var destination = Path.Combine(Path.GetTempPath(), $"RadioTray-Setup-{release.Version}.exe");
        try
        {
            await using var source = await response.Content.ReadAsStreamAsync(timeout.Token);
            await using var output = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
            using var hash = release.Sha256 == null ? null : IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[81920];
            long totalBytes = 0;
            int bytesRead;
            while ((bytesRead = await source.ReadAsync(buffer.AsMemory(), timeout.Token)) > 0)
            {
                totalBytes += bytesRead;
                if (totalBytes > MaximumInstallerSize)
                    throw new InvalidDataException("Размер установщика превышает допустимый предел.");
                hash?.AppendData(buffer, 0, bytesRead);
                await output.WriteAsync(buffer.AsMemory(0, bytesRead), timeout.Token);
                progress?.Report(new InstallerDownloadProgress(totalBytes, contentLength));
            }

            await output.FlushAsync(timeout.Token);
            if (totalBytes < 1024)
                throw new InvalidDataException("Скачанный файл слишком мал и не похож на установщик.");
            if (hash != null && !CryptographicOperations.FixedTimeEquals(Convert.FromHexString(release.Sha256!), hash.GetHashAndReset()))
                throw new InvalidDataException("Контрольная сумма установщика не совпадает с опубликованной в GitHub.");
        }
        catch
        {
            try { File.Delete(destination); }
            catch { }
            throw;
        }

        await using (var installer = new FileStream(destination, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            if (installer.ReadByte() != 'M' || installer.ReadByte() != 'Z')
            {
                File.Delete(destination);
                throw new InvalidDataException("Скачанный файл не является Windows-установщиком.");
            }
        }

        return destination;
    }

    internal static Process StartInstaller(string installerPath)
    {
        return Process.Start(new ProcessStartInfo(installerPath)
        {
            Arguments = "/SP- /VERYSILENT /SUPPRESSMSGBOXES /NORESTART",
            UseShellExecute = true
        }) ?? throw new InvalidOperationException("Не удалось запустить установщик обновления.");
    }

    internal static void StartUpdateProgress(string installerPath, int parentProcessId)
    {
        var executablePath = Environment.ProcessPath
            ?? throw new InvalidOperationException("Не удалось определить путь к RadioTray.exe.");
        var startInfo = new ProcessStartInfo(executablePath);
        startInfo.ArgumentList.Add("--install-update");
        startInfo.ArgumentList.Add(installerPath);
        startInfo.ArgumentList.Add(parentProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (Process.Start(startInfo) == null)
            throw new InvalidOperationException("Не удалось открыть окно установки обновления.");
    }

    private static bool TryParseVersion(string tag, out Version version)
    {
        var value = tag.Trim();
        if (value.StartsWith('v') || value.StartsWith('V')) value = value[1..];
        if (Version.TryParse(value, out var parsed))
        {
            version = NormalizeVersion(parsed);
            return true;
        }

        version = new Version(0, 0, 0, 0);
        return false;
    }

    private static Version NormalizeVersion(Version version) =>
        new(version.Major, version.Minor, Math.Max(version.Build, 0), Math.Max(version.Revision, 0));

    private static string? ReadSha256(JsonElement asset)
    {
        if (!asset.TryGetProperty("digest", out var digestElement) || digestElement.ValueKind != JsonValueKind.String)
            return null;

        var digest = digestElement.GetString();
        if (string.IsNullOrWhiteSpace(digest)) return null;
        const string prefix = "sha256:";
        if (!digest.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Для установщика опубликована неподдерживаемая контрольная сумма.");

        var value = digest[prefix.Length..];
        try
        {
            if (Convert.FromHexString(value).Length != 32)
                throw new InvalidDataException("В релизе указана некорректная контрольная сумма установщика.");
        }
        catch (FormatException ex)
        {
            throw new InvalidDataException("В релизе указана некорректная контрольная сумма установщика.", ex);
        }

        return value;
    }
}