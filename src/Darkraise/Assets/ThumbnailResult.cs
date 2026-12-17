using System.Diagnostics.CodeAnalysis;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Assets;

/// <summary>The outcome of a thumbnail request: the pixels, or why there are none.</summary>
public sealed record ThumbnailResult
{
    /// <summary>The thumbnail in <see cref="AssetPreview.Format"/>, which the caller owns; null on failure.</summary>
    public PixelBuffer? Pixels { get; init; }

    /// <summary>Why there is no thumbnail; null on success.</summary>
    public string? FailureReason { get; init; }

    /// <summary>Whether <see cref="Pixels"/> holds a thumbnail.</summary>
    [MemberNotNullWhen(true, nameof(Pixels))]
    [MemberNotNullWhen(false, nameof(FailureReason))]
    public bool Success => Pixels is not null;
}
