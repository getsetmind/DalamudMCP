using System.Diagnostics;
using System.Numerics;
using DalamudMCP.Plugin.Services;
using DalamudMCP.Protocol;
using Manifold;
using MemoryPack;

namespace DalamudMCP.Plugin.Operations;

[Operation("navigation.start", Description = "Starts tracked coordinate movement. Acceptance is not arrival. Use status/wait/stop with the returned operation ID.", Summary = "Starts navigation.")]
[CliCommand("navigation", "start")]
[McpTool("navigation_start")]
public sealed partial class NavigationStartOperation(NavigationService navigation) : IOperation<NavigationStartOperation.Request, NavigationSnapshot>
{
    public ValueTask<NavigationSnapshot> ExecuteAsync(Request request, OperationContext context) =>
        navigation.StartAsync(new Vector3(request.X, request.Y, request.Z), request.Fly ?? false, request.Tolerance ?? 0.5f, request.TimeoutSeconds ?? 60, context.CancellationToken);
    [MemoryPackable, ProtocolOperation("navigation.start")]
    public sealed partial class Request
    {
        [Option("x", Description = "World X.")] public float X { get; init; }
        [Option("y", Description = "World Y.")] public float Y { get; init; }
        [Option("z", Description = "World Z.")] public float Z { get; init; }
        [Option("fly", Description = "Allow flight.", Required = false)] public bool? Fly { get; init; }
        [Option("tolerance", Description = "Arrival radius, 0.1 to 5 yalms.", Required = false)] public float? Tolerance { get; init; }
        [Option("timeout-seconds", Description = "Operation deadline, 1 to 600 seconds.", Required = false)] public double? TimeoutSeconds { get; init; }
    }
}

[Operation("navigation.status", Description = "Gets the latest tracked navigation, optionally requiring an exact operation ID.", Summary = "Gets navigation status.")]
[CliCommand("navigation", "status")]
[McpTool("navigation_status")]
public sealed partial class NavigationStatusOperation(NavigationService navigation) : IOperation<NavigationStatusOperation.Request, NavigationSnapshot>
{
    public ValueTask<NavigationSnapshot> ExecuteAsync(Request request, OperationContext context) => navigation.StatusAsync(request.OperationId, context.CancellationToken);
    [MemoryPackable, ProtocolOperation("navigation.status")]
    public sealed partial class Request
    {
        [Option("operation-id", Description = "Expected operation ID.", Required = false)] public string? OperationId { get; init; }
    }
}

[Operation("navigation.stop", Description = "Cancels the specified tracked move, including pending pathfinding. Reports stopping until both stop states are observed.", Summary = "Stops navigation.")]
[CliCommand("navigation", "stop")]
[McpTool("navigation_stop")]
public sealed partial class NavigationStopOperation(NavigationService navigation) : IOperation<NavigationStopOperation.Request, NavigationSnapshot>
{
    public ValueTask<NavigationSnapshot> ExecuteAsync(Request request, OperationContext context) => navigation.StopAsync(request.OperationId, context.CancellationToken);
    [MemoryPackable, ProtocolOperation("navigation.stop")]
    public sealed partial class Request
    {
        [Option("operation-id", Description = "Exact operation ID to stop.")] public string OperationId { get; init; } = string.Empty;
    }
}

[Operation("navigation.wait", Description = "Waits up to 30 seconds for a tracked move. Wait timeout does not cancel movement; the operation deadline and explicit stop remain effective.", Summary = "Waits for navigation.")]
[CliCommand("navigation", "wait")]
[McpTool("navigation_wait")]
public sealed partial class NavigationWaitOperation(NavigationService navigation) : IOperation<NavigationWaitOperation.Request, NavigationWaitResult>
{
    public async ValueTask<NavigationWaitResult> ExecuteAsync(Request request, OperationContext context)
    {
        if (string.IsNullOrWhiteSpace(request.OperationId)) throw new ArgumentException("operation-id is required.");
        int timeout = request.TimeoutMilliseconds ?? 10000;
        if (timeout is < 0 or > 30000) throw new ArgumentException("timeout-ms must be 0 to 30000.");
        long started = Stopwatch.GetTimestamp();
        while (true)
        {
            var state = await navigation.StatusAsync(request.OperationId, context.CancellationToken).ConfigureAwait(false);
            if (!state.Active) return new(false, state);
            if (Stopwatch.GetElapsedTime(started).TotalMilliseconds >= timeout) return new(true, state);
            await Task.Delay(100, context.CancellationToken).ConfigureAwait(false);
        }
    }
    [MemoryPackable, ProtocolOperation("navigation.wait")]
    public sealed partial class Request
    {
        [Option("operation-id", Description = "Exact operation ID.")] public string OperationId { get; init; } = string.Empty;
        [Option("timeout-ms", Description = "Wait timeout, 0 to 30000 ms.", Required = false)] public int? TimeoutMilliseconds { get; init; }
    }
}
[MemoryPackable]
public sealed partial record NavigationWaitResult(bool TimedOut, NavigationSnapshot Navigation);
