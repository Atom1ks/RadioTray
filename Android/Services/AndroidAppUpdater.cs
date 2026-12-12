using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Provider;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace RadioTray.Android.Services;

internal sealed record AndroidAppRelease(Version Version, Uri ApkUrl, string? Sha256);
internal readonly record struct AndroidUpdateDownloadProgress(long BytesReceived, long? TotalBytes);

internal static class AndroidAppUpdater
{
    private const string LatestReleaseUrl = "https://api.github.com/repos/Atom1ks/RadioTray/releases/latest";
    private const string ApkFileName = "RadioTray-Android.apk";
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
        using var response = await Http.GetAsync(LatestReleaseUrl, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            throw new InvalidOperationException("Публичный GitHub-релиз RadioTray не найден.");
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: timeout.Token);
        var root = document.RootElement;
        var tag = root.TryGetProperty("tag_name", out var tagElement) ? tagElement.GetString() : null;
        var versionText = tag?.TrimStart('v', 'V');
        if (!Version.TryParse(versionText, out var version))
            throw new InvalidDataException("В GitHub-релизе указана некорректная версия.");
        if (version <= currentVersion) return null;

        if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("В GitHub-релизе нет файлов.");

        var asset = assets.EnumerateArray().FirstOrDefault(item =>
            item.TryGetProperty("name", out var name) &&
            string.Equals(name.GetString(), ApkFileName, StringComparison.OrdinalIgnoreCase));
        if (asset.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException($"В последнем GitHub-релизе отсутствует {ApkFileName}.");

        var urlText = asset.TryGetProperty("browser_download_url", out var urlElement) ? urlElement.GetString() : null;
        if (!Uri.TryCreate(urlText, UriKind.Absolute, out var apkUrl) || apkUrl.Scheme != Uri.UriSchemeHttps)
            throw new InvalidDataException("В релизе указан некорректный адрес APK.");

        if (asset.TryGetProperty("size", out var sizeElement) &&
            sizeElement.TryGetInt64(out var size) && (size <= 0 || size > MaximumApkSize))
            throw new InvalidDataException("Размер APK превышает допустимый предел.");

        return new AndroidAppRelease(version, apkUrl, ReadSha256(asset));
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