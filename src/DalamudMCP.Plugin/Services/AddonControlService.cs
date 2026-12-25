using System.Security.Cryptography;
using System.Text;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Plugin.Services;
using DalamudMCP.Plugin.Operations;
using FFXIVClientStructs.FFXIV.Component.GUI;
using MemoryPack;

namespace DalamudMCP.Plugin.Services;

public sealed class AddonControlService : IDisposable
{
    private readonly IFramework framework;
    private readonly IGameGui gui;
    private readonly IAddonLifecycle lifecycle;
    private readonly Dictionary<string, Reference> references = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> generations = new(StringComparer.Ordinal);

    public AddonControlService(IFramework framework, IGameGui gui, IAddonLifecycle lifecycle)
    {
        this.framework = framework;
        this.gui = gui;
        this.lifecycle = lifecycle;
        lifecycle.RegisterListener(AddonEvent.PostSetup, Invalidate);
        lifecycle.RegisterListener(AddonEvent.PreFinalize, Invalidate);
    }

    private void Invalidate(AddonEvent _, AddonArgs args)
    {
        generations[args.AddonName] = generations.GetValueOrDefault(args.AddonName) + 1;
        foreach (string token in references.Where(pair => pair.Value.Addon == args.AddonName).Select(pair => pair.Key).ToArray())
            references.Remove(token);
    }

    public async ValueTask<AddonControlsSnapshot> InspectAsync(string addon, int limit, CancellationToken ct) =>
        await framework.RunOnFrameworkThread(() => { ct.ThrowIfCancellationRequested(); return Inspect(addon, limit); }).ConfigureAwait(false);

