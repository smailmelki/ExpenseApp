using Xunit;

namespace ExpenseApp.Tests;

public class BackupDisplayNameTests
{
    [Theory]
    [InlineData("content://com.android.externalstorage.documents/document/primary%3ADownload%2Fbackup_Exp_20261218_101010.db", "backup_Exp_20261218_101010.db")]
    [InlineData("/storage/emulated/0/Download/backup_Exp_20261218_101010_1.db", "backup_Exp_20261218_101010_1.db")]
    [InlineData("C:\\Users\\melki\\Documents\\backup_Exp_1.DB", "backup_Exp_1.DB")]
    public void GetDisplayFileName_ReturnsReadableName(string savedPath, string expected)
    {
        Assert.Equal(expected, SqliteBackupManager.GetDisplayFileName(savedPath));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("content://com.android.providers.downloads.documents/document/1234")]
    [InlineData("content://com.google.android.apps.docs.storage/document/acc%3D1%3Bdoc%3Dencoded%3DAbC")]
    public void GetDisplayFileName_ReturnsEmptyWhenNoUsableName(string? savedPath)
    {
        Assert.Equal(string.Empty, SqliteBackupManager.GetDisplayFileName(savedPath));
    }
}
