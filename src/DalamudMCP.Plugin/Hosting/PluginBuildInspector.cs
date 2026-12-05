using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using MemoryPack;

namespace DalamudMCP.Plugin.Hosting;

public interface IPluginBuildInspector
{
    public PluginBuildSnapshot Inspect(string pluginName);
}

internal sealed partial class DalamudPluginManagerAdapter : IPluginBuildInspector
{
    public PluginBuildSnapshot Inspect(string pluginName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginName);
        try
        {
            EnsureSupportedDalamud();
            object? plugin = FindInstalledPlugin(pluginManager.Value, pluginName);
            if (plugin is null)
                return new(pluginName, "NotRegistered", null, null, null, null, false, "plugin_not_found");
            string? path = (GetOptionalProperty(plugin, "DllFile") as FileInfo)?.FullName;
            string state = GetPluginState(plugin) ?? "Unknown";
            Assembly? assembly = GetOptionalProperty(plugin, "Assembly") as Assembly;
            string? loaded = state == "Loaded" ? assembly?.ManifestModule.ModuleVersionId.ToString() : null;
            string? fileMvid = path is null ? null : ReadFileMvid(path);
            return new(pluginName, state, GetVersion(plugin), path, loaded, fileMvid,
                loaded is not null && loaded == fileMvid, fileMvid is null ? "file_identity_unavailable" : null);
        }
        catch (Exception exception)
        {
            return new(pluginName, "Unknown", null, null, null, null, false, Unwrap(exception).Message);
        }
    }

    internal static string ReadFileMvid(string path)
    {
        using FileStream stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using PEReader pe = new(stream);
        MetadataReader metadata = pe.GetMetadataReader();
        return metadata.GetGuid(metadata.GetModuleDefinition().Mvid).ToString();
    }
}

[MemoryPackable]
public sealed partial record PluginBuildSnapshot(string PluginName, string State, string? Version, string? FilePath,
    string? LoadedMvid, string? FileMvid, bool BuildMatches, string? Error);
