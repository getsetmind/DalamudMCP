using DalamudMCP.Plugin.Hosting;
using Manifold;

namespace DalamudMCP.Plugin.Operations.Tests;

public sealed class PluginBuildOperationTests
{
    [Fact]
    public void FileMvidMatchesCompiledModule()
    {
        var assembly = typeof(SlashCommandOperation).Assembly;
        Assert.Equal(assembly.ManifestModule.ModuleVersionId.ToString(), DalamudPluginManagerAdapter.ReadFileMvid(assembly.Location));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WaitRequiresExpectedBuildNotJustLoaded(bool expectedMatches)
    {
        string actual = Guid.NewGuid().ToString();
        PluginWaitBuildOperation operation = new(new Inspector(new("Test", "Loaded", "1", "test.dll", actual, actual, true, null)));
        var result = await operation.ExecuteAsync(new()
        {
            PluginName = "Test",
            ExpectedMvid = expectedMatches ? actual : Guid.NewGuid().ToString(),
            TimeoutMilliseconds = 0
        }, OperationContext.ForCli("plugin.inspect.wait-build", cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(expectedMatches, result.Matched);
        Assert.Equal(!expectedMatches, result.TimedOut);
    }

    private sealed class Inspector(PluginBuildSnapshot snapshot) : IPluginBuildInspector
    {
        public PluginBuildSnapshot Inspect(string pluginName) => snapshot;
    }
}
