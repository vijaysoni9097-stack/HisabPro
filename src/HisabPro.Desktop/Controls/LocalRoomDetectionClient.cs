using HisabPro.Core.Visualization;
using HisabPro.Infrastructure.Visualization;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace HisabPro.Desktop.Controls;

// This detector makes no image-upload requests. Only RoomModelStore downloads a public model.
public sealed class LocalRoomDetectionClient : IRoomDetectionClient
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static InferenceSession? session;
    private static string? sessionPath;
    private readonly RoomModelStore store;
    private readonly IProgress<string>? progress;
    public LocalRoomDetectionClient(IProgress<string>? progress = null, RoomModelStore? store = null) { this.progress = progress; this.store = store ?? new(); }

    public async Task<RoomDetection> DetectAsync(byte[] uprightJpeg, string target, CancellationToken cancellation)
    {
        if (target is not ("floor" or "wall")) throw new InvalidDataException("Choose Floor or Wall.");
        await Gate.WaitAsync(cancellation);
        try
        {
            var modelPath = await store.EnsureAsync(progress, cancellation);
            progress?.Report("Free AI is detecting the surface locally. No room photo is being uploaded…");
            return await Task.Run(() => Infer(modelPath, uprightJpeg, target, cancellation), cancellation);
        }
        catch (OnnxRuntimeException e) when (cancellation.IsCancellationRequested) { throw new OperationCanceledException("Local detection cancelled.", e, cancellation); }
        catch (OnnxRuntimeException e) { throw new InvalidOperationException("The free AI model could not run on this computer. Try again with other applications closed or install the latest HisabERP build.", e); }
        finally { Gate.Release(); }
    }

    private RoomDetection Infer(string path, byte[] jpeg, string target, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        if (session is null || sessionPath != path)
        {
            OrtEnv.Instance().DisableTelemetryEvents();
            progress?.Report("Loading the free AI model. This can take a moment on the first photo…");
            using var options = new SessionOptions
            {
                IntraOpNumThreads = Math.Clamp(Environment.ProcessorCount / 2, 1, 4),
                InterOpNumThreads = 1, ExecutionMode = ExecutionMode.ORT_SEQUENTIAL,
                GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
                EnableCpuMemArena = false,
            };
            session?.Dispose(); session = null; sessionPath = null;
            var loaded = new InferenceSession(path, options);
            if (!loaded.InputMetadata.ContainsKey("pixel_values") || !loaded.OutputMetadata.ContainsKey("logits"))
            { loaded.Dispose(); throw new InvalidDataException("The downloaded model is incompatible with this visualizer."); }
            session = loaded; sessionPath = path;
        }
        cancellation.ThrowIfCancellationRequested();
        var photo = RoomImageCodec.Decode(jpeg).Pixels;
        const int edge = 512; var values = new float[3 * edge * edge];
        double[] mean = [.485, .456, .406], deviation = [.229, .224, .225];
        for (int y = 0; y < edge; y++)
        {
            cancellation.ThrowIfCancellationRequested();
            double sy = Math.Clamp((y + .5) * photo.Height / edge - .5, 0, photo.Height - 1);
            int y0 = (int)sy, y1 = Math.Min(y0 + 1, photo.Height - 1); double fy = sy - y0;
            for (int x = 0; x < edge; x++)
            {
                double sx = Math.Clamp((x + .5) * photo.Width / edge - .5, 0, photo.Width - 1);
                int x0 = (int)sx, x1 = Math.Min(x0 + 1, photo.Width - 1); double fx = sx - x0;
                for (int c = 0; c < 3; c++)
                {
                    double top = photo.Rgba[(y0 * photo.Width + x0) * 4 + c] * (1 - fx) + photo.Rgba[(y0 * photo.Width + x1) * 4 + c] * fx;
                    double bottom = photo.Rgba[(y1 * photo.Width + x0) * 4 + c] * (1 - fx) + photo.Rgba[(y1 * photo.Width + x1) * 4 + c] * fx;
                    values[c * edge * edge + y * edge + x] = (float)(((top * (1 - fy) + bottom * fy) / 255 - mean[c]) / deviation[c]);
                }
            }
        }
        using var run = new RunOptions();
        using var registration = cancellation.Register(() => run.Terminate = true);
        var inputs = new[] { NamedOnnxValue.CreateFromTensor("pixel_values", new DenseTensor<float>(values, [1, 3, edge, edge])) };
        using var output = session.Run(inputs, ["logits"], run);
        cancellation.ThrowIfCancellationRequested();
        var logits = output.First().AsTensor<float>(); var dimensions = logits.Dimensions.ToArray();
        if (dimensions.Length != 4 || dimensions[0] != 1 || dimensions[1] != 150) throw new InvalidDataException("The local AI returned invalid segmentation data.");
        var result = LocalSurfaceSegmentation.FromLogits(logits.ToArray(), dimensions[3], dimensions[2], target, cancellation);
        return new(result.Surface, result.Confidence, result.Surface is null
            ? "No clear surface was found. Try a better-lit photo with more of the floor or wall visible."
            : "Detected on this computer with free AI. Review the object mask, edges and perspective.");
    }
}
