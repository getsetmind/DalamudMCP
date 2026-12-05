using System.Diagnostics;
using DalamudMCP.Plugin.Hosting;
using DalamudMCP.Protocol;
using Manifold;
using MemoryPack;

namespace DalamudMCP.Plugin.Operations;

[Operation("plugin.inspect.build", Description = "Compares the active plugin assembly MVID with its DLL on disk.", Summary = "Inspects a plugin build.")]
[CliCommand("plugin", "build")]
[McpTool("get_dev_plugin_state")]
public sealed partial class PluginBuildOperation(IPluginBuildInspector inspector)
    : IOperation<PluginBuildOperation.Request, PluginBuildSnapshot>
{
    public ValueTask<PluginBuildSnapshot> ExecuteAsync(Request request, OperationContext context)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(inspector.Inspect(request.PluginName));
    }
    [MemoryPackable, ProtocolOperation("plugin.inspect.build")]
    public sealed partial class Request
    {
        [Option("plugin-name", Description = "Exact InternalName.")]
        public string PluginName { get; init; } = string.Empty;
    }
}

[Operation("plugin.inspect.wait-build", Description = "Waits for Loaded and an explicit expected MVID matching both memory and disk. This does not reload the plugin or prove all its services are ready.", Summary = "Waits for a plugin build.")]
[CliCommand("plugin", "wait-build")]
[McpTool("wait_for_dev_plugin")]
public sealed partial class PluginWaitBuildOperation(IPluginBuildInspector inspector)
    : IOperation<PluginWaitBuildOperation.Request, PluginBuildWaitResult>
{
    public async ValueTask<PluginBuildWaitResult> ExecuteAsync(Request request, OperationContext context)
    {
        if (!Guid.TryParse(request.ExpectedMvid, out Guid expected))
            throw new ArgumentException("expected-mvid must be a GUID.");
        int timeout = request.TimeoutMilliseconds ?? 10000;
        if (timeout is < 0 or > 30000)
            throw new ArgumentOutOfRangeException(nameof(request), "Timeout must be 0 to 30000 ms.");
        long started = Stopwatch.GetTimestamp();
        while (true)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            PluginBuildSnapshot snapshot = inspector.Inspect(request.PluginName);
            if (snapshot.BuildMatches && Guid.TryParse(snapshot.LoadedMvid, out Guid loaded) && loaded == expected)
                return new(true, false, snapshot);
            if (Stopwatch.GetElapsedTime(started).TotalMilliseconds >= timeout)
                return new(false, true, snapshot);
            await Task.Delay(100, context.CancellationToken).ConfigureAwait(false);
        }
    }
    [MemoryPackable, ProtocolOperation("plugin.inspect.wait-build")]
    public sealed partial class Request
    {
        [Option("plugin-name", Description = "Exact InternalName.")]
        public string PluginName { get; init; } = string.Empty;
        [Option("expected-mvid", Description = "Expected compiled assembly MVID.")]
        public string ExpectedMvid { get; init; } = string.Empty;
        [Option("timeout-ms", Description = "Maximum wait, 0 to 30000 ms.", Required = false)]
        public int? TimeoutMilliseconds { get; init; }
    }
}
[MemoryPackable]
public sealed partial record PluginBuildWaitResult(bool Matched, bool TimedOut, PluginBuildSnapshot Build);
