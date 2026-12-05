using System.Security.Cryptography;
using System.Text.Json;
using DalamudMCP.Plugin.Hosting;

namespace DalamudMCP.Plugin.Operations.Tests;

public sealed class DevPluginRegistrationTests
{
    [Fact]
    public void Registration_is_a_gated_lifecycle_mutation()
    {
        Assert.True(PluginOperationExposurePolicy.IsUnsafeOperation("plugin.lifecycle.register-dev"));
        Assert.Equal("plugin.lifecycle", PluginOperationMetadataCatalog.Resolve("plugin.lifecycle.register-dev").PermissionScope);
    }

    [Fact]
    public void Validation_requires_matching_hash_and_manifest_identity()
    {
        string directory = Path.Combine(Path.GetTempPath(), "dalamud-registration-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            string path = Path.Combine(directory, "DalamudMCP.dll");
            File.Copy(typeof(DalamudPluginManagerAdapter).Assembly.Location, path);
            string hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
            string manifest = Path.ChangeExtension(path, ".json");
            File.WriteAllText(manifest, JsonSerializer.Serialize(new { InternalName = "DalamudMCP", DalamudApiLevel = 15 }));
            DalamudPluginManagerAdapter.ValidateDevArtifact("DalamudMCP", path, hash);
            Assert.Throws<ArgumentException>(() => DalamudPluginManagerAdapter.ValidateDevArtifact("DalamudMCP", path, new string('0', 64)));
            File.WriteAllText(manifest, JsonSerializer.Serialize(new { InternalName = "OtherPlugin", DalamudApiLevel = 15 }));
            Assert.Throws<ArgumentException>(() => DalamudPluginManagerAdapter.ValidateDevArtifact("DalamudMCP", path, hash));
            File.WriteAllText(manifest, JsonSerializer.Serialize(new { InternalName = "DalamudMCP", DalamudApiLevel = 99 }));
            Assert.Throws<ArgumentException>(() => DalamudPluginManagerAdapter.ValidateDevArtifact("DalamudMCP", path, hash));
        }
        finally
        {
            File.Delete(Path.Combine(directory, "DalamudMCP.dll"));
            File.Delete(Path.Combine(directory, "DalamudMCP.json"));
            Directory.Delete(directory);
        }
    }
}
