using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ExpenseApp.Classes;

public enum UpdateCheckStatus
{
    UpToDate,
    UpdateAvailable,
    ManifestNotFound,
    AppNotFound,
    InvalidVersion
}

public sealed record UpdateCheckResult(
    UpdateCheckStatus Status,
    bool IsUpdateAvailable,
    string LatestVersion,
    int? LatestVersionCode,
    string ReleaseName,
    string ReleaseNotes,
    DateTimeOffset? PublishedAt,
    string ReleaseUrl,
    string? ApkDownloadUrl,
    string? ApkFileName,
    long? ApkSizeBytes,
    string? ApkSha256);

public sealed record UpdateDownloadProgress(long BytesReceived, long? TotalBytes)
{
    public double? Fraction => TotalBytes is > 0
        ? Math.Clamp((double)BytesReceived / TotalBytes.Value, 0d, 1d)
        : null;
}

/// <summary>
/// منطق التحقق من التحديثات المركزية عبر MelkiApps-Releases وتنزيل ملف APK مع التحقق الأمني من HTTPS والحجم وبصمة SHA-256.
/// </summary>
public static class UpdateCheckerLogic
{
    public const string CentralReleasesUrl = "https://raw.githubusercontent.com/smailmelki/MelkiApps-Releases/main/releases.json";
    public const string DefaultReleasesPageUrl = "https://github.com/smailmelki/MelkiApps-Releases/releases";
    public const string ExpenseAppKey = "expenseapp";

    private static readonly HttpClient ApiClient = new() { Timeout = TimeSpan.FromSeconds(15) };
    private static readonly HttpClient DownloadClient = new() { Timeout = TimeSpan.FromMinutes(10) };

