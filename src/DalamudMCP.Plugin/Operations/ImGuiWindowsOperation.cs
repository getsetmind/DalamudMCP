using System.Runtime.InteropServices;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin;
using DalamudMCP.Protocol;
using Manifold;
using MemoryPack;

namespace DalamudMCP.Plugin.Operations;

[Operation("imgui.windows", Description = "Reads ImGui window names, positions and active/hidden state on the draw thread. Does not inject input or expose a semantic widget tree.", Summary = "Observes plugin windows.")]
[CliCommand("imgui", "windows")]
[McpTool("imgui_windows")]
public sealed partial class ImGuiWindowsOperation(IDalamudPluginInterface pi) : IOperation<ImGuiWindowsOperation.Request, ImGuiWindowSnapshot>
{
    public async ValueTask<ImGuiWindowSnapshot> ExecuteAsync(Request request, OperationContext context)
    {
        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(context.CancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(5));
        TaskCompletionSource<ImGuiWindowSnapshot> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnDraw()
        {
            try { completion.TrySetResult(Read(request)); }
            catch (Exception exception) { completion.TrySetException(exception); }
        }
        pi.UiBuilder.Draw += OnDraw;
        try { return await completion.Task.WaitAsync(deadline.Token).ConfigureAwait(false); }
        finally { pi.UiBuilder.Draw -= OnDraw; }
    }

    private static unsafe ImGuiWindowSnapshot Read(Request request)
    {
        var windows = ImGui.GetCurrentContext().Windows;
        List<ImGuiWindowInfo> result = [];
        for (int i = 0; i < windows.Size; i++)
        {
            var window = windows[i];
            string name = Marshal.PtrToStringUTF8((nint)window.Name) ?? string.Empty;
            if (request.Contains is not null && !name.Contains(request.Contains, StringComparison.OrdinalIgnoreCase)) continue;
            if ((request.VisibleOnly ?? true) && (!window.Active || window.Hidden)) continue;
            result.Add(new(name, window.Active, window.Hidden, window.Pos.X, window.Pos.Y, window.Size.X, window.Size.Y));
        }
        int limit = Math.Clamp(request.Limit ?? 50, 1, 200);
        return new(DateTimeOffset.UtcNow, result.Take(limit).ToArray(), result.Count > limit);
    }

    [MemoryPackable, ProtocolOperation("imgui.windows")]
    public sealed partial class Request
    {
        [Option("contains", Description = "Filter window names.", Required = false)] public string? Contains { get; init; }
        [Option("visible-only", Description = "Only active, nonhidden windows. Default true.", Required = false)] public bool? VisibleOnly { get; init; }
        [Option("limit", Description = "Maximum windows, 1 to 200.", Required = false)] public int? Limit { get; init; }
    }
}
[MemoryPackable]
public sealed partial record ImGuiWindowInfo(string Name, bool Active, bool Hidden, float X, float Y, float Width, float Height);
[MemoryPackable]
public sealed partial record ImGuiWindowSnapshot(DateTimeOffset CapturedAt, ImGuiWindowInfo[] Windows, bool Truncated);
