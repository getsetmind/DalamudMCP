using DalamudMCP.Plugin.Hosting;

namespace DalamudMCP.Plugin.Operations.Tests;

public sealed class OperationActivityTests
{
    [Fact]
    public async Task ReservedJobRejectsExternalMutationsButAllowsItsOwnSteps()
    {
        OperationActivity activity = new();
        Assert.True(activity.TryEnter());
        Assert.False(activity.TryEnter());
        activity.Reserve("job1");
        activity.Exit();
        Assert.False(activity.TryEnter());
        await activity.AsOwner("job1", () =>
        {
            Assert.True(activity.TryEnter());
            activity.Exit();
            return ValueTask.FromResult(true);
        });
        Assert.False(activity.TryEnter());
        activity.Release("wrong-job");
        Assert.Equal("job1", activity.Owner);
        activity.Release("job1");
        Assert.True(activity.TryEnter());
        activity.Exit();
    }

    [Fact]
    public async Task JobIdentityCannotSurviveFailedScope()
    {
        OperationActivity activity = new();
        activity.Reserve("job");
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await activity.AsOwner<bool>("job", () => throw new InvalidOperationException("test")));
        Assert.False(activity.TryEnter());
    }
}
