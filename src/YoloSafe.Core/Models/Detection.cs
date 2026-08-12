using YoloSafe.Core.Geometry;

namespace YoloSafe.Core.Models;

/// <summary>
/// A single object detected in a video frame.
/// </summary>
public sealed record Detection(string Label, float Confidence, NormalizedRect Bounds);
