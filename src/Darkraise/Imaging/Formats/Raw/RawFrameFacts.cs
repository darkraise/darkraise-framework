using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Formats.Raw;

/// <summary>What a format reader knows of a frame beside its samples.</summary>
internal sealed record RawFrameFacts
{
    /// <summary>The colour filter pattern, or null when every sample is its own channel.</summary>
    public RawMosaic? Mosaic { get; init; }

    /// <summary>The lit part of the frame, in frame coordinates, inside the frame and not empty.</summary>
    public required RectI ActiveArea { get; init; }

    /// <summary>
    /// The part a viewer shows, counted from the active area's top-left and inside the active area. After a correction trims
    /// the picture it counts from the trimmed picture's top-left and is cut to it. A correction may also make the picture larger
    /// than the active area, as one that turns a sensor by 45 degrees does: the part then counts from that picture's top-left
    /// and lies inside it.
    /// </summary>
    public required RectI Crop { get; init; }

    /// <summary>How the samples map to linear light.</summary>
    public required RawLevels Levels { get; init; }

    /// <summary>The camera's colour facts.</summary>
    public required RawCameraColor Color { get; init; }

    /// <summary>The EXIF orientation, 1-8. The rows are never turned.</summary>
    public int Orientation { get; init; } = 1;

    /// <summary>
    /// Corrections of the stored samples, in frame coordinates (a DNG's OpcodeList1); only for integer samples of at most 16
    /// bits. After one trims the frame, everything counts from the trimmed frame's top-left: <see cref="ActiveArea"/> is cut
    /// to that frame, never filled up, and the mosaic, the black pattern and the deltas still start at its corner.
    /// </summary>
    public IReadOnlyList<RawCorrection> StoredCorrections { get; init; } = [];

    /// <summary>Corrections of the linear samples, in active-area coordinates (a DNG's OpcodeList2, a maker's flat field).</summary>
    public IReadOnlyList<RawCorrection> LinearCorrections { get; init; } = [];

    /// <summary>Corrections of the demosaiced picture, in active-area coordinates (a DNG's OpcodeList3).</summary>
    public IReadOnlyList<RawCorrection> PictureCorrections { get; init; } = [];
}
