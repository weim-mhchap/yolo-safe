using System.Reflection;
using Xunit;

namespace YoloSafe.Core.Tests;

public sealed class SolutionSmokeTests
{
    [Fact]
    public void CoreAssembly_HasExpectedName()
    {
        var coreAssemblyName = typeof(YoloSafe.Core.AssemblyMarker).Assembly.GetName().Name;

        Assert.Equal("YoloSafe.Core", coreAssemblyName);
        Assert.Equal("YoloSafe.Core", typeof(SolutionSmokeTests).Assembly
            .GetReferencedAssemblies().Single(x => x.Name == "YoloSafe.Core").Name);
    }
}
