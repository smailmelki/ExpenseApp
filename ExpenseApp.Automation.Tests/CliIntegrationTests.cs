using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Xunit;

namespace ExpenseApp.Automation.Tests;

public class CliIntegrationTests
{
    [Fact]
    public async Task MasrofiCli_JsonOutput_WorksEndToEnd()
    {
        using var ws = new TempWorkspace();
        string cliDll = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "masrofi-cli.dll"));
        Assert.True(File.Exists(cliDll), $"Expected CLI binary at {cliDll}");

        var listRes = await RunCliAsync(cliDll, "list-commands --json");
        Assert.Equal(0, listRes.ExitCode);
        using (var listDoc = JsonDocument.Parse(listRes.Stdout))
        {
            Assert.True(listDoc.RootElement.GetProperty("success").GetBoolean());
            Assert.True(listDoc.RootElement.GetProperty("data").GetArrayLength() >= 19);
        }

        // Default ReadOnly blocks expense.create
        var denied = await RunCliAsync(cliDll, $"expense.create --json --db \"{ws.DbPath}\" --automation-db \"{ws.AutomationDbPath}\" --parent-id 1 --amount 30.50");
        Assert.Equal(1, denied.ExitCode);
        using (var deniedDoc = JsonDocument.Parse(denied.Stdout))
        {
            Assert.False(deniedDoc.RootElement.GetProperty("success").GetBoolean());
            Assert.Equal("permission_denied", deniedDoc.RootElement.GetProperty("errorCode").GetString());
        }

        // ReadWrite creates expense and ReadOnly reads summary
        var created = await RunCliAsync(cliDll, $"expense.create --json --scope ReadWrite --db \"{ws.DbPath}\" --automation-db \"{ws.AutomationDbPath}\" --parent-id 1 --amount 30.50 --date 2026-08-12 --note \"قهوة\"");
        Assert.Equal(0, created.ExitCode);
        using (var createdDoc = JsonDocument.Parse(created.Stdout))
        {
            Assert.True(createdDoc.RootElement.GetProperty("success").GetBoolean());
            Assert.Equal(30.50m, createdDoc.RootElement.GetProperty("data").GetProperty("amount").GetDecimal());
        }

        var summary = await RunCliAsync(cliDll, $"summary.month --json --db \"{ws.DbPath}\" --automation-db \"{ws.AutomationDbPath}\" --year 2026 --month 8 --budget 100");
        Assert.Equal(0, summary.ExitCode);
        using (var sumDoc = JsonDocument.Parse(summary.Stdout))
        {
            var data = sumDoc.RootElement.GetProperty("data");
            Assert.Equal(30.50m, data.GetProperty("total").GetDecimal());
            Assert.Equal(69.50m, data.GetProperty("remaining").GetDecimal());
        }
    }

    private static async Task<(int ExitCode, string Stdout, string Stderr)> RunCliAsync(string cliDll, string arguments)
    {
        var psi = new ProcessStartInfo("dotnet", $"\"{cliDll}\" {arguments}")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false)
        };

        using var proc = Process.Start(psi)!;
        string stdout = await proc.StandardOutput.ReadToEndAsync();
        string stderr = await proc.StandardError.ReadToEndAsync();
        await proc.WaitForExitAsync();
        return (proc.ExitCode, stdout, stderr);
    }
}
