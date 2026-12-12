using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Provider;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

namespace RadioTray.Android.Services;

internal sealed record AndroidAppRelease(Version Version, Uri ApkUrl, string? Sha256);
internal readonly record struct AndroidUpdateDownloadProgress(long BytesReceived, long? TotalBytes);

internal static class AndroidAppUpdater
{
    private const string ReleasesUrl = "https://api.github.com/repos/Atom1ks/RadioTray/releases?per_page=100";
    private const string ReleasesFeedUrl = "https://github.com/Atom1ks/RadioTray/releases.atom";
    private const string ApkFileName = "RadioTray-Android.apk";
    private const string InstallStatusAction = "RadioTray.InstallStatus";
    private const long MaximumApkSize = 256L * 1024 * 1024;
    private static readonly HttpClient Http = CreateHttpClient();

    public static Version GetInstalledVersion(Context context)
    {
        var packageName = context.PackageName;
        if (string.IsNullOrWhiteSpace(packageName))
            throw new InvalidOperationException("Не удалось определить имя пакета RadioTray.");

        var packageInfo = context.PackageManager!.GetPackageInfo(packageName, 0);
        if (!Version.TryParse(packageInfo?.VersionName, out var version))
            throw new InvalidDataException("Не удалось определить установленную версию RadioTray.");

        return version;
    }

    public static async Task<AndroidAppRelease?> CheckForUpdateAsync(
        Version currentVersion,
        CancellationToken cancellationToken = default)
    {
        return await GetLatestReleaseAsync(currentVersion, cancellationToken);
    }

