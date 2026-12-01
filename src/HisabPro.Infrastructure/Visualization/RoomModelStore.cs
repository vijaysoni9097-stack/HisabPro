using System.Security.Cryptography;
using HisabPro.Infrastructure.Persistence;

namespace HisabPro.Infrastructure.Visualization;

public sealed class RoomModelStore
{
    public const long ModelBytes = 238434293;
    public const string ModelSha256 = "fea729ab6c5d338bc79ad3d986b073e6faa12c97255eafd78a1f7145326e534e";
    public const string ModelRevision = "a8e2807c3479bc617b37d8ed53e68660b3fa1ebb";
    public static readonly Uri ModelUri = new($"https://huggingface.co/JElvis/upernet-convnext-tiny-ade-onnx/resolve/{ModelRevision}/model.onnx");
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(15) };
    private readonly string path;
    private readonly HttpClient http;
    private readonly Uri uri;
    private readonly long expectedBytes;
    private readonly string expectedHash;
    private bool verified;
    public RoomModelStore() : this(Path.Combine(LocalDatabase.GetApplicationDataDirectory(), "models", "room-upernet-v1.onnx"), Http, ModelUri, ModelBytes, ModelSha256) { }
    internal RoomModelStore(string path, HttpClient http, Uri uri, long bytes, string hash)
    {
        this.path = path; this.http = http; this.uri = uri; expectedBytes = bytes; expectedHash = hash;
    }

    public async Task<string> EnsureAsync(IProgress<string>? progress, CancellationToken cancellation)
    {
        await Gate.WaitAsync(cancellation);
        string? temporary = null;
        try
        {
            if (verified && File.Exists(path)) return path;
            progress?.Report("Checking the free AI model on this computer…");
            if (File.Exists(path) && new FileInfo(path).Length == expectedBytes)
            {
                await using var cached = File.OpenRead(path);
                if (Convert.ToHexStringLower(await SHA256.HashDataAsync(cached, cancellation)) == expectedHash)
                {
                    verified = true; return path;
                }
            }
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            temporary = path + "." + Guid.NewGuid().ToString("N") + ".download";
            progress?.Report("First use: downloading the free 238 MB AI model. Room photos stay on this computer.");
            using var response = await http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellation);
            response.EnsureSuccessStatusCode();
            if (response.RequestMessage?.RequestUri?.Scheme is { } scheme && scheme != "https") throw new InvalidDataException("The AI model download must use HTTPS.");
            if (response.Content.Headers.ContentLength is { } length && length != expectedBytes) throw new InvalidDataException("The AI model download has an unexpected size.");
            await using var input = await response.Content.ReadAsStreamAsync(cancellation);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long total = 0, lastReport = 0;
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Options = FileOptions.Asynchronous };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            await using (var output = new FileStream(temporary, options))
            {
                var buffer = new byte[131072]; int count;
                while ((count = await input.ReadAsync(buffer, cancellation)) > 0)
                {
                    total += count;
                    if (total > expectedBytes) throw new InvalidDataException("The AI model download is too large.");
                    hash.AppendData(buffer, 0, count); await output.WriteAsync(buffer.AsMemory(0, count), cancellation);
                    if (total - lastReport >= 5_000_000)
                    {
                        progress?.Report($"Downloading free AI: {total / 1_000_000} / {expectedBytes / 1_000_000} MB. You can cancel and retry later.");
                        lastReport = total;
                    }
                }
                await output.FlushAsync(cancellation);
            }
            cancellation.ThrowIfCancellationRequested();
            if (total != expectedBytes || Convert.ToHexStringLower(hash.GetHashAndReset()) != expectedHash)
                throw new InvalidDataException("The AI model did not pass its integrity check. Try the download again.");
            File.Move(temporary, path, true); temporary = null;
            await using var license = typeof(RoomModelStore).Assembly.GetManifestResourceStream("HisabPro.RoomAI.LICENSE.txt");
            if (license is not null)
            {
                using var reader = new StreamReader(license);
                await File.WriteAllTextAsync(Path.Combine(Path.GetDirectoryName(path)!, "ROOM_AI_LICENSE.txt"), await reader.ReadToEndAsync(cancellation), cancellation);
            }
            verified = true; return path;
        }
        catch (HttpRequestException e) { throw new InvalidOperationException("Could not download the free AI model. Connect to the internet for the first download and try again. No API key or payment is needed.", e); }
        finally
        {
            if (temporary is not null) { try { File.Delete(temporary); } catch (IOException) { } }
            Gate.Release();
        }
    }
}
