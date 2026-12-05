using System.Diagnostics;
using Dalamud.Game.Inventory;
using Dalamud.Plugin.Services;
using DalamudMCP.Protocol;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using Manifold;
using MemoryPack;

namespace DalamudMCP.Plugin.Operations;

[Operation("gearsets.equip", Description = "Equips an existing zero-based gearset ID after checking its expected name, then verifies job and item IDs. Does not verify materia, dyes, glamour or server acknowledgement.", Summary = "Equips and checks a gearset.")]
[CliCommand("gearsets", "equip")]
[McpTool("equip_gearset")]
public sealed partial class GearsetEquipOperation(IFramework framework, IClientState client, IObjectTable objects, IGameInventory inventory)
    : IOperation<GearsetEquipOperation.Request, GearsetEquipResult>
{
    public async ValueTask<GearsetEquipResult> ExecuteAsync(Request request, OperationContext context)
    {
        GearsetInfo expected = await framework.RunOnFrameworkThread(() =>
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var gearset = GearsetsOperation.Read(client.IsLoggedIn).Gearsets.SingleOrDefault(item => item.Id == request.GearsetId);
            if (gearset is null || gearset.Name != request.ExpectedName) throw new ArgumentException("Gearset ID or expected name does not match.");
            if (!Equip(request.GearsetId)) throw new InvalidOperationException("gearset_equip_rejected");
            return gearset;
        }).ConfigureAwait(false);
        long start = Stopwatch.GetTimestamp();
        while (true)
        {
            GearsetEquipResult result = await framework.RunOnFrameworkThread(() => Verify(expected)).ConfigureAwait(false);
            if (result.Success || Stopwatch.GetElapsedTime(start).TotalSeconds >= 5) return result;
            await Task.Delay(100, context.CancellationToken).ConfigureAwait(false);
        }
    }

    private static unsafe bool Equip(int id) => RaptureGearsetModule.Instance()->EquipGearset(id) == 0;

    private GearsetEquipResult Verify(GearsetInfo expected)
    {
        if (!client.IsLoggedIn || objects.LocalPlayer is null) return new(false, "player_unavailable", expected.Id, 0, []);
        Dictionary<uint, uint> equipped = [];
        foreach (var item in inventory.GetInventoryItems(GameInventoryType.EquippedItems))
            if (!item.IsEmpty) equipped[item.InventorySlot] = item.ItemId;
        List<int> mismatched = [];
        for (int i = 0; i < expected.ItemIds.Length; i++)
            if (expected.ItemIds[i] != equipped.GetValueOrDefault((uint)i)) mismatched.Add(i);
        uint job = objects.LocalPlayer.ClassJob.RowId;
        bool match = job == expected.ClassJobId && mismatched.Count == 0;
        return new(match, match ? "job_and_items_verified" : "equipment_not_matched", expected.Id, job, mismatched.ToArray());
    }

    [MemoryPackable, ProtocolOperation("gearsets.equip")]
    public sealed partial class Request
    {
        [Option("gearset-id", Description = "Zero-based ID from get_gearsets.")] public int GearsetId { get; init; }
        [Option("expected-name", Description = "Exact gearset name from get_gearsets.")] public string ExpectedName { get; init; } = string.Empty;
    }
}
[MemoryPackable]
public sealed partial record GearsetEquipResult(bool Success, string Status, int GearsetId, uint ActualClassJobId, int[] MismatchedSlots);
