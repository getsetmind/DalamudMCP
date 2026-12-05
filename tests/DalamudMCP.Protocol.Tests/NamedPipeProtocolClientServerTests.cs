using MemoryPack;

namespace DalamudMCP.Protocol.Tests;

public sealed class NamedPipeProtocolClientServerTests
{
    [Fact]
    public async Task Shutdown_does_not_wait_for_a_handler_queued_on_the_host_thread()
    {
        TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        string pipeName = "DalamudMCP.ProtocolTest." + Guid.NewGuid().ToString("N");
        await using NamedPipeProtocolServer server = new(pipeName, async (request, ct) =>
        {
            entered.SetResult();
            await release.Task;
            ct.ThrowIfCancellationRequested();
            return ProtocolContract.CreateSuccessResponse(request.RequestId, "finished", typeof(string));
        });
        await server.StartAsync(TestContext.Current.CancellationToken);
        Task<string> request = new NamedPipeProtocolClient(pipeName).InvokeAsync<SamplePlayerContextRequest, string>(new(), TestContext.Current.CancellationToken).AsTask();
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            await server.StopAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);
            await Assert.ThrowsAnyAsync<Exception>(async () => await request);
        }
        finally { release.TrySetResult(); }
    }

    [Fact]
    public async Task Active_handler_can_outlast_connection_idle_timeout()
    {
        string pipeName = "DalamudMCP.ProtocolTest." + Guid.NewGuid().ToString("N");
        await using NamedPipeProtocolServer server = new(pipeName, async (request, ct) =>
        {
            await Task.Delay(1200, ct);
            return ProtocolContract.CreateSuccessResponse(request.RequestId, "finished", typeof(string));
        }, connectionIdleTimeout: TimeSpan.FromSeconds(1));
        await server.StartAsync(TestContext.Current.CancellationToken);
        NamedPipeProtocolClient client = new(pipeName);
        string result = await client.InvokeAsync<SamplePlayerContextRequest, string>(new(), TestContext.Current.CancellationToken);
        Assert.Equal("finished", result);
    }

    [Fact]
    public async Task Client_and_server_round_trip_player_context_snapshot()
    {
        string pipeName = "DalamudMCP.ProtocolTest." + Guid.NewGuid().ToString("N");
        await using NamedPipeProtocolServer server = new(
            pipeName,
            static (request, _) =>
            {
                Assert.Equal("player.context", request.RequestType);
                Assert.Equal(ProtocolContract.DefaultRequestId, request.RequestId);
                Assert.Null(request.Payload);
                Assert.Equal(ProtocolPayloadFormat.None, request.PayloadFormat);
                Assert.Equal(ProtocolPayloadFormat.MemoryPack, request.PreferredResponseFormat);
                return ValueTask.FromResult(ProtocolContract.CreateSuccessResponse(
                    request.RequestId,
                    new SamplePlayerContextSnapshot(
                        "Test Adventurer",
                        "ExampleWorld",
                        "Dancer",
                        100,
                        "Sample Plaza",
                        new SamplePlayerPosition(1.2, 3.4, 5.6)),
                    typeof(SamplePlayerContextSnapshot),
                    preferredPayloadFormat: request.PreferredResponseFormat));
            });
        await server.StartAsync(TestContext.Current.CancellationToken);

        NamedPipeProtocolClient client = new(pipeName);
        SamplePlayerContextSnapshot snapshot = await client.InvokeAsync<SamplePlayerContextRequest, SamplePlayerContextSnapshot>(
            new SamplePlayerContextRequest(),
            TestContext.Current.CancellationToken);

        Assert.Equal("Test Adventurer", snapshot.CharacterName);
        Assert.Equal("ExampleWorld", snapshot.HomeWorld);
        Assert.Equal("Dancer", snapshot.JobName);
        Assert.Equal(100, snapshot.JobLevel);
    }
}

[ProtocolOperation("player.context")]
[MemoryPackable]
public sealed partial record SamplePlayerContextRequest;

[MemoryPackable]
public sealed partial record SamplePlayerContextSnapshot(
    string CharacterName,
    string HomeWorld,
    string JobName,
    int JobLevel,
    string PlaceName,
    SamplePlayerPosition Position);

[MemoryPackable]
public readonly partial record struct SamplePlayerPosition(
    double X,
    double Y,
    double Z);
