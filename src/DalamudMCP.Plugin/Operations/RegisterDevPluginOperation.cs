using DalamudMCP.Plugin.Hosting;
using DalamudMCP.Protocol;
using Manifold;
using MemoryPack;

namespace DalamudMCP.Plugin.Operations;

[Operation("plugin.lifecycle.register-dev", Description = "Registers a reviewed local development DLL for this session without loading it or changing startup locations. Requires matching InternalName, API level and SHA256.", Summary = "Registers a local development plugin.")]
[ResultFormatter(typeof(RegisterDevPluginOperation.TextFormatter))]
[CliCommand("plugin", "register-dev")]
[McpTool("register_dev_plugin")]
public sealed partial class RegisterDevPluginOperation(IDevPluginRegistrar registrar)
    : IOperation<RegisterDevPluginOperation.Request, PluginManagementResult>
{
    public ValueTask<PluginManagementResult> ExecuteAsync(Request request, OperationContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        return registrar.RegisterDevAsync(request.PluginName, request.DllPath, request.ExpectedSha256, request.DryRun, context.CancellationToken);
    }

    [MemoryPackable]
    [ProtocolOperation("plugin.lifecycle.register-dev")]
    public sealed partial class Request
    {
        [Option("plugin-name", Description = "Exact manifest InternalName, also used for capability-policy checks.")]
        public string PluginName { get; init; } = string.Empty;
        [Option("dll-path", Description = "Absolute local DLL path with a sibling JSON manifest.")]
        public string DllPath { get; init; } = string.Empty;
        [Option("expected-sha256", Description = "SHA256 of the reviewed DLL.")]
        public string ExpectedSha256 { get; init; } = string.Empty;
        [Option("dry-run", Description = "Validate without registering or loading.", Required = false)]
        public bool DryRun { get; init; }
    }

    public sealed class TextFormatter : IResultFormatter<PluginManagementResult>
    {
        public string? FormatText(PluginManagementResult result, OperationContext context) => result.SummaryText;
    }
}
