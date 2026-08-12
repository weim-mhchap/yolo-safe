using YoloSafe.Core.Models;

namespace YoloSafe.Core.Abstractions;

/// <summary>
/// Describes a detection model independently of a particular video-frame implementation.
/// </summary>
public interface IDetectionModel
{
    string Purpose { get; }

    string Version { get; }
}

/// <summary>
/// A typed detection-model contract used by infrastructure frame adapters.
/// </summary>
public interface IDetectionModel<in TFrame> : IDetectionModel
{
    ValueTask<IReadOnlyList<Detection>> DetectAsync(TFrame frame, CancellationToken cancellationToken);
}
