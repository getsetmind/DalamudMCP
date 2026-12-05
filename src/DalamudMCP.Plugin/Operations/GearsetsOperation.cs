using Dalamud.Plugin.Services;
using DalamudMCP.Protocol;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using Manifold;
using MemoryPack;

namespace DalamudMCP.Plugin.Operations;

[Operation("gearsets.list", Description = "Lists existing gearsets with zero-based IDs and expected item IDs. Does not change equipment.", Summary = "Lists gearsets.")]
[CliCommand("gearsets", "list")]
[McpTool("get_gearsets")]
public sealed partial class GearsetsOperation(IFramework framework, IClientState client) : IOperation<GearsetsOperation.Request, GearsetsSnapshot>
{
    public async ValueTask<GearsetsSnapshot> ExecuteAsync(Request request, OperationContext context) =>
        await framework.RunOnFrameworkThread(() => { context.CancellationToken.ThrowIfCancellationRequested(); return Read(client.IsLoggedIn); }).ConfigureAwait(false);
    internal static unsafe GearsetsSnapshot Read(bool loggedIn)
    {
        if (!loggedIn) throw new InvalidOperationException("not_logged_in");
        var module = RaptureGearsetModule.Instance();
        if (module == null) throw new InvalidOperationException("gearsets_unavailable");
        List<GearsetInfo> result = [];
        for (int i = 0; i < module->Entries.Length; i++)
        {
            ref var entry = ref module->Entries[i];
            if ((entry.Flags & RaptureGearsetModule.GearsetFlag.Exists) == 0) continue;
            List<uint> items = [];
            foreach (var item in entry.Items) items.Add(item.ItemId);
            result.Add(new(i, entry.NameString, entry.ClassJob, entry.ItemLevel, entry.Flags.ToString(), items.ToArray()));
        }
        return new(module->CurrentGearsetIndex, result.ToArray());
    }
    [MemoryPackable, ProtocolOperation("gearsets.list")]
    public sealed partial record Request;
}
[MemoryPackable]
public sealed partial record GearsetInfo(int Id, string Name, byte ClassJobId, short ItemLevel, string Flags, uint[] ItemIds);
[MemoryPackable]
public sealed partial record GearsetsSnapshot(int CurrentId, GearsetInfo[] Gearsets);
