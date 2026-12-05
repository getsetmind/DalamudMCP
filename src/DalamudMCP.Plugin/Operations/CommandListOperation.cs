using Dalamud.Plugin.Services;
using DalamudMCP.Protocol;
using Manifold;
using MemoryPack;

namespace DalamudMCP.Plugin.Operations;

[Operation("command.list", Description = "Lists registered Dalamud commands and their help text. Does not include native game chat commands.", Summary = "Lists registered commands.")]
[CliCommand("command", "list")]
[McpTool("list_plugin_commands")]
public sealed partial class CommandListOperation(IFramework framework, ICommandManager commands)
    : IOperation<CommandListOperation.Request, CommandListResult>
{
    public async ValueTask<CommandListResult> ExecuteAsync(Request request, OperationContext context)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        return await framework.RunOnFrameworkThread(() =>
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            string query = request.Contains?.Trim() ?? string.Empty;
            CommandEntry[] items = commands.Commands
                .Where(pair => pair.Key.Contains(query, StringComparison.OrdinalIgnoreCase))
                .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => new CommandEntry(pair.Key, pair.Value.HelpMessage)).ToArray();
            int limit = Math.Clamp(request.Limit ?? 100, 1, 500);
            return new CommandListResult(items.Take(limit).ToArray(), items.Length > limit, items.Length);
        }).ConfigureAwait(false);
    }

    [MemoryPackable, ProtocolOperation("command.list")]
    public sealed partial class Request
    {
        [Option("contains", Description = "Filter command names.", Required = false)]
        public string? Contains { get; init; }
        [Option("limit", Description = "Maximum commands, 1 to 500.", Required = false)]
        public int? Limit { get; init; }
    }
}

[MemoryPackable]
public sealed partial record CommandEntry(string Command, string Help);
[MemoryPackable]
public sealed partial record CommandListResult(CommandEntry[] Commands, bool Truncated, int Total);
