using Dalamud.Plugin.Services;
using DalamudMCP.Protocol;
using Manifold;
using MemoryPack;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;

namespace DalamudMCP.Plugin.Operations;

[Operation("session.state", Description = "Observes pre-login and in-world state without requiring a local player. Reports visible UI evidence and blocking dialogs; unknown is not treated as title or logged out. Use addon.controls and addon.control to inspect and operate the observed UI.", Summary = "Observes title, character selection, loading and world state.")]
[CliCommand("session", "state")]
[McpTool("get_session_state")]
public sealed partial class SessionStateOperation(IFramework framework, IClientState client, IObjectTable objects, AddonListOperation addons)
    : IOperation<SessionStateOperation.Request, SessionStateSnapshot>
{
    public async ValueTask<SessionStateSnapshot> ExecuteAsync(Request request, OperationContext context)
    {
        var observed = await addons.ExecuteAsync(new(), context).ConfigureAwait(false);
        return await framework.RunOnFrameworkThread(() =>
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            string[] visible = observed.Where(a => a.IsReady && a.IsVisible).Select(a => a.AddonName).ToArray();
            bool playerReady = objects.LocalPlayer != null;
            string[] dialogs = visible.Where(a => a is "SelectYesno" or "SelectOk" or "Dialogue" or "LobbyWKT").ToArray();
            return new SessionStateSnapshot(DateTimeOffset.UtcNow, Classify(client.IsLoggedIn, playerReady, visible),
                client.IsLoggedIn, playerReady, visible, dialogs, ReadCharacters(visible),
                "Use addon.controls on the visible addon, then its fresh reference with addon.control. Re-observe after every action.");
        }).ConfigureAwait(false);
    }

    private static unsafe LobbyCharacterSnapshot[] ReadCharacters(string[] visible)
    {
        if (!visible.Contains("_CharaSelectListMenu")) return [];
        var lobby = AgentLobby.Instance();
        if (lobby == null) return [];
        var entries = lobby->LobbyData.CharaSelectEntries;
        if (entries.Count > 64) return [];
        List<LobbyCharacterSnapshot> result = [];
        foreach (var pointer in entries)
        {
            var entry = pointer.Value;
            if (entry == null || entry->ContentId == 0) continue;
            result.Add(new(entry->NameString, entry->HomeWorldId, entry->CurrentWorldId, entry->LoginFlags.ToString()));
        }
        return result.ToArray();
    }

    internal static string Classify(bool loggedIn, bool playerReady, IEnumerable<string> visibleAddons)
    {
        var visible = visibleAddons.ToHashSet(StringComparer.Ordinal);
        if (visible.Contains("NowLoading")) return "loading";
        if (loggedIn && playerReady) return "in-world";
        if (visible.Contains("LobbyWKT")) return "login-wait";
        if (visible.Contains("_CharaSelectListMenu") || visible.Contains("CharaSelect")) return "character-select";
        if (visible.Contains("TitleDCWorldMap")) return "data-center-select";
        if (visible.Contains("TitleConnect")) return "connecting";
        if (visible.Contains("MovieStaffList")) return "title-movie";
        if (visible.Contains("_TitleMenu") || visible.Contains("Title")) return "title";
        if (loggedIn) return "world-not-ready";
        return "unknown";
    }

    [MemoryPackable, ProtocolOperation("session.state")]
    public sealed partial record Request;
}

[MemoryPackable]
public sealed partial record SessionStateSnapshot(DateTimeOffset CapturedAt, string Screen, bool LoggedIn,
    bool PlayerReady, string[] VisibleAddons, string[] DialogAddons, LobbyCharacterSnapshot[] Characters, string NextStep);

[MemoryPackable]
public sealed partial record LobbyCharacterSnapshot(string Name, ushort HomeWorldId, ushort CurrentWorldId, string LoginFlags);