    public static async Task<string> DownloadApkAsync(
        Context context,
        AndroidAppRelease release,
        IProgress<AndroidUpdateDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(10));
        using var response = await Http.GetAsync(release.ApkUrl, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        response.EnsureSuccessStatusCode();

        var contentLength = response.Content.Headers.ContentLength;
        if (contentLength is > MaximumApkSize)
            throw new InvalidDataException("Размер APK превышает допустимый предел.");
        if (contentLength <= 0) contentLength = null;

        var updateDirectory = Path.Combine(context.CacheDir!.AbsolutePath, "updates");
        Directory.CreateDirectory(updateDirectory);
        var apkPath = Path.Combine(updateDirectory, $"RadioTray-{release.Version}.apk");
        var temporaryPath = apkPath + ".download";

        try
        {
            await using var source = await response.Content.ReadAsStreamAsync(timeout.Token);
            var buffer = new byte[81920];
            long bytesReceived = 0;
            await using (var destination = new FileStream(
                             temporaryPath,
                             FileMode.Create,
                             FileAccess.Write,
                             FileShare.None,
                             81920,
                             FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                int bytesRead;
                while ((bytesRead = await source.ReadAsync(buffer, timeout.Token)) > 0)
                {
                    bytesReceived += bytesRead;
                    if (bytesReceived > MaximumApkSize)
                        throw new InvalidDataException("Размер APK превышает допустимый предел.");

                    await destination.WriteAsync(buffer.AsMemory(0, bytesRead), timeout.Token);
                    progress?.Report(new AndroidUpdateDownloadProgress(bytesReceived, contentLength));
                }

                if (contentLength.HasValue && bytesReceived != contentLength.Value)
                    throw new InvalidDataException("Загрузка APK завершилась не полностью.");

                await destination.FlushAsync(timeout.Token);
            }

            await VerifyApkHashAsync(temporaryPath, release.Sha256, timeout.Token);
            File.Move(temporaryPath, apkPath, true);
            return apkPath;
        }
        catch
        {
            if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
            throw;
        }
    }

    public static async Task<bool> TryInstallApkAsync(Activity activity, string apkPath)
    {
        if (!File.Exists(apkPath))
            throw new FileNotFoundException("Скачанный APK не найден.", apkPath);

        if (OperatingSystem.IsAndroidVersionAtLeast(26) &&
            !activity.PackageManager!.CanRequestPackageInstalls())
        {
            var permissionIntent = new Intent(Settings.ActionManageUnknownAppSources);
            permissionIntent.SetData(global::Android.Net.Uri.Parse($"package:{activity.PackageName}"));
            activity.StartActivity(permissionIntent);
            return false;
        }

        var packageInstaller = activity.PackageManager!.PackageInstaller;
        var sessionParams = new PackageInstaller.SessionParams(PackageInstallMode.FullInstall);
        sessionParams.SetAppPackageName(activity.PackageName);
        var sessionId = packageInstaller.CreateSession(sessionParams);

        try
        {
            using var session = packageInstaller.OpenSession(sessionId);
            await using var source = new FileStream(
                apkPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                81920,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
            using (var destination = session.OpenWrite(ApkFileName, 0, source.Length))
            {
                await source.CopyToAsync(destination);
                session.Fsync(destination);
            }

            var installIntent = new Intent(activity, typeof(MainActivity));
            installIntent.SetAction(InstallStatusAction);
            installIntent.AddFlags(ActivityFlags.ClearTop | ActivityFlags.SingleTop);
            var pendingIntentFlags = PendingIntentFlags.UpdateCurrent;
            if (OperatingSystem.IsAndroidVersionAtLeast(31))
                pendingIntentFlags |= PendingIntentFlags.Mutable;

            var pendingIntent = PendingIntent.GetActivity(
                activity,
                sessionId,
                installIntent,
                pendingIntentFlags);
            session.Commit(pendingIntent!.IntentSender);
            return true;
        }
        catch
        {
            packageInstaller.AbandonSession(sessionId);
            throw;
        }
    }

    public static void HandleInstallIntent(Activity activity, Intent? intent)
    {
        if (intent == null || !string.Equals(intent.Action, InstallStatusAction, StringComparison.Ordinal)) return;
        if (intent.GetIntExtra(PackageInstaller.ExtraStatus, int.MinValue) !=
            (int)PackageInstallStatus.PendingUserAction)
            return;

        var confirmationIntent = OperatingSystem.IsAndroidVersionAtLeast(33)
            ? intent.GetParcelableExtra(Intent.ExtraIntent, Java.Lang.Class.FromType(typeof(Intent))) as Intent
            : intent.GetParcelableExtra(Intent.ExtraIntent) as Intent;
        if (confirmationIntent != null)
            activity.StartActivity(confirmationIntent);
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("RadioTray-Android", "1.0"));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    private static async Task<AndroidAppRelease?> GetLatestReleaseAsync(
        Version currentVersion,
        CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        using var response = await Http.GetAsync(ReleasesUrl, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        if (response.StatusCode == System.Net.HttpStatusCode.Forbidden && await IsRateLimitedAsync(response, timeout.Token))
            return await GetLatestReleaseFromFeedAsync(currentVersion, timeout.Token);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            throw new InvalidOperationException("Публичные GitHub-релизы RadioTray не найдены.");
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
                string.Equals(name.GetString(), ApkFileName, StringComparison.OrdinalIgnoreCase));
            if (asset.ValueKind != JsonValueKind.Object)
                continue;

            var tag = release.TryGetProperty("tag_name", out var tagElement) ? tagElement.GetString() : null;
            var appRelease = CreateRelease(tag, asset);
            return appRelease.Version > currentVersion ? appRelease : null;
        }

        throw new InvalidDataException($"В опубликованных GitHub-релизах отсутствует {ApkFileName}.");
    }

    private static AndroidAppRelease CreateRelease(string? tag, JsonElement asset)
    {
        var versionText = tag?.TrimStart('v', 'V');
        if (!Version.TryParse(versionText, out var version))
            throw new InvalidDataException("В GitHub-релизе указана некорректная версия.");

        var urlText = asset.TryGetProperty("browser_download_url", out var urlElement) ? urlElement.GetString() : null;
        if (!Uri.TryCreate(urlText, UriKind.Absolute, out var apkUrl) || apkUrl.Scheme != Uri.UriSchemeHttps)
            throw new InvalidDataException("В релизе указан некорректный адрес APK.");

        if (asset.TryGetProperty("size", out var sizeElement) &&
            sizeElement.TryGetInt64(out var size) && (size <= 0 || size > MaximumApkSize))
            throw new InvalidDataException("Размер APK превышает допустимый предел.");

        return new AndroidAppRelease(version, apkUrl, ReadSha256(asset));
    }

    private static async Task<bool> IsRateLimitedAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.Headers.TryGetValues("X-RateLimit-Remaining", out var remaining) && remaining.FirstOrDefault() == "0")
            return true;

        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        return body.Contains("rate limit", StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<AndroidAppRelease?> GetLatestReleaseFromFeedAsync(
        Version currentVersion,
        CancellationToken cancellationToken)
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
        var candidates = new List<(string Tag, Version Version)>();

        foreach (var entry in document.Root?.Elements(atomNamespace + "entry") ?? Enumerable.Empty<XElement>())
        {
            var tag = entry.Element(atomNamespace + "id")?.Value
                .Split('/', StringSplitOptions.RemoveEmptyEntries)
                .LastOrDefault();
            var versionText = tag?.TrimStart('v', 'V');
            if (string.IsNullOrWhiteSpace(tag) || !Version.TryParse(versionText, out var version))
                continue;

            candidates.Add((tag, version));
        }

        foreach (var candidate in candidates.OrderByDescending(candidate => candidate.Version))
        {
            var apkUrl = new Uri($"https://github.com/Atom1ks/RadioTray/releases/download/{Uri.EscapeDataString(candidate.Tag)}/{ApkFileName}");
            using var apkRequest = new HttpRequestMessage(HttpMethod.Head, apkUrl);
            using var apkResponse = await Http.SendAsync(apkRequest, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (apkResponse.StatusCode == System.Net.HttpStatusCode.NotFound)
                continue;

            apkResponse.EnsureSuccessStatusCode();
            return candidate.Version > currentVersion
                ? new AndroidAppRelease(candidate.Version, apkUrl, null)
                : null;
        }

        throw new InvalidDataException($"В Atom-ленте GitHub не найден файл {ApkFileName}.");
    }

    private static string? ReadSha256(JsonElement asset)
    {
        if (!asset.TryGetProperty("digest", out var digestElement) || digestElement.ValueKind != JsonValueKind.String)
            return null;

        var digest = digestElement.GetString();
        if (string.IsNullOrWhiteSpace(digest)) return null;
        const string prefix = "sha256:";
        if (!digest.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("В релизе указан неподдерживаемый тип контрольной суммы APK.");

        var hash = digest[prefix.Length..];
        if (hash.Length != 64 || hash.Any(character => !Uri.IsHexDigit(character)))
            throw new InvalidDataException("В релизе указана некорректная контрольная сумма APK.");

        return hash;
    }

    private static async Task VerifyApkHashAsync(string path, string? expectedHash, CancellationToken cancellationToken)
    {
        if (expectedHash == null) return;

        await using var stream = File.OpenRead(path);
        var actualHash = Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken));
        if (!actualHash.Equals(expectedHash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Контрольная сумма скачанного APK не совпадает с релизом.");
    }
}