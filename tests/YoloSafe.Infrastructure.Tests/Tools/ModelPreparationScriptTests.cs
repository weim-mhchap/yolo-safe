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
        var result = await RunPowerShellAsync(
            Path.Combine(_repositoryRoot, "tools", "model-preparation", "Get-PermissiveModels.ps1"),
            "-ModelId", "person-phone-candidate",
            "-DestinationDirectory", Path.Combine(_root, "downloads"),
            "-DevelopmentMachine");

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains("expected SHA-256 is blank", result.Output, StringComparison.OrdinalIgnoreCase);
        Assert.False(Directory.Exists(Path.Combine(_root, "downloads")));
    }

    [Fact]
    public async Task GetPermissiveModels_DoesNotExposeAlternateLedgerPath()
    {
        var script = Path.Combine(_repositoryRoot, "tools", "model-preparation", "Get-PermissiveModels.ps1");
        var result = await RunPowerShellCommandAsync($"if ((Get-Command '{script}').Parameters.ContainsKey('LedgerPath')) {{ throw 'LedgerPath is publicly overridable' }}");

        Assert.Equal(0, result.ExitCode);
    }

    [Theory]
    [InlineData("HelmetDetector", "Confirmed", true, "https://example.invalid/model.onnx", "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA", "helmet")]
    [InlineData("PersonPhoneDetector", "Confirmed", false, "https://example.invalid/model.onnx", "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA", "approval")]
    [InlineData("PersonPhoneDetector", "Confirmed", true, "", "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA", "URL")]
    [InlineData("PersonPhoneDetector", "Confirmed", true, "https://example.invalid/model.onnx", "BAD-HASH", "64-character")]
    public async Task ModelSourcePolicy_RejectsUnsafeLedgerEntry(string purpose, string redistribution, bool approved, string url, string hash, string expectedMessage)
    {
        var entryPath = Path.Combine(_root, Guid.NewGuid().ToString("N") + ".json");
        await File.WriteAllTextAsync(entryPath, JsonSerializer.Serialize(new
        {
            Id = "test-model",
            Purpose = purpose,
            DownloadUrl = url,
            ExpectedSha256 = hash,
            DownloadApproved = approved,
            RedistributionStatus = redistribution == "Confirmed" && purpose == "HelmetDetector" ? "Unconfirmed" : redistribution
        }));
        var module = Path.Combine(_repositoryRoot, "tools", "model-preparation", "ModelSourceLedger.psm1");

        var result = await RunPowerShellCommandAsync($"Import-Module '{module}' -Force; $entry = Get-Content -LiteralPath '{entryPath}' -Raw | ConvertFrom-Json; Test-ModelSourcePolicy -Entry $entry");

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains(expectedMessage, result.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ModelSourceHash_RejectsDownloadedBytesThatDoNotMatchExpectedHash()
    {
        var model = Path.Combine(_root, "download.onnx");
        await File.WriteAllTextAsync(model, "different bytes");
        var module = Path.Combine(_repositoryRoot, "tools", "model-preparation", "ModelSourceLedger.psm1");

        var result = await RunPowerShellCommandAsync($"Import-Module '{module}' -Force; Assert-ModelFileHash -Path '{model}' -ExpectedSha256 '{new string('A', 64)}' -ModelId 'test-model'");

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains("mismatch", result.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ModelSourceLedgerParser_ReadsMachineReadableBlockFromTestFixture()
    {
        var ledger = Path.Combine(_root, "ledger.md");
        await File.WriteAllTextAsync(ledger, "<!-- MODEL_SOURCES_JSON_BEGIN -->[{\"Id\":\"one\"}]<!-- MODEL_SOURCES_JSON_END -->");
        var module = Path.Combine(_repositoryRoot, "tools", "model-preparation", "ModelSourceLedger.psm1");

        var result = await RunPowerShellCommandAsync($"Import-Module '{module}' -Force; $items = @(Read-ModelSourceLedger -LedgerPath '{ledger}'); if ($items.Count -ne 1 -or $items[0].Id -ne 'one') {{ throw 'parse failed' }}");

        Assert.Equal(0, result.ExitCode);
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

    [Theory]
    [InlineData("root")]
    [InlineData("onnx")]
    [InlineData("labels")]
    [InlineData("license")]
    public async Task NewModelManifest_RejectsJunctionAtRootOrAnyRequiredFileComponent(string target)
    {
        var realPackage = Path.Combine(_root, "manifest-package-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(realPackage);
        await File.WriteAllTextAsync(Path.Combine(realPackage, "model.onnx"), "model");
        await File.WriteAllTextAsync(Path.Combine(realPackage, "labels.json"), "[\"person\",\"cell phone\"]");
        await File.WriteAllTextAsync(Path.Combine(realPackage, "LICENSE.txt"), "license");
        var packageArgument = realPackage;
        var onnx = "model.onnx";
        var labels = "labels.json";
        var license = "LICENSE.txt";
        if (target == "root")
        {
            packageArgument = Path.Combine(_root, "manifest-root-link-" + Guid.NewGuid().ToString("N"));
            CreateJunction(packageArgument, realPackage);
        }
        else
        {
            var outside = Path.Combine(_root, "manifest-outside-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(outside);
            var fileName = target == "onnx" ? onnx : target == "labels" ? labels : license;
            File.Copy(Path.Combine(realPackage, fileName), Path.Combine(outside, fileName));
            var link = target + "-link";
            CreateJunction(Path.Combine(realPackage, link), outside);
            if (target == "onnx") onnx = $"{link}/{fileName}";
            if (target == "labels") labels = $"{link}/{fileName}";
            if (target == "license") license = $"{link}/{fileName}";
        }

        var result = await RunPowerShellAsync(
            Path.Combine(_repositoryRoot, "tools", "model-preparation", "New-ModelManifest.ps1"),
            "-PackageDirectory", packageArgument, "-Purpose", "PersonPhoneDetector", "-Name", "Test", "-Version", "1",
            "-OnnxPath", onnx, "-LabelsPath", labels, "-LicensePath", license, "-License", "Apache-2.0", "-Source", "reviewed");

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains("reparse", result.Output, StringComparison.OrdinalIgnoreCase);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
            DeleteTreeWithoutFollowingReparsePoints(_root);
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

    private static async Task<(int ExitCode, string Output)> RunPowerShellCommandAsync(string command)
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
        startInfo.ArgumentList.Add("-Command");
        startInfo.ArgumentList.Add(command);
        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("PowerShell could not be started.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return (process.ExitCode, (await stdout) + Environment.NewLine + (await stderr));
    }

    private static void CreateJunction(string junction, string target)
    {
        using var process = Process.Start(new ProcessStartInfo("cmd.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            ArgumentList = { "/c", "mklink", "/J", junction, target }
        }) ?? throw new InvalidOperationException("cmd.exe could not start.");
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }

    private static void DeleteTreeWithoutFollowingReparsePoints(string root)
    {
        foreach (var entry in Directory.EnumerateFileSystemEntries(root))
        {
            var attributes = File.GetAttributes(entry);
            if ((attributes & FileAttributes.ReparsePoint) != 0)
            {
                if ((attributes & FileAttributes.Directory) != 0) Directory.Delete(entry); else File.Delete(entry);
            }
            else if ((attributes & FileAttributes.Directory) != 0) DeleteTreeWithoutFollowingReparsePoints(entry);
            else File.Delete(entry);
        }
        Directory.Delete(root);
    }

    private static string FindRepositoryRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null && !File.Exists(Path.Combine(current.FullName, "YoloSafe.sln")))
            current = current.Parent;
        return current?.FullName ?? throw new DirectoryNotFoundException("Could not locate YoloSafe.sln.");
    }
}