    private unsafe AddonControlsSnapshot Inspect(string addon, int limit)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(addon);
        AtkUnitBase* unit = gui.GetAddonByName<AtkUnitBase>(addon, 1);
        if (unit == null || !unit->IsReady) throw new InvalidOperationException("addon_not_ready");
        if (references.Count > 2048) references.Clear();
        List<AddonControl> controls = [];
        HashSet<nint> visited = [];
        bool truncated = false;
        Walk(&unit->UldManager, [], unit->IsVisible, 0, Math.Clamp(limit, 1, 500), addon, unit, controls, visited, ref truncated);
        return new(addon, DateTimeOffset.UtcNow, controls.ToArray(), truncated);
    }

    private unsafe void Walk(AtkUldManager* uld, int[] path, bool parentVisible, int depth, int limit, string addon,
        AtkUnitBase* unit, List<AddonControl> output, HashSet<nint> visited, ref bool truncated)
    {
        if (depth > 12) { truncated = true; return; }
        foreach (var entry in uld->Nodes)
        {
            AtkResNode* node = entry;
            if (node == null || !visited.Add((nint)node)) continue;
            if (visited.Count > 4096 || output.Count >= limit) { truncated = true; return; }
            AtkComponentNode* cn = node->GetAsAtkComponentNode();
            AtkComponentBase* component = cn == null ? null : cn->GetComponent();
            bool visible = parentVisible && IsVisible(node);
            bool enabled = (node->NodeFlags & NodeFlags.Enabled) != 0;
            string kind = component == null ? node->GetNodeType().ToString() : component->GetComponentType().ToString();
            string? label = Label(node, component, kind);
            string token = Guid.NewGuid().ToString("N");
            references[token] = new(addon, path, (int)node->NodeId, kind, label,
                Fingerprint(unit, node), generations.GetValueOrDefault(addon));
            int? value = kind == "NumericInput" ? ((AtkComponentNumericInput*)component)->Value : null;
            bool? check = kind == "CheckBox" ? ((AtkComponentButton*)component)->IsChecked : null;
            var list = GetList(component, kind);
            List<AddonListRow> rows = [];
            if (list != null)
                for (int row = 0; row < Math.Min(list->ListLength, 100); row++)
                    rows.Add(new(row, list->GetItemLabel(row).ToString(), list->GetItemDisabledState(row)));
            output.Add(new(token, (int)node->NodeId, path, kind, label, visible, enabled, node->X, node->Y,
                node->ScreenX, node->ScreenY, node->Width, node->Height, value, check,
                list == null ? null : list->SelectedItemIndex, rows.ToArray(), list != null && list->ListLength > 100));
            if (component != null)
                Walk(&component->UldManager, [.. path, (int)node->NodeId], visible, depth + 1, limit, addon, unit, output, visited, ref truncated);
        }
    }

    private static unsafe string? Label(AtkResNode* node, AtkComponentBase* component, string kind)
    {
        AtkTextNode* text = kind is "Button" or "CheckBox" or "RadioButton"
            ? ((AtkComponentButton*)component)->ButtonTextNode : node->GetAsAtkTextNode();
        return text == null ? null : SeString.Parse(text->NodeText.StringPtr).TextValue;
    }

    private static unsafe AtkComponentList* GetList(AtkComponentBase* component, string kind) =>
        kind == "List" ? (AtkComponentList*)component : kind == "DropDownList" ? ((AtkComponentDropDownList*)component)->List : null;

    private static unsafe bool IsVisible(AtkResNode* node)
    {
        for (int i = 0; node != null && i < 64; i++, node = node->ParentNode)
            if ((node->NodeFlags & NodeFlags.Visible) == 0) return false;
        return node == null;
    }

    private static unsafe string Fingerprint(AtkUnitBase* unit, AtkResNode* node) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{(nint)unit}:{unit->Id}:{(nint)node}")));

    public async ValueTask<AddonControlResult> ActAsync(string addon, string token, string action, int? value, bool? check, string? expectedRowLabel, CancellationToken ct) =>
        await framework.RunOnFrameworkThread(() => { ct.ThrowIfCancellationRequested(); return Act(addon, token, action, value, check, expectedRowLabel); }).ConfigureAwait(false);

    private unsafe AddonControlResult Act(string addon, string token, string action, int? value, bool? check, string? expectedRowLabel)
    {
        if (!references.TryGetValue(token, out Reference? reference) || reference.Addon != addon || reference.Generation != generations.GetValueOrDefault(addon))
            throw new InvalidOperationException("stale_ui_reference");
        AtkUnitBase* unit = gui.GetAddonByName<AtkUnitBase>(addon, 1);
        if (unit == null || !unit->IsReady || !unit->IsVisible) throw new InvalidOperationException("addon_not_visible");
        AtkUldManager* uld = &unit->UldManager;
        foreach (int id in reference.Path)
        {
            AtkResNode* parent = Find(uld, id);
            if (parent == null || !IsVisible(parent)) throw new InvalidOperationException("stale_ui_reference");
            AtkComponentNode* cn = parent->GetAsAtkComponentNode();
            if (cn == null || cn->GetComponent() == null) throw new InvalidOperationException("stale_ui_reference");
            uld = &cn->GetComponent()->UldManager;
        }
        AtkResNode* node = Find(uld, reference.NodeId);
        if (node == null || Fingerprint(unit, node) != reference.Fingerprint || !IsVisible(node) || (node->NodeFlags & NodeFlags.Enabled) == 0)
            throw new InvalidOperationException("stale_or_disabled_ui_reference");
        AtkComponentNode* componentNode = node->GetAsAtkComponentNode();
        AtkComponentBase* component = componentNode == null ? null : componentNode->GetComponent();
        string kind = component == null ? node->GetNodeType().ToString() : component->GetComponentType().ToString();
        if (kind != reference.Kind || Label(node, component, kind) != reference.Label)
            throw new InvalidOperationException("ui_target_changed");
        references.Remove(token);
        if (action == "close" && node == unit->RootNode && reference.Path.Length == 0)
        {
            unit->Close(true);
            return new(true, "close_requested_outcome_unverified", null, null);
        }
        if (action == "click" && node == unit->RootNode && kind == "Res" && reference.Path.Length == 0 &&
            value == null && check == null && expectedRowLabel == null)
            return ClickRoot(unit, reference);
        if (action == "click" && kind == "Button")
        {
            bool sent = AddonEventOperation.DispatchVerifiedButton(unit, node);
            return new(sent, sent ? "dispatched_outcome_unverified" : "no_registered_button_event", null, null);
        }
        if (action == "set-number" && kind == "NumericInput" && value.HasValue)
        {
            ((AtkComponentNumericInput*)component)->SetValue(value.Value);
            // Resolve again: callbacks may have destroyed or rebuilt the addon.
            return ReadBack(addon, reference, value, null);
        }
        if (action == "set-checked" && kind == "CheckBox" && check.HasValue)
        {
            ((AtkComponentButton*)component)->SetChecked(check.Value);
            return ReadBack(addon, reference, null, check);
        }
        if (value.HasValue && (action == "select-row" && kind is "List" or "DropDownList" ||
                               action == "click" && kind == "List"))
        {
            var list = GetList(component, kind);
            if (list == null || value.Value < 0 || value.Value >= list->ListLength || list->GetItemDisabledState(value.Value))
                throw new ArgumentException("Invalid or disabled row.");
            if (string.IsNullOrWhiteSpace(expectedRowLabel) || expectedRowLabel != list->GetItemLabel(value.Value).ToString())
                throw new InvalidOperationException("row_label_changed");
            if (action == "click")
            {
                // A row click is a separate action after selection and reinspection.
                // Never activate an off-screen row or trust a list's old selection.
                if (!CanClickRow(value.Value, list->SelectedItemIndex, list->IsItemVisible(value.Value, false),
                        expectedRowLabel, list->GetItemLabel(value.Value).ToString(), list->GetItemDisabledState(value.Value)))
                    throw new InvalidOperationException("row_not_selected_or_visible");
                list->DispatchItemEvent(value.Value, AtkEventType.ListItemClick);
                return new(true, "dispatched_outcome_unverified", null, null);
            }
            if (kind == "DropDownList") ((AtkComponentDropDownList*)component)->SelectItem(value.Value);
            else list->SelectItem(value.Value, true);
            return ReadBack(addon, reference, value, null);
        }
        throw new ArgumentException("Unsupported action or component type; use click, set-number, set-checked or select-row with a matching component.");
    }

    // A click addressed to the addon itself uses the stage as the event target.
    // Keep the gesture on one framework update. A callback can close or recreate the addon.
    private unsafe AddonControlResult ClickRoot(AtkUnitBase* unit, Reference reference)
    {
        var stage = AtkStage.Instance();
        if (stage == null) return new(false, "stage_unavailable", null, null);
        AtkEventData data = default;
        AtkEvent gesture = new()
        {
            Listener = (AtkEventListener*)unit,
            Target = &stage->AtkEventTarget
        };
        ReadOnlySpan<AtkEventType> events = [AtkEventType.MouseDown, AtkEventType.MouseClick, AtkEventType.MouseUp];
        foreach (var type in events)
        {
            var current = gui.GetAddonByName<AtkUnitBase>(reference.Addon, 1);
            if (current == null || current != unit || reference.Generation != generations.GetValueOrDefault(reference.Addon) ||
                !current->IsReady || !current->IsVisible || current->RootNode == null ||
                Fingerprint(current, current->RootNode) != reference.Fingerprint || !IsVisible(current->RootNode) ||
                (current->RootNode->NodeFlags & NodeFlags.Enabled) == 0)
                return new(false, "addon_changed_reinspect", null, null);
            current->ReceiveEvent(type, 0, &gesture, &data);
        }
        return new(true, "dispatched_outcome_unverified", null, null);
    }

    internal static bool CanClickRow(int index, int selected, bool visible, string? expectedLabel, string? label, bool disabled) =>
        index is >= 0 and < 100 && index == selected && visible && !disabled &&
        !string.IsNullOrWhiteSpace(expectedLabel) && string.Equals(expectedLabel, label, StringComparison.Ordinal);

    private unsafe AddonControlResult ReadBack(string addon, Reference reference, int? value, bool? check)
    {
        if (reference.Generation != generations.GetValueOrDefault(addon)) return new(false, "addon_recreated", null, null);
        AtkUnitBase* unit = gui.GetAddonByName<AtkUnitBase>(addon, 1);
        if (unit == null || !unit->IsReady) return new(false, "addon_closed", null, null);
        AtkUldManager* uld = &unit->UldManager;
        foreach (int id in reference.Path)
        {
            AtkResNode* parent = Find(uld, id);
            AtkComponentNode* cn = parent == null ? null : parent->GetAsAtkComponentNode();
            if (cn == null || cn->GetComponent() == null) return new(false, "component_changed", null, null);
            uld = &cn->GetComponent()->UldManager;
        }
        AtkResNode* node = Find(uld, reference.NodeId);
        if (node == null || Fingerprint(unit, node) != reference.Fingerprint) return new(false, "component_changed", null, null);
        AtkComponentNode* currentNode = node->GetAsAtkComponentNode();
        AtkComponentBase* component = currentNode == null ? null : currentNode->GetComponent();
        if (component == null || component->GetComponentType().ToString() != reference.Kind) return new(false, "component_changed", null, null);
        var list = GetList(component, reference.Kind);
        if (value.HasValue && reference.Kind is "List" or "DropDownList" && list == null)
            return new(false, "component_changed", null, null);
        int? actualValue = value.HasValue ? list != null ? list->SelectedItemIndex : ((AtkComponentNumericInput*)component)->Value : null;
        bool? actualCheck = check.HasValue ? ((AtkComponentButton*)component)->IsChecked : null;
        bool matched = value == actualValue && check == actualCheck;
        return new(matched, matched ? "value_read_back" : "value_mismatch", actualValue, actualCheck);
    }

    private static unsafe AtkResNode* Find(AtkUldManager* uld, int id)
    {
        AtkResNode* result = null;
        foreach (var entry in uld->Nodes)
        {
            AtkResNode* node = entry;
            if (node == null || node->NodeId != id) continue;
            if (result != null && result != node) throw new InvalidOperationException("ambiguous_node_id");
            result = node;
        }
        return result;
    }

    public void Dispose()
    {
        lifecycle.UnregisterListener(AddonEvent.PostSetup, Invalidate);
        lifecycle.UnregisterListener(AddonEvent.PreFinalize, Invalidate);
    }

    private sealed record Reference(string Addon, int[] Path, int NodeId, string Kind, string? Label, string Fingerprint, long Generation);
}

[MemoryPackable]
public sealed partial record AddonControl(string Reference, int NodeId, int[] ComponentPath, string Kind, string? Label,
    bool Visible, bool Enabled, float LocalX, float LocalY, float ScreenX, float ScreenY, float Width, float Height, int? Value, bool? Checked,
    int? SelectedRow, AddonListRow[] Rows, bool RowsTruncated);
[MemoryPackable]
public sealed partial record AddonListRow(int Index, string Label, bool Disabled);
[MemoryPackable]
public sealed partial record AddonControlsSnapshot(string Addon, DateTimeOffset CapturedAt, AddonControl[] Controls, bool Truncated);
[MemoryPackable]
public sealed partial record AddonControlResult(bool Success, string Status, int? Value, bool? Checked);
