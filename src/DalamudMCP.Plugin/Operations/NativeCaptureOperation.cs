using System.Diagnostics;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using DalamudMCP.Protocol;
using Manifold;
using MemoryPack;

namespace DalamudMCP.Plugin.Operations;

[Operation("game.capture", Description = "Captures the game render viewport without foregrounding its window. Reuse capture-id to crop the same cached image; cache holds up to 4 images/64 MiB for 60 seconds. Does not save files.", Summary = "Captures or crops a game image.")]
[CliCommand("game", "capture")]
[McpTool("capture_game_render")]
public sealed partial class NativeCaptureOperation(IDalamudPluginInterface pi, ITextureProvider textures, ITextureReadbackProvider readback)
    : IOperation<NativeCaptureOperation.Request, NativeCaptureResult>
{
    private readonly Dictionary<string, CachedImage> cache = new(StringComparer.Ordinal);

    public async ValueTask<NativeCaptureResult> ExecuteAsync(Request request, OperationContext context)
    {
        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(context.CancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
        CancellationToken ct = deadline.Token;
        foreach (string key in cache.Where(pair => Stopwatch.GetElapsedTime(pair.Value.Timestamp).TotalSeconds > 60).Select(pair => pair.Key).ToArray())
            cache.Remove(key);
        string id;
        CachedImage source;
        if (request.CaptureId is not null)
        {
            id = request.CaptureId;
            if (!cache.TryGetValue(id, out source!)) throw new ArgumentException("capture_id_expired_or_unknown");
        }
        else
        {
            TaskCompletionSource<uint> viewport = new(TaskCreationOptions.RunContinuationsAsynchronously);
            void OnDraw() => viewport.TrySetResult(ImGui.GetMainViewport().ID);
            pi.UiBuilder.Draw += OnDraw;
            uint viewportId;
            try { viewportId = await viewport.Task.WaitAsync(ct).ConfigureAwait(false); }
            finally { pi.UiBuilder.Draw -= OnDraw; }
            using IDalamudTextureWrap wrap = await textures.CreateFromImGuiViewportAsync(new ImGuiViewportTextureArgs
            {
                ViewportId = viewportId,
                AutoUpdate = false,
                TakeBeforeImGuiRender = false
            }, cancellationToken: ct).ConfigureAwait(false);
            byte[] bytes = await Encode(wrap, ct).ConfigureAwait(false);
            if (bytes.Length > 64 * 1024 * 1024) throw new InvalidOperationException("capture_exceeds_cache_limit");
            while (cache.Count >= 4 || cache.Values.Sum(image => (long)image.Png.Length) + bytes.Length > 64 * 1024 * 1024)
                cache.Remove(cache.MinBy(pair => pair.Value.Timestamp).Key);
            source = new(bytes, wrap.Width, wrap.Height, DateTimeOffset.UtcNow, Stopwatch.GetTimestamp());
            id = Guid.NewGuid().ToString("N");
            cache.Add(id, source);
        }
        var region = ValidateRegion(source.Width, source.Height, request.X, request.Y, request.Width, request.Height);
        int maxDimension = request.MaxDimension ?? 1280;
        if (maxDimension is < 256 or > 3840) throw new ArgumentException("max-dimension must be 256 to 3840.");
        double scale = Math.Min(1, (double)maxDimension / Math.Max(region.Width, region.Height));
        int width = Math.Max(1, (int)Math.Round(region.Width * scale));
        int height = Math.Max(1, (int)Math.Round(region.Height * scale));
        using IDalamudTextureWrap decoded = await textures.CreateFromImageAsync(source.Png, cancellationToken: ct).ConfigureAwait(false);
        using IDalamudTextureWrap modified = await textures.CreateFromExistingTextureAsync(decoded, new TextureModificationArgs
        {
            Uv0 = new Vector2((float)region.X / source.Width, (float)region.Y / source.Height),
            Uv1 = new Vector2((float)(region.X + region.Width) / source.Width, (float)(region.Y + region.Height) / source.Height),
            NewWidth = width,
            NewHeight = height,
            MakeOpaque = true
        }, leaveWrapOpen: true, cancellationToken: ct).ConfigureAwait(false);
        byte[] png = await Encode(modified, ct).ConfigureAwait(false);
        return new(id, source.CapturedAt, source.Width, source.Height, width, height, region.X, region.Y,
            region.Width, region.Height, "dalamudRenderViewport", "image/png", Convert.ToBase64String(png));
    }

    private async Task<byte[]> Encode(IDalamudTextureWrap wrap, CancellationToken ct)
    {
        Guid pngGuid = readback.GetSupportedImageEncoderInfos().First(info => info.MimeTypes.Contains("image/png")).ContainerGuid;
        using MemoryStream output = new();
        await readback.SaveToStreamAsync(wrap, pngGuid, output, leaveWrapOpen: true, leaveStreamOpen: true, cancellationToken: ct).ConfigureAwait(false);
        return output.ToArray();
    }

    internal static (int X, int Y, int Width, int Height) ValidateRegion(int sourceWidth, int sourceHeight, int? x, int? y, int? width, int? height)
    {
        int left = x ?? 0, top = y ?? 0, w = width ?? sourceWidth, h = height ?? sourceHeight;
        if (left < 0 || top < 0 || w <= 0 || h <= 0 || (long)left + w > sourceWidth || (long)top + h > sourceHeight)
            throw new ArgumentException("Crop must be inside the source image.");
        return (left, top, w, h);
    }

    [MemoryPackable, ProtocolOperation("game.capture")]
    public sealed partial class Request
    {
        [Option("capture-id", Description = "Reuse an existing image instead of capturing a new frame.", Required = false)] public string? CaptureId { get; init; }
        [Option("x", Description = "Crop left in source pixels.", Required = false)] public int? X { get; init; }
        [Option("y", Description = "Crop top in source pixels.", Required = false)] public int? Y { get; init; }
        [Option("width", Description = "Crop width in source pixels.", Required = false)] public int? Width { get; init; }
        [Option("height", Description = "Crop height in source pixels.", Required = false)] public int? Height { get; init; }
        [Option("max-dimension", Description = "Maximum output dimension, 256 to 3840.", Required = false)] public int? MaxDimension { get; init; }
    }
    private sealed record CachedImage(byte[] Png, int Width, int Height, DateTimeOffset CapturedAt, long Timestamp);
}

[MemoryPackable]
public sealed partial record NativeCaptureResult(string CaptureId, DateTimeOffset CapturedAt, int SourceWidth, int SourceHeight,
    int Width, int Height, int CropX, int CropY, int CropWidth, int CropHeight, string Backend, string MimeType, string Base64Data);
