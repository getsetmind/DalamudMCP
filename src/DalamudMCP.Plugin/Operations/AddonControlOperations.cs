using DalamudMCP.Plugin.Services;
using DalamudMCP.Protocol;
using Manifold;
using MemoryPack;

namespace DalamudMCP.Plugin.Operations;

[Operation("addon.controls", Description = "Inspects native UI controls with labels, component paths and single-use references invalidated on addon lifecycle changes. Coordinates explicitly distinguish local and screen positions.", Summary = "Inspects addon controls.")]
[CliCommand("addon", "controls")]
[McpTool("list_addon_elements")]
public sealed partial class AddonControlsOperation(AddonControlService controls) : IOperation<AddonControlsOperation.Request, AddonControlsSnapshot>
{
    public ValueTask<AddonControlsSnapshot> ExecuteAsync(Request request, OperationContext context) => controls.InspectAsync(request.AddonName, request.Limit ?? 100, context.CancellationToken);
    [MemoryPackable, ProtocolOperation("addon.controls")]
    public sealed partial class Request
    {
        [Option("addon", Description = "Addon name.")] public string AddonName { get; init; } = string.Empty;
        [Option("limit", Description = "Maximum nodes, 1 to 500.", Required = false)] public int? Limit { get; init; }
    }
}

[Operation("addon.control", Description = "Uses an inspected single-use reference to click a button or the addon root, select a row, click a selected visible list row or set numeric/checkbox state. Click dispatch is not outcome confirmation; inspect the resulting UI. Setting a value does not submit a dialog.", Summary = "Operates an inspected control.")]
[CliCommand("addon", "control")]
[McpTool("operate_addon_control")]
public sealed partial class AddonControlOperation(AddonControlService controls) : IOperation<AddonControlOperation.Request, AddonControlResult>
{
    public ValueTask<AddonControlResult> ExecuteAsync(Request request, OperationContext context) => controls.ActAsync(request.AddonName,
        request.Reference, request.Action, request.Value, request.Checked, request.ExpectedRowLabel, context.CancellationToken);
    [MemoryPackable, ProtocolOperation("addon.control")]
    public sealed partial class Request
    {
        [Option("addon", Description = "Addon name matching the inspected reference.")] public string AddonName { get; init; } = string.Empty;
        [Option("reference", Description = "Single-use reference from list_addon_elements.")] public string Reference { get; init; } = string.Empty;
        [Option("action", Description = "click (button, selected list row, or visible root Res without a value), set-number, set-checked, select-row, or close (root only). Inspect the result before continuing.")] public string Action { get; init; } = string.Empty;
        [Option("value", Description = "Requested numeric value or zero-based row index.", Required = false)] public int? Value { get; init; }
        [Option("checked", Description = "Requested checkbox state.", Required = false)] public bool? Checked { get; init; }
        [Option("expected-row-label", Description = "Exact observed row label, required for select-row and clicking a list row. Reinspect selection before clicking.", Required = false)] public string? ExpectedRowLabel { get; init; }
    }
}
