using Dalamud.Plugin.Services;
using DalamudMCP.Protocol;
using FFXIVClientStructs.FFXIV.Client.Game;
using Manifold;
using MemoryPack;

namespace DalamudMCP.Plugin.Operations;

[Operation("combat.snapshot", Description = "Reads local HP/MP, cast, statuses and cooldown/charge/status data for up to 64 Action-sheet IDs. Full-charge time is not the time until the next charge. Does not prove a hit or server acknowledgement.", Summary = "Observes combat state.")]
[CliCommand("combat", "snapshot")]
[McpTool("get_combat_snapshot")]
public sealed partial class CombatSnapshotOperation(IFramework framework, IClientState client, IObjectTable objects, ITargetManager targets, IDataManager data)
    : IOperation<CombatSnapshotOperation.Request, CombatSnapshot>
{
    public async ValueTask<CombatSnapshot> ExecuteAsync(Request request, OperationContext context)
    {
        uint[] ids = request.ActionIds ?? [];
        if (ids.Length > 64 || ids.Any(id => id == 0 || data.GetExcelSheet<Lumina.Excel.Sheets.Action>().GetRowOrDefault(id) is null))
            throw new ArgumentException("Supply at most 64 valid Action-sheet IDs.");
        return await framework.RunOnFrameworkThread(() => { context.CancellationToken.ThrowIfCancellationRequested(); return Read(ids); }).ConfigureAwait(false);
    }

    private unsafe CombatSnapshot Read(uint[] ids)
    {
        var player = objects.LocalPlayer;
        if (!client.IsLoggedIn || player is null) throw new InvalidOperationException("not_logged_in");
        ActionManager* manager = ActionManager.Instance();
        if (manager == null) throw new InvalidOperationException("action_manager_unavailable");
        List<ActionCooldown> cooldowns = [];
        foreach (uint id in ids.Distinct())
        {
            uint adjusted = manager->GetAdjustedActionId(id);
            bool active = manager->IsRecastTimerActive(ActionType.Action, adjusted);
            float total = manager->GetRecastTime(ActionType.Action, adjusted);
            float elapsed = manager->GetRecastTimeElapsed(ActionType.Action, adjusted);
            uint status = manager->GetActionStatus(ActionType.Action, adjusted, targets.Target?.GameObjectId ?? player.GameObjectId);
            cooldowns.Add(new(id, adjusted, active, total, elapsed, active ? Math.Max(0, total - elapsed) : 0,
                manager->GetCurrentCharges(adjusted), ActionManager.GetMaxCharges(adjusted, 0), status));
        }
        return new(DateTimeOffset.UtcNow, player.ClassJob.RowId, player.CurrentHp, player.MaxHp, player.CurrentMp, player.MaxMp,
            player.IsCasting, player.CastActionId, player.CurrentCastTime, player.TotalCastTime, manager->AnimationLock,
            player.StatusList.Select(status => new CombatStatus(status.StatusId, status.Param, status.RemainingTime, status.SourceId)).ToArray(), cooldowns.ToArray());
    }
    [MemoryPackable, ProtocolOperation("combat.snapshot")]
    public sealed partial class Request
    {
        [Option("action-ids", Description = "Action-sheet IDs, up to 64.", Required = false)] public uint[]? ActionIds { get; init; }
    }
}
[MemoryPackable]
public sealed partial record ActionCooldown(uint ActionId, uint AdjustedActionId, bool Active, float TotalSeconds, float ElapsedSeconds,
    float FullRechargeRemainingSeconds, uint Charges, ushort MaxCharges, uint StatusCode);
[MemoryPackable]
public sealed partial record CombatStatus(uint StatusId, ushort Param, float RemainingSeconds, uint SourceId);
[MemoryPackable]
public sealed partial record CombatSnapshot(DateTimeOffset CapturedAt, uint ClassJobId, uint Hp, uint MaxHp, uint Mp, uint MaxMp,
    bool IsCasting, uint CastActionId, float CastElapsed, float CastTotal, float AnimationLock, CombatStatus[] Statuses, ActionCooldown[] Cooldowns);
