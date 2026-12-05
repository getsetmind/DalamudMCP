using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

namespace DalamudMCP.Plugin.Hosting;

public interface IDevPluginRegistrar
{
    public ValueTask<PluginManagementResult> RegisterDevAsync(string pluginName, string dllPath, string expectedSha256, bool dryRun, CancellationToken cancellationToken);
}

internal sealed partial class DalamudPluginManagerAdapter
{
    public async ValueTask<PluginManagementResult> RegisterDevAsync(
        string pluginName, string dllPath, string expectedSha256, bool dryRun, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            ValidateDevArtifact(pluginName, dllPath, expectedSha256);
            if (string.Equals(pluginName, currentPluginName, StringComparison.OrdinalIgnoreCase))
                return Failure(pluginName, "register-dev", dryRun, "self_management_blocked", "Cannot register another copy of this MCP host.");
            EnsureSupportedDalamud();
            object manager = pluginManager.Value;
            object? existing = FindInstalledPlugin(manager, pluginName);
            if (existing is not null)
                return Failure(pluginName, "register-dev", dryRun, "already_registered", "This InternalName is already registered; inspect it before using lifecycle operations.");

            Type manifestType = GetRequiredType("Dalamud.Plugin.Internal.Types.Manifest.LocalPluginManifest");
            MethodInfo loadManifest = manifestType.GetMethod("Load", BindingFlags.Public | BindingFlags.Static, [typeof(FileInfo)])
                ?? throw new MissingMethodException(manifestType.FullName, "Load");
            object manifest = loadManifest.Invoke(null, [new FileInfo(Path.ChangeExtension(dllPath, ".json"))])
                ?? throw new InvalidOperationException("Manifest could not be loaded.");
            Type locationType = GetRequiredType("Dalamud.Configuration.DevPluginLocationSettings");
            object location = Activator.CreateInstance(locationType)
                ?? throw new InvalidOperationException("Could not create a development location.");
            locationType.GetProperty("Path")!.SetValue(location, dllPath);
            locationType.GetProperty("IsEnabled")!.SetValue(location, true);
            if (dryRun)
                return Success(pluginName, "register-dev", true, "dry_run", null, null, null, null,
                    "Validated DLL identity, hash and manifest; no registration or loading performed.", expectedSha256);

            cancellationToken.ThrowIfCancellationRequested();
            // Once submitted, await Dalamud's registration instead of abandoning an in-flight mutation.
            object? registered = await InvokeTaskWithResultAsync(manager, "LoadPluginAsync", CancellationToken.None,
                new FileInfo(dllPath), manifest, CreateEnum("Dalamud.Plugin.PluginLoadReason", "Installer"),
                location, false, true, null).ConfigureAwait(false);
            if (registered is null || FindInstalledPlugin(manager, pluginName) is null)
                return Failure(pluginName, "register-dev", false, "registration_unverified", "Dalamud did not expose the registered plugin.");
            return Success(pluginName, "register-dev", false, "registered", null, GetPluginState(registered),
                GetVersion(registered), null, "Registered for this session without loading. Use plugin lifecycle load to start it.", expectedSha256);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return Failure(pluginName, "register-dev", dryRun, "registration_failed", Unwrap(exception).Message);
        }
    }

    internal static void ValidateDevArtifact(string pluginName, string dllPath, string expectedSha256)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginName);
        ArgumentException.ThrowIfNullOrWhiteSpace(dllPath);
        if (!Path.IsPathFullyQualified(dllPath) || dllPath.StartsWith(@"\\", StringComparison.Ordinal) ||
            !string.Equals(Path.GetExtension(dllPath), ".dll", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("An absolute local DLL path is required.", nameof(dllPath));
        if (!string.Equals(Path.GetFileNameWithoutExtension(dllPath), pluginName, StringComparison.Ordinal))
            throw new ArgumentException("DLL filename must match the explicit plugin InternalName.", nameof(pluginName));
        using FileStream dll = File.OpenRead(dllPath);
        string actualHash = Convert.ToHexString(SHA256.HashData(dll));
        if (!string.Equals(actualHash, expectedSha256, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("DLL SHA256 does not match the reviewed artifact.", nameof(expectedSha256));
        if (!string.Equals(AssemblyName.GetAssemblyName(dllPath).Name, pluginName, StringComparison.Ordinal))
            throw new ArgumentException("Assembly name does not match InternalName.", nameof(pluginName));
        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(Path.ChangeExtension(dllPath, ".json")));
        if (document.RootElement.GetProperty("InternalName").GetString() != pluginName ||
            document.RootElement.GetProperty("DalamudApiLevel").GetInt32() != SupportedDalamudApiLevel)
            throw new ArgumentException("Manifest identity or API level does not match.", nameof(dllPath));
    }
}
