using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ExpenseApp.Classes;
using Xunit;

namespace ExpenseApp.Tests;

public class UpdateCheckerTests
{
    private static readonly string ValidSha256 = new('a', 64);

    [Fact]
    public void ParseCentralReleasesJson_ReturnsUpdateAvailable_WhenRemoteVersionIsNewer()
    {
        string json = $$"""
        {
          "schemaVersion": 1,
          "apps": {
            "expenseapp": {
              "version": "1.4.0",
              "versionCode": 10,
              "releaseName": "ExpenseApp v1.4.0",
              "releaseNotes": "تحديث جديد",
              "publishedAt": "2026-12-31T15:00:00Z",
              "releaseUrl": "https://github.com/smailmelki/MelkiApps-Releases/releases/tag/ExpenseApp-v1.4.0",
              "apk": {
                "fileName": "ExpenseApp-v1.4.0.apk",
                "downloadUrl": "https://github.com/smailmelki/MelkiApps-Releases/releases/download/ExpenseApp-v1.4.0/ExpenseApp-v1.4.0.apk",
                "sizeBytes": 42000000,
                "sha256": "{{ValidSha256}}"
              }
            }
          }
        }
        """;

        var result = UpdateCheckerLogic.ParseCentralReleasesJson(json, "expenseapp", "1.3.5", 9);

        Assert.Equal(UpdateCheckStatus.UpdateAvailable, result.Status);
        Assert.True(result.IsUpdateAvailable);
        Assert.Equal("1.4.0", result.LatestVersion);
        Assert.Equal(10, result.LatestVersionCode);
        Assert.Equal("ExpenseApp v1.4.0", result.ReleaseName);
        Assert.Equal("ExpenseApp-v1.4.0.apk", result.ApkFileName);
        Assert.Equal(42000000, result.ApkSizeBytes);
        Assert.Equal(ValidSha256, result.ApkSha256);
    }

    [Fact]
    public void ParseCentralReleasesJson_ReturnsUpdateAvailable_WhenSameVersionHasHigherVersionCode()
    {
        string json = """
        {
          "apps": {
            "expenseapp": {
              "version": "1.3.5",
              "versionCode": 10
            }
          }
        }
        """;

        var result = UpdateCheckerLogic.ParseCentralReleasesJson(json, "expenseapp", "1.3.5", 9);

        Assert.Equal(UpdateCheckStatus.UpdateAvailable, result.Status);
        Assert.True(result.IsUpdateAvailable);
    }

    [Fact]
    public void ParseCentralReleasesJson_ReturnsUpToDate_WhenCurrentMatchesOrIsNewer()
    {
        string json = """
        {
          "apps": {
            "expenseapp": {
              "version": "1.3.5",
              "versionCode": 9
            }
          }
        }
        """;

        var same = UpdateCheckerLogic.ParseCentralReleasesJson(json, "expenseapp", "1.3.5", 9);
        var newer = UpdateCheckerLogic.ParseCentralReleasesJson(json, "expenseapp", "1.4.0", 10);

        Assert.Equal(UpdateCheckStatus.UpToDate, same.Status);
        Assert.False(same.IsUpdateAvailable);
        Assert.Equal(UpdateCheckStatus.UpToDate, newer.Status);
        Assert.False(newer.IsUpdateAvailable);
    }

    [Fact]
    public void ParseCentralReleasesJson_DropsInsecureHttpDownloadUrl()
    {
        string json = """
        {
          "apps": {
            "expenseapp": {
              "version": "1.4.0",
              "releaseUrl": "http://example.com/release",
              "apk": {
                "downloadUrl": "http://example.com/app.apk"
              }
            }
          }
        }
        """;

        var result = UpdateCheckerLogic.ParseCentralReleasesJson(json, "expenseapp", "1.3.5", 9);

        Assert.Null(result.ApkDownloadUrl);
        Assert.Equal(UpdateCheckerLogic.DefaultReleasesPageUrl, result.ReleaseUrl);
    }

    [Fact]
    public void ParseCentralReleasesJson_HandlesMissingAppOrInvalidJson()
    {
        var missing = UpdateCheckerLogic.ParseCentralReleasesJson("""{ "apps": {} }""", "expenseapp", "1.3.5", 9);
        Assert.Equal(UpdateCheckStatus.AppNotFound, missing.Status);

        Assert.Throws<JsonException>(() =>
            UpdateCheckerLogic.ParseCentralReleasesJson("", "expenseapp", "1.3.5", 9));
        Assert.Throws<JsonException>(() =>
            UpdateCheckerLogic.ParseCentralReleasesJson("""{ "other": {} }""", "expenseapp", "1.3.5", 9));
    }

    [Theory]
    [InlineData("sha256:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA", true)]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef", true)]
    [InlineData("short", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void NormalizeSha256_ValidatesHexLength(string? input, bool expectedValid)
    {
        string? normalized = UpdateCheckerLogic.NormalizeSha256(input);
        Assert.Equal(expectedValid, normalized is not null);
        if (normalized is not null)
            Assert.Equal(64, normalized.Length);
    }

    [Theory]
    [InlineData("https://github.com/smailmelki/MelkiApps-Releases", true)]
    [InlineData("http://github.com/smailmelki/MelkiApps-Releases", false)]
    [InlineData("file:///sdcard/app.apk", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsSafeHttpsUrl_AllowsOnlyHttps(string? url, bool expected)
    {
        Assert.Equal(expected, UpdateCheckerLogic.IsSafeHttpsUrl(url));
    }

    [Fact]
    public void SanitizeFileName_StripsDirectoryTraversal()
    {
        Assert.Equal("ExpenseApp-v1.4.0.apk", UpdateCheckerLogic.SanitizeFileName("../../ExpenseApp-v1.4.0.apk"));
    }

    [Fact]
    public async Task VerifyFileSha256Async_MatchesExpectedDigest()
    {
        string tempFile = Path.GetTempFileName();
        try
        {
            byte[] content = Encoding.UTF8.GetBytes("test-apk-payload");
            await File.WriteAllBytesAsync(tempFile, content);
            string expectedHash = Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant();

            Assert.True(await UpdateCheckerLogic.VerifyFileSha256Async(tempFile, expectedHash));
            Assert.False(await UpdateCheckerLogic.VerifyFileSha256Async(tempFile, new string('0', 64)));
        }
        finally
        {
            if (File.Exists(tempFile))
                File.Delete(tempFile);
        }
    }
}