    public static async Task<UpdateCheckResult> CheckAsync(
        string currentVersion,
        int? currentVersionCode = null,
        string appKey = ExpenseAppKey,
        HttpClient? httpClient = null,
        CancellationToken cancellationToken = default)
    {
        var client = httpClient ?? ApiClient;
        string separator = CentralReleasesUrl.Contains('?') ? "&" : "?";
        string freshUrl = $"{CentralReleasesUrl}{separator}t={DateTimeOffset.UtcNow.ToUnixTimeSeconds()}";

        using var request = new HttpRequestMessage(HttpMethod.Get, freshUrl);
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("ExpenseApp", GetSafeUserAgentVersion(currentVersion)));
        request.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true, NoStore = true };

        using var response = await client.SendAsync(request, cancellationToken);

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return new UpdateCheckResult(
                UpdateCheckStatus.ManifestNotFound,
                false,
                string.Empty,
                null,
                string.Empty,
                string.Empty,
                null,
                DefaultReleasesPageUrl,
                null,
                null,
                null,
                null);
        }

        if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
        {
            throw new HttpRequestException("Rate limit exceeded", null, response.StatusCode);
        }

        response.EnsureSuccessStatusCode();

        var jsonContent = await response.Content.ReadAsStringAsync(cancellationToken);
        return ParseCentralReleasesJson(jsonContent, appKey, currentVersion, currentVersionCode);
    }

    public static UpdateCheckResult ParseCentralReleasesJson(
        string jsonContent,
        string appKey,
        string currentVersion,
        int? currentVersionCode = null)
    {
        if (string.IsNullOrWhiteSpace(jsonContent))
            throw new JsonException("Central releases manifest is empty.");

        using var doc = JsonDocument.Parse(jsonContent);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            throw new JsonException("Central releases manifest root must be an object.");

        if (!root.TryGetProperty("apps", out var appsElement) || appsElement.ValueKind != JsonValueKind.Object)
            throw new JsonException("Central releases manifest does not contain an apps object.");

        if (!TryGetPropertyIgnoreCase(appsElement, appKey, out var appElement) || appElement.ValueKind != JsonValueKind.Object)
        {
            return new UpdateCheckResult(
                UpdateCheckStatus.AppNotFound,
                false,
                string.Empty,
                null,
                string.Empty,
                string.Empty,
                null,
                DefaultReleasesPageUrl,
                null,
                null,
                null,
                null);
        }

        string latestVersion = (TryGetString(appElement, "version") ?? string.Empty).Trim();
        int? latestVersionCode = appElement.TryGetProperty("versionCode", out var vcEl) && vcEl.TryGetInt32(out int vc)
            ? vc
            : null;

        string releaseName = TryGetString(appElement, "releaseName") ?? string.Empty;
        if (string.IsNullOrWhiteSpace(releaseName))
            releaseName = string.IsNullOrWhiteSpace(latestVersion) ? appKey : $"v{latestVersion}";

        string releaseNotes = (TryGetString(appElement, "releaseNotes") ?? string.Empty).Trim();
        string? rawReleaseUrl = TryGetString(appElement, "releaseUrl");
        string releaseUrl = IsSafeHttpsUrl(rawReleaseUrl) ? rawReleaseUrl!.Trim() : DefaultReleasesPageUrl;

        DateTimeOffset? publishedAt = null;
        if (appElement.TryGetProperty("publishedAt", out var pubElement) &&
            pubElement.ValueKind == JsonValueKind.String &&
            DateTimeOffset.TryParse(pubElement.GetString(), out var parsedDate))
        {
            publishedAt = parsedDate;
        }

        string? apkUrl = null;
        string? apkFileName = null;
        long? apkSizeBytes = null;
        string? apkSha256 = null;

        if (appElement.TryGetProperty("apk", out var apkElement) && apkElement.ValueKind == JsonValueKind.Object)
        {
            string? rawApkUrl = TryGetString(apkElement, "downloadUrl");
            if (IsSafeHttpsUrl(rawApkUrl))
                apkUrl = rawApkUrl!.Trim();

            string? rawFileName = TryGetString(apkElement, "fileName");
            if (!string.IsNullOrWhiteSpace(rawFileName))
                apkFileName = SanitizeFileName(rawFileName);

            if (apkElement.TryGetProperty("sizeBytes", out var sizeEl) && sizeEl.TryGetInt64(out long size) && size > 0)
                apkSizeBytes = size;

            string? sha = TryGetString(apkElement, "sha256");
            if (!string.IsNullOrWhiteSpace(sha))
                apkSha256 = NormalizeSha256(sha);
        }

        if (string.IsNullOrWhiteSpace(latestVersion))
        {
            return new UpdateCheckResult(
                UpdateCheckStatus.InvalidVersion,
                false,
                string.Empty,
                latestVersionCode,
                releaseName,
                releaseNotes,
                publishedAt,
                releaseUrl,
                apkUrl,
                apkFileName,
                apkSizeBytes,
                apkSha256);
        }

        var latest = NormalizeVersion(latestVersion);
        var current = NormalizeVersion(currentVersion);
        if (latest is null || current is null)
        {
            return new UpdateCheckResult(
                UpdateCheckStatus.InvalidVersion,
                false,
                latestVersion,
                latestVersionCode,
                releaseName,
                releaseNotes,
                publishedAt,
                releaseUrl,
                apkUrl,
                apkFileName,
                apkSizeBytes,
                apkSha256);
        }

        int versionCompare = latest.CompareTo(current);
        bool hasUpdate = versionCompare > 0 ||
                         (versionCompare == 0 && latestVersionCode is int remoteCode && currentVersionCode is int localCode && remoteCode > localCode);

        return new UpdateCheckResult(
            hasUpdate ? UpdateCheckStatus.UpdateAvailable : UpdateCheckStatus.UpToDate,
            hasUpdate,
            latestVersion,
            latestVersionCode,
            releaseName,
            releaseNotes,
            publishedAt,
            releaseUrl,
            apkUrl,
            apkFileName,
            apkSizeBytes,
            apkSha256);
    }

    public static async Task<string> DownloadApkAsync(
        string downloadUrl,
        string destinationDirectory,
        string? fileName,
        long? expectedSizeBytes,
        string? expectedSha256,
        string currentVersion = "1.0",
        IProgress<UpdateDownloadProgress>? progress = null,
        HttpClient? httpClient = null,
        CancellationToken cancellationToken = default)
    {
        if (!IsSafeHttpsUrl(downloadUrl))
            throw new ArgumentException("Invalid or non-HTTPS download URL.", nameof(downloadUrl));

        string? normalizedExpectedSha = NormalizeSha256(expectedSha256);
        if (string.IsNullOrWhiteSpace(normalizedExpectedSha))
            throw new InvalidDataException("Missing or invalid SHA-256 checksum.");

        string safeName = SanitizeFileName(string.IsNullOrWhiteSpace(fileName) ? "ExpenseApp-update.apk" : fileName);
        if (!safeName.EndsWith(".apk", StringComparison.OrdinalIgnoreCase))
            safeName += ".apk";

        Directory.CreateDirectory(destinationDirectory);
        CleanupOldFiles(destinationDirectory);

        string finalPath = Path.Combine(destinationDirectory, safeName);
        string tempPath = finalPath + ".part";

        var client = httpClient ?? DownloadClient;

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, downloadUrl.Trim());
            request.Headers.UserAgent.Add(new ProductInfoHeaderValue("ExpenseApp", GetSafeUserAgentVersion(currentVersion)));

            using var response = await client.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);

            response.EnsureSuccessStatusCode();

            long? totalBytes = response.Content.Headers.ContentLength ?? expectedSizeBytes;

            await using (var networkStream = await response.Content.ReadAsStreamAsync(cancellationToken))
            await using (var fileStream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536, useAsync: true))
            {
                var buffer = new byte[65536];
                long totalRead = 0;
                int lastReportedPercent = -1;
                var lastReportTime = DateTime.UtcNow;

                progress?.Report(new UpdateDownloadProgress(0, totalBytes));

                while (true)
                {
                    int bytesRead = await networkStream.ReadAsync(buffer, cancellationToken);
                    if (bytesRead == 0)
                        break;

                    await fileStream.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken);
                    totalRead += bytesRead;

                    var now = DateTime.UtcNow;
                    int currentPercent = totalBytes is > 0 ? (int)(totalRead * 100 / totalBytes.Value) : -1;
                    if (currentPercent != lastReportedPercent || (now - lastReportTime).TotalMilliseconds >= 120)
                    {
                        lastReportedPercent = currentPercent;
                        lastReportTime = now;
                        progress?.Report(new UpdateDownloadProgress(totalRead, totalBytes));
                    }
                }

                await fileStream.FlushAsync(cancellationToken);
                progress?.Report(new UpdateDownloadProgress(totalRead, totalBytes ?? totalRead));
            }

            var fileInfo = new FileInfo(tempPath);
            if (!fileInfo.Exists || fileInfo.Length == 0)
                throw new InvalidDataException("Downloaded update file is empty.");

            if (expectedSizeBytes is > 0 && fileInfo.Length != expectedSizeBytes.Value)
                throw new InvalidDataException("Downloaded update file size does not match expected size.");

            bool isShaValid = await VerifyFileSha256Async(tempPath, normalizedExpectedSha, cancellationToken);
            if (!isShaValid)
                throw new InvalidDataException("SHA-256 verification failed.");

            if (File.Exists(finalPath))
                File.Delete(finalPath);

            File.Move(tempPath, finalPath);
            return finalPath;
        }
        catch
        {
            TryDeleteFile(tempPath);
            throw;
        }
    }

    public static async Task<bool> VerifyFileSha256Async(
        string filePath,
        string? expectedSha256,
        CancellationToken cancellationToken = default)
    {
        string? normalizedExpected = NormalizeSha256(expectedSha256);
        if (string.IsNullOrWhiteSpace(normalizedExpected) || !File.Exists(filePath))
            return false;

        string actualSha256 = await ComputeSha256Async(filePath, cancellationToken);
        return string.Equals(actualSha256, normalizedExpected, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsSafeHttpsUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return false;

        return Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) &&
               string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
    }

    public static string? NormalizeSha256(string? sha256)
    {
        if (string.IsNullOrWhiteSpace(sha256))
            return null;

        string cleaned = sha256.Trim();
        if (cleaned.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
            cleaned = cleaned["sha256:".Length..].Trim();

        return Regex.IsMatch(cleaned, "^[0-9a-fA-F]{64}$") ? cleaned.ToLowerInvariant() : null;
    }

    public static Version? NormalizeVersion(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var match = Regex.Match(value.Trim(), @"\d+(?:\.\d+){0,3}");
        if (!match.Success)
            return null;

        var parts = match.Value.Split('.');
        string normalized = string.Join(".", parts.Concat(Enumerable.Repeat("0", 4 - parts.Length)));
        return Version.TryParse(normalized, out var version) ? version : null;
    }

    public static string SanitizeFileName(string name)
    {
        string fileName = Path.GetFileName(name);
        foreach (char invalid in Path.GetInvalidFileNameChars())
            fileName = fileName.Replace(invalid, '_');
        return string.IsNullOrWhiteSpace(fileName) ? "ExpenseApp-update.apk" : fileName;
    }

    public static string FormatBytes(long bytes, bool isArabic)
    {
        if (bytes < 1024)
            return isArabic ? $"{bytes} بايت" : $"{bytes} B";

        double kb = bytes / 1024d;
        if (kb < 1024)
            return isArabic ? $"{kb:0.#} ك.ب" : $"{kb:0.#} KB";

        double mb = kb / 1024d;
        return isArabic ? $"{mb:0.##} م.ب" : $"{mb:0.##} MB";
    }

    private static bool TryGetPropertyIgnoreCase(JsonElement obj, string name, out JsonElement value)
    {
        if (obj.TryGetProperty(name, out value))
            return true;

        foreach (var prop in obj.EnumerateObject())
        {
            if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = prop.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    private static string? TryGetString(JsonElement element, string propertyName)
    {
        return element.TryGetProperty(propertyName, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()
            : null;
    }

    private static string GetSafeUserAgentVersion(string? version)
    {
        return string.IsNullOrWhiteSpace(version) ? "1.0" : version.Trim().Replace(' ', '_');
    }

    private static void CleanupOldFiles(string directory)
    {
        try
        {
            foreach (string file in Directory.EnumerateFiles(directory))
                TryDeleteFile(file);
        }
        catch
        {
            // Ignore cleanup failures
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // Ignore cleanup failures
        }
    }

    private static async Task<string> ComputeSha256Async(string filePath, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, useAsync: true);
        byte[] hash = await SHA256.HashDataAsync(stream, cancellationToken);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }
}
