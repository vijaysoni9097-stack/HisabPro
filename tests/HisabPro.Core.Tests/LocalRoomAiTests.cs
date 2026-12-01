using System.Net;
using System.Security.Cryptography;
using HisabPro.Core.Visualization;
using HisabPro.Infrastructure.Visualization;
using Xunit;

namespace HisabPro.Core.Tests;

public class LocalRoomAiTests
{
    [Fact]
    public void NativeCpuAiRuntimeLoadsWithoutDownloadingAModel()
    {
        var environment = Microsoft.ML.OnnxRuntime.OrtEnv.Instance();
        environment.DisableTelemetryEvents();
        Assert.Contains("CPUExecutionProvider", environment.GetAvailableProviders());
    }
    [Fact]
    public void SegmentationSeparatesFloorWallAndFurnitureAndRendererRespectsPixelMask()
    {
        const int edge = 16, plane = edge * edge;
        var logits = Enumerable.Repeat(-10f, 150 * plane).ToArray();
        for (int y = 0; y < edge; y++) for (int x = 0; x < edge; x++)
        {
            int p = y * edge + x; logits[p] = 5;
            if (y >= 8) logits[3 * plane + p] = 20;
            if (y is >= 10 and <= 13 && x is >= 5 and <= 10) logits[19 * plane + p] = 30;
        }
        var floor = LocalSurfaceSegmentation.FromLogits(logits, edge, edge, "floor");
        var wall = LocalSurfaceSegmentation.FromLogits(logits, edge, edge, "wall");
        Assert.NotNull(floor.Surface); Assert.NotNull(wall.Surface); Assert.True(floor.Confidence > .9);
        floor.Surface.Validate(); wall.Surface.Validate();
        Assert.False(floor.Surface.PixelMask!.Contains(.5, .7)); // chair
        Assert.True(floor.Surface.PixelMask.Contains(.1, .9));
        Assert.True(wall.Surface.PixelMask!.Contains(.5, .1));
        Assert.False(wall.Surface.PixelMask.Contains(.1, .9));
        var pixels = new RoomPixels(256, 256, Enumerable.Range(0, 65536).SelectMany(_ => new byte[] { 128, 128, 128, 255 }).ToArray());
        var rendered = RoomRenderer.Render(pixels, null, floor.Surface, new(true, 20, 120, 200));
        Assert.Equal((byte)128, rendered.Rgba[(180 * 256 + 128) * 4]);
        Assert.Equal((byte)20, rendered.Rgba[(230 * 256 + 25) * 4]);
        for (int y = 0; y < 256; y++) for (int x = 0; x < 256; x++)
            if (!floor.Surface.PixelMask.Contains((x + .5) / 256, (y + .5) / 256))
                Assert.Equal(pixels.Rgba.AsSpan((y * 256 + x) * 4, 4).ToArray(), rendered.Rgba.AsSpan((y * 256 + x) * 4, 4).ToArray());
        var copy = floor.Surface.Copy(); copy.PixelMask!.Pixels[0] = 1;
        Assert.Equal((byte)0, floor.Surface.PixelMask.Pixels[0]);
    }

    [Fact]
    public void UncertainMissingInvalidOrCancelledSegmentationDoesNotInventASurface()
    {
        var uncertain = new float[150 * 16 * 16];
        Assert.Null(LocalSurfaceSegmentation.FromLogits(uncertain, 16, 16, "wall").Surface);
        Assert.Null(LocalSurfaceSegmentation.FromLogits(uncertain, 16, 16, "floor").Surface);
        Assert.Throws<InvalidDataException>(() => LocalSurfaceSegmentation.FromLogits(uncertain, 16, 16, "ceiling"));
        Assert.Throws<InvalidDataException>(() => LocalSurfaceSegmentation.FromLogits([], 16, 16, "floor"));
        uncertain[0] = float.NaN;
        Assert.Throws<InvalidDataException>(() => LocalSurfaceSegmentation.FromLogits(uncertain, 16, 16, "floor"));
        Assert.Throws<OperationCanceledException>(() => LocalSurfaceSegmentation.FromLogits(uncertain, 16, 16, "floor", new CancellationToken(true)));
    }

    [Fact]
    public async Task ModelIsVerifiedOnceThenReusedWithoutInternetIncludingAfterRestart()
    {
        var directory = Path.Combine(Path.GetTempPath(), "hisabpro-room-model-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var data = Enumerable.Range(0, 200).Select(i => (byte)i).ToArray(); var handler = new Handler(data);
            using var http = new HttpClient(handler); var path = Path.Combine(directory, "model.onnx");
            var store = new RoomModelStore(path, http, new("https://example.test/model.onnx"), data.Length, Convert.ToHexStringLower(SHA256.HashData(data)));
            Assert.Equal(path, await store.EnsureAsync(null, default));
            Assert.Equal(data, await File.ReadAllBytesAsync(path)); Assert.Equal(1, handler.Calls);
            handler.Fail = true;
            await store.EnsureAsync(null, default);
            var restarted = new RoomModelStore(path, http, new("https://example.test/model.onnx"), data.Length, Convert.ToHexStringLower(SHA256.HashData(data)));
            await restarted.EnsureAsync(null, default); Assert.Equal(1, handler.Calls);
            Assert.Empty(Directory.GetFiles(directory, "*.download"));
        }
        finally { Directory.Delete(directory, true); }
    }

    [Fact]
    public async Task CorruptOrInterruptedDownloadsAreNeverInstalledAndLeaveNoPartialFile()
    {
        var directory = Path.Combine(Path.GetTempPath(), "hisabpro-room-model-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, "model.onnx"); byte[] bytes = [1, 2, 3, 4];
            using var http = new HttpClient(new Handler(bytes));
            var store = new RoomModelStore(path, http, new("https://example.test/model.onnx"), bytes.Length, new string('0', 64));
            await Assert.ThrowsAsync<InvalidDataException>(() => store.EnsureAsync(null, default));
            Assert.False(File.Exists(path)); Assert.Empty(Directory.GetFiles(directory, "*.download"));
            using var cancellation = new CancellationTokenSource();
            using var interrupted = new HttpClient(new Handler(bytes, cancellation));
            var interruptedStore = new RoomModelStore(path, interrupted, new("https://example.test/model.onnx"), bytes.Length, Convert.ToHexStringLower(SHA256.HashData(bytes)));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => interruptedStore.EnsureAsync(null, cancellation.Token));
            Assert.False(File.Exists(path)); Assert.Empty(Directory.GetFiles(directory, "*.download"));
        }
        finally { Directory.Delete(directory, true); }
    }

    private sealed class Handler(byte[] bytes, CancellationTokenSource? cancellation = null) : HttpMessageHandler
    {
        public int Calls; public bool Fail;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Calls++; if (Fail) throw new HttpRequestException("Offline test.");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                RequestMessage = request,
                Content = cancellation is null ? new ByteArrayContent(bytes) : new StreamContent(new Interrupted(bytes, cancellation))
            });
        }
    }
    private sealed class Interrupted(byte[] bytes, CancellationTokenSource cancellation) : MemoryStream(bytes)
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default)
        {
            var count = await base.ReadAsync(buffer, token); cancellation.Cancel(); return count;
        }
    }
}
