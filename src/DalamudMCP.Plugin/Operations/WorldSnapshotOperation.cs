using DalamudMCP.Plugin.Services;
using DalamudMCP.Protocol;
using Manifold;
using MemoryPack;

namespace DalamudMCP.Plugin.Operations;

[Operation("world.snapshot", Description = "Gets a bounded observation of player, target, conditions, visible addons and tracked navigation. Captures are sequential, not an atomic frame; missing components include reasons.", Summary = "Observes the current situation.")]
[CliCommand("world", "snapshot")]
[McpTool("get_world_snapshot")]
public sealed partial class WorldSnapshotOperation(PlayerContextOperation player, TargetContextOperation target,
    ConditionContextOperation conditions, AddonListOperation addons, NavigationService navigation)
    : IOperation<WorldSnapshotOperation.Request, WorldSnapshot>
{
    public async ValueTask<WorldSnapshot> ExecuteAsync(Request request, OperationContext context)
    {
        DateTimeOffset start = DateTimeOffset.UtcNow;
        List<ObservationFailure> failures = [];
        async ValueTask<T?> Read<T>(string component, Func<ValueTask<T>> read) where T : class
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            try { return await read().ConfigureAwait(false); }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                failures.Add(new(component, exception.Message));
                return null;
            }
        }
        var p = await Read("player", () => player.ExecuteAsync(new(), context)).ConfigureAwait(false);
        var t = await Read("target", () => target.ExecuteAsync(new(), context)).ConfigureAwait(false);
        var c = await Read("conditions", () => conditions.ExecuteAsync(new(), context)).ConfigureAwait(false);
        var a = await Read("addons", () => addons.ExecuteAsync(new(), context)).ConfigureAwait(false);
        var n = await Read("navigation", () => navigation.StatusAsync(null, context.CancellationToken)).ConfigureAwait(false);
        AddonSummary[] visible = a?.Where(item => item.IsVisible).ToArray() ?? [];
        int limit = Math.Clamp(request.Limit ?? 30, 1, 100);
        return new(start, DateTimeOffset.UtcNow, p, t, c, visible.Take(limit).ToArray(), visible.Length > limit, n, failures.ToArray());
    }
    [MemoryPackable, ProtocolOperation("world.snapshot")]
    public sealed partial class Request
    {
        [Option("limit", Description = "Maximum visible addon summaries, 1 to 100.", Required = false)] public int? Limit { get; init; }
    }
}
[MemoryPackable]
public sealed partial record ObservationFailure(string Component, string Reason);
[MemoryPackable]
public sealed partial record WorldSnapshot(DateTimeOffset StartedAt, DateTimeOffset CompletedAt, PlayerContextSnapshot? Player,
    TargetContextSnapshot? Target, ConditionContextSnapshot? Conditions, AddonSummary[] VisibleAddons,
    bool AddonsTruncated, NavigationSnapshot? Navigation, ObservationFailure[] Missing);
