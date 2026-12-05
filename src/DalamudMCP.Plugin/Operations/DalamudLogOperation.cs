using System.Text;
using DalamudMCP.Protocol;
using Manifold;
using MemoryPack;

namespace DalamudMCP.Plugin.Operations;

[Operation("plugin.inspect.log", Description = "Reads a bounded tail or next chunk of dalamud.log. Cursor resets on rotation. Lines mentioning credentials are omitted.", Summary = "Reads Dalamud logs.")]
[CliCommand("plugin", "log")]
[McpTool("get_dalamud_log")]
public sealed partial class DalamudLogOperation : IOperation<DalamudLogOperation.Request, DalamudLogResult>
{
    private static readonly string[] CredentialWords = ["authorization", "bearer ", "token", "password", "secret", "api_key", "apikey"];
    public ValueTask<DalamudLogResult> ExecuteAsync(Request request, OperationContext context)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "XIVLauncher", "dalamud.log");
        return ValueTask.FromResult(Read(path, request));
    }

    internal static DalamudLogResult Read(string path, Request request)
    {
        const int byteLimit = 262144;
        if (!File.Exists(path))
            return new([], null, false, false, "log_not_found");
        using FileStream stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        long stamp = File.GetCreationTimeUtc(path).Ticks;
        long offset = Math.Max(0, stream.Length - byteLimit);
        bool reset = false;
        if (request.Cursor is not null)
        {
            string[] parts = request.Cursor.Split(':');
            if (parts.Length != 2 || !long.TryParse(parts[0], out long oldStamp) || !long.TryParse(parts[1], out long oldOffset) || oldOffset < 0)
                throw new ArgumentException("Invalid log cursor.");
            reset = oldStamp != stamp || oldOffset > stream.Length;
            if (!reset) offset = oldOffset;
        }
        stream.Position = offset;
        byte[] buffer = new byte[(int)Math.Min(byteLimit, stream.Length - offset)];
        int count = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
        int lastNewline = count == 0 ? -1 : Array.LastIndexOf(buffer, (byte)'\n', count - 1, count);
        int consumed = lastNewline + 1;
        bool discardedOversizeLine = consumed == 0 && count == byteLimit;
        if (discardedOversizeLine) consumed = count;
        string text = discardedOversizeLine ? string.Empty : Encoding.UTF8.GetString(buffer, 0, consumed);
        if ((request.Cursor is null || reset) && offset > 0)
        {
            int first = text.IndexOf('\n');
            text = first >= 0 ? text[(first + 1)..] : string.Empty;
        }
        string[] lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.TrimEnd('\r'))
            .Where(line => !ContainsCredential(line))
            .Where(line => string.IsNullOrWhiteSpace(request.PluginName) || line.Contains(request.PluginName, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        int limit = Math.Clamp(request.Limit ?? 100, 1, 500);
        return new(lines.TakeLast(limit).ToArray(), $"{stamp}:{offset + consumed}", reset,
            lines.Length > limit || offset + consumed < stream.Length || discardedOversizeLine,
            discardedOversizeLine ? "oversize_line_discarded" : null);
    }

    private static bool ContainsCredential(string line) =>
        CredentialWords
            .Any(word => line.Contains(word, StringComparison.OrdinalIgnoreCase));

    [MemoryPackable, ProtocolOperation("plugin.inspect.log")]
    public sealed partial class Request
    {
        [Option("plugin-name", Description = "Optional text filter for plugin name.", Required = false)]
        public string? PluginName { get; init; }
        [Option("cursor", Description = "Cursor from the prior result.", Required = false)]
        public string? Cursor { get; init; }
        [Option("limit", Description = "Maximum lines, 1 to 500. Omitted older lines set truncated.", Required = false)]
        public int? Limit { get; init; }
    }
}
[MemoryPackable]
public sealed partial record DalamudLogResult(string[] Lines, string? NextCursor, bool CursorReset, bool Truncated, string? Error);
