using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Xunit;

namespace YoloSafe.Infrastructure.Tests.Tools;

public sealed class ModelPreparationScriptTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "YoloSafeScriptTests", Guid.NewGuid().ToString("N"));
    private readonly string _repositoryRoot = FindRepositoryRoot();

    public ModelPreparationScriptTests() => Directory.CreateDirectory(_root);

    [Fact]
    public async Task GetPermissiveModels_StopsBeforeDownloadWhenExpectedHashIsBlank()
    {
        var ledger = Path.Combine(_root, "model-sources.md");
        await File.WriteAllTextAsync(ledger, """
            # Test ledger
            <!-- MODEL_SOURCES_JSON_BEGIN -->
            [{"Id":"helmet-baseline","Purpose":"HelmetDetector","DownloadUrl":"https://example.invalid/model.onnx","ExpectedSha256":"","DownloadApproved":true,"RedistributionStatus":"Confirmed"}]
            <!-- MODEL_SOURCES_JSON_END -->
            """);

        var result = await RunPowerShellAsync(
            Path.Combine(_repositoryRoot, "tools", "model-preparation", "Get-PermissiveModels.ps1"),
            "-ModelId", "helmet-baseline",
            "-LedgerPath", ledger,
            "-DestinationDirectory", Path.Combine(_root, "downloads"),
            "-DevelopmentMachine");

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains("expected SHA-256 is blank", result.Output, StringComparison.OrdinalIgnoreCase);
        Assert.False(Directory.Exists(Path.Combine(_root, "downloads")));
    }

    [Fact]
    public async Task NewModelManifest_ComputesHashFromPackageOnnxFile()
    {
        var package = Path.Combine(_root, "package");
        Directory.CreateDirectory(package);
        var bytes = "manifest-hash-fixture"u8.ToArray();
        await File.WriteAllBytesAsync(Path.Combine(package, "model.onnx"), bytes);
        await File.WriteAllTextAsync(Path.Combine(package, "labels.json"), "[\"person\",\"cell phone\"]");
        await File.WriteAllTextAsync(Path.Combine(package, "LICENSE.txt"), "test license");

        var result = await RunPowerShellAsync(
            Path.Combine(_repositoryRoot, "tools", "model-preparation", "New-ModelManifest.ps1"),
            "-PackageDirectory", package,
            "-Purpose", "PersonPhoneDetector",
            "-Name", "Test detector",
            "-Version", "1.0.0",
            "-OnnxPath", "model.onnx",
            "-LabelsPath", "labels.json",
            "-LicensePath", "LICENSE.txt",
            "-License", "Apache-2.0",
            "-Source", "https://example.invalid/reviewed-source",
            "-ValidationStatus", "BaselineOnly");

        Assert.Equal(0, result.ExitCode);
        using var document = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(package, "manifest.json")));
        Assert.Equal(Convert.ToHexString(SHA256.HashData(bytes)), document.RootElement.GetProperty("Sha256").GetString());
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private static async Task<(int ExitCode, string Output)> RunPowerShellAsync(string script, params string[] arguments)
    {
        var startInfo = new ProcessStartInfo("powershell.exe")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add("-NoProfile");
        startInfo.ArgumentList.Add("-NonInteractive");
        startInfo.ArgumentList.Add("-ExecutionPolicy");
        startInfo.ArgumentList.Add("Bypass");
        startInfo.ArgumentList.Add("-File");
        startInfo.ArgumentList.Add(script);
        foreach (var argument in arguments)
            startInfo.ArgumentList.Add(argument);

        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("PowerShell could not be started.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return (process.ExitCode, (await stdout) + Environment.NewLine + (await stderr));
    }

    private static string FindRepositoryRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null && !File.Exists(Path.Combine(current.FullName, "YoloSafe.sln")))
            current = current.Parent;
        return current?.FullName ?? throw new DirectoryNotFoundException("Could not locate YoloSafe.sln.");
    }
}
