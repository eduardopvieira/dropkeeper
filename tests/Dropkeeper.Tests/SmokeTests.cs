using Xunit;

namespace Dropkeeper.Tests;

public class SmokeTests
{
    [Fact]
    public void CoreAssemblyLoads()
    {
        Assert.Equal("Dropkeeper.Core", typeof(Dropkeeper.Core.AssemblyMarker).Assembly.GetName().Name);
    }

    [Fact]
    public void AppAssemblyLoads()
    {
        Assert.Equal("Dropkeeper.App", typeof(Dropkeeper.App.App).Assembly.GetName().Name);
    }
}
