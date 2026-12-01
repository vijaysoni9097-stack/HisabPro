using HisabPro.Core.Visualization;

namespace HisabPro.Infrastructure.Visualization;

public sealed record RoomDetection(RoomSurface? Surface, double Confidence, string Message);
public interface IRoomDetectionClient
{
    Task<RoomDetection> DetectAsync(byte[] uprightJpeg, string target, CancellationToken cancellation);
}

