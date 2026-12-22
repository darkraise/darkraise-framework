using Darkraise.Imaging.Color;
using Darkraise.Imaging.Metadata;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Serving;

/// <summary>One output a serve wrote.</summary>
/// <param name="Size">The output's size.</param>
/// <param name="FormatId">The format written.</param>
/// <param name="FrameCount">The frames written.</param>
/// <param name="BytesWritten">The bytes written to the destination.</param>
/// <param name="DroppedFrames">The source frames past the frame limit, or null when the source's frame count is unknown.</param>
/// <param name="ColorOutcome">What the colour step did.</param>
/// <param name="IgnoredProfileReason">Why the source's profile was ignored, or null.</param>
/// <param name="LinearLightApplied">Whether the resize ran in linear light.</param>
/// <param name="MetadataWarnings">The metadata blocks dropped or not rewritten.</param>
public sealed record ServedImage(
    SizeI Size,
    string FormatId,
    int FrameCount,
    long BytesWritten,
    int? DroppedFrames,
    ColorConversionOutcome ColorOutcome,
    string? IgnoredProfileReason,
    bool LinearLightApplied,
    IReadOnlyList<MetadataWarning> MetadataWarnings
);
