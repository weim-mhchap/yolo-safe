using System.Reflection;
using System.Text;
using System.Xml.Linq;
using Xunit;

namespace YoloSafe.Core.Tests;

public sealed class SolutionSmokeTests
{
    [Fact]
    public void MainWindow_HasUtf8WellFormedShellLabels()
    {
        var repositoryRoot = FindRepositoryRoot();
        var mainWindowPath = Path.Combine(repositoryRoot, "src", "YoloSafe.App", "Views", "MainWindow.xaml");
        var xaml = File.ReadAllText(mainWindowPath, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true));
        var document = XDocument.Parse(xaml);
        var textValues = document
            .Descendants()
            .Attributes("Text")
            .Select(attribute => attribute.Value)
            .ToHashSet(StringComparer.Ordinal);

        Assert.Contains("实时监控", textValues);
        Assert.Contains("报警历史", textValues);
        Assert.Contains("系统设置", textValues);
        Assert.Contains("系统尚未初始化", textValues);
    }

    [Fact]
    public void CoreAssembly_HasExpectedName()
    {
        var coreAssemblyName = typeof(YoloSafe.Core.AssemblyMarker).Assembly.GetName().Name;

        Assert.Equal("YoloSafe.Core", coreAssemblyName);
        Assert.Equal("YoloSafe.Core", typeof(SolutionSmokeTests).Assembly
            .GetReferencedAssemblies().Single(x => x.Name == "YoloSafe.Core").Name);
    }

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "YoloSafe.sln")))
            {
                return directory.FullName;
            }
        }

        throw new DirectoryNotFoundException("Could not locate the YoloSafe repository root.");
    }
}
