using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Codecs.JpegXl;

/// <summary>What <see cref="JpegXlCodec.ReadInfo"/> reports about a JPEG XL image beyond <see cref="ImageInfo"/>.</summary>
public sealed record JpegXlInfo
{
    /// <summary>Creates an empty description, filled in with an object initializer.</summary>
    public JpegXlInfo() { }

    /// <summary>The stored width in pixels, before orientation.</summary>
    public required int Width { get; init; }

    /// <summary>The stored height in pixels, before orientation.</summary>
    public required int Height { get; init; }

    /// <summary>The EXIF orientation, 1-8, stated in the codestream.</summary>
    public required int Orientation { get; init; }

    /// <summary>The colour encoding of the image as the file describes it.</summary>
    public required JpegXlColorEncoding ColorEncoding { get; init; }

    /// <summary>Whether the colour channels are stored in the XYB space (lossy), not in the original's.</summary>
    public required bool XybEncoded { get; init; }

    /// <summary>The bits of one stored colour sample.</summary>
    public required int BitsPerSample { get; init; }

    /// <summary>The exponent bits of a floating-point colour sample, 0 for an integer one.</summary>
    public required int ExponentBitsPerSample { get; init; }

    /// <summary>Whether colour samples are floating point.</summary>
    public bool IsFloat => ExponentBitsPerSample > 0;

    /// <summary>The nits that a sample value of 1 stands for.</summary>
    public required float IntensityTarget { get; init; }

    /// <summary>The lowest luminance in the image, in nits.</summary>
    public required float MinNits { get; init; }

    /// <summary>Whether <see cref="LinearBelow"/> is a fraction of the display's maximum rather than nits.</summary>
    public required bool RelativeToMaxDisplay { get; init; }

    /// <summary>The luminance below which tone mapping keeps values linear.</summary>
    public required float LinearBelow { get; init; }

    /// <summary>The extra channels, in the order the file stores them.</summary>
    public required IReadOnlyList<JpegXlExtraChannelInfo> ExtraChannels { get; init; }

    /// <summary>The size of the preview frame, or null when the file has none.</summary>
    public required SizeI? PreviewSize { get; init; }

    /// <summary>Whether a <c>jbrd</c> box lets the original JPEG file be rebuilt.</summary>
    public required bool HasJpegReconstruction { get; init; }

    /// <summary>The names of the displayed frames, in order; empty names included.</summary>
    public required IReadOnlyList<string> FrameNames { get; init; }
}
