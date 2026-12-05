using System.Diagnostics;
using System.Reflection;
using Dalamud.Plugin;
using DalamudMCP.Plugin.Hosting;
using DalamudMCP.Protocol;
using Manifold;
using MemoryPack;

namespace DalamudMCP.Plugin.Operations;

[Operation("plugin.inspect.runtime", Description = "Reports loaded assembly identities separately from the game version file on disk. Disk game version does not prove the running executable build.", Summary = "Inspects runtime versions.")]
[CliCommand("session", "runtime")]
[McpTool("get_runtime_info")]
public sealed partial class RuntimeInfoOperation(IPluginBuildInspector inspector, IDalamudPluginInterface pi)
    : IOperation<RuntimeInfoOperation.Request, RuntimeInfo>
{
    public ValueTask<RuntimeInfo> ExecuteAsync(Request request, OperationContext context)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        Assembly dalamud = typeof(IDalamudPluginInterface).Assembly;
        using Process process = Process.GetCurrentProcess();
        string? executable = process.MainModule?.FileName;
        string? versionPath = executable is null ? null : Path.Combine(Path.GetDirectoryName(executable)!, "ffxivgame.ver");
        string? diskVersion = null;
        string? reason = null;
        try { if (versionPath is not null && File.Exists(versionPath)) diskVersion = File.ReadAllText(versionPath).Trim(); else reason = "game_version_file_unavailable"; }
        catch (IOException) { reason = "game_version_file_unreadable"; }
        return ValueTask.FromResult(new RuntimeInfo(Environment.ProcessId, executable, diskVersion, versionPath, reason,
            dalamud.GetName().Version?.ToString(), dalamud.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion,
            dalamud.ManifestModule.ModuleVersionId.ToString(), inspector.Inspect(pi.InternalName)));
    }
    [MemoryPackable, ProtocolOperation("plugin.inspect.runtime")]
    public sealed partial record Request;
}
[MemoryPackable]
public sealed partial record RuntimeInfo(int ProcessId, string? ExecutablePath, string? GameVersionOnDisk, string? GameVersionSource,
    string? GameVersionError, string? DalamudAssemblyVersion, string? DalamudInformationalVersion, string DalamudLoadedMvid, PluginBuildSnapshot Plugin);
