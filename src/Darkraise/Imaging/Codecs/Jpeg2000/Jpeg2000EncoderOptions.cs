namespace Darkraise.Imaging.Codecs.Jpeg2000;

/// <summary>What a JPEG 2000 encode writes around the coded picture.</summary>
public enum Jpeg2000Container
{
    /// <summary>
    /// A JP2 file: the codestream with its colour space or ICC profile, its alpha channel and its metadata.
    /// </summary>
    Jp2,

    /// <summary>
    /// The bare codestream (<c>.j2k</c>), which states no colour space and carries neither profile nor metadata.
    /// </summary>
    Codestream,
}

/// <summary>The order in which a JPEG 2000 codestream stores its packets.</summary>
public enum Jpeg2000Progression
{
    /// <summary>By quality layer, then resolution, component and position: a prefix is the whole picture, coarser.</summary>
    LayerResolution,

    /// <summary>By resolution, then quality layer, component and position: a prefix is a smaller picture.</summary>
    ResolutionLayer,

    /// <summary>By resolution, then position, component and quality layer.</summary>
    ResolutionPosition,

    /// <summary>By position, then component, resolution and quality layer.</summary>
    PositionComponent,

    /// <summary>By component, then position, resolution and quality layer.</summary>
    ComponentPosition,
}

/// <summary>Options for a JPEG 2000 encode.</summary>
public sealed record Jpeg2000EncoderOptions : EncoderOptions
{
    /// <summary>Creates options for a lossless JP2 file of one tile and no metadata.</summary>
    public Jpeg2000EncoderOptions() { }

    /// <summary>The container; <see cref="Jpeg2000Container.Jp2"/> by default.</summary>
    public Jpeg2000Container Container { get; init; } = Jpeg2000Container.Jp2;

    /// <summary>
    /// The compression ratio each quality layer reaches, from the coarsest layer to the finest: strictly decreasing
    /// values of at least 1, at most 100 of them. 1, in the last place only, stores the picture exactly. Empty, with
    /// <see cref="PeakSignalToNoise"/> empty too, writes one lossless layer.
    /// </summary>
    /// <remarks>
    /// A ratio is the picture's: the ICC profile, EXIF and XMP of a JP2 file come on top of it. As in OpenJPEG, its bytes
    /// count the file's other headers but not the 14 bytes that begin each tile nor the 2 that end the file, and the
    /// coarsest layer of a tile gets at least 30 bytes, whatever the headers took. So a file can be larger by the 14 and the
    /// 2, and a small picture, or one of many small tiles, can pass its ratio by far more.
    /// </remarks>
    public IReadOnlyList<double> CompressionRatios { get; init; } = [];

    /// <summary>
    /// The peak signal-to-noise ratio in decibels each quality layer aims at, from the coarsest layer to the finest:
    /// strictly increasing values over 0, at most 100 of them. Used instead of <see cref="CompressionRatios"/>, never
    /// with them.
    /// </summary>
    /// <remarks>
    /// The encoder estimates the error of what it leaves out, and not that of rounding the decoded samples: an 8-bit
    /// picture comes back at some 50 to 55 decibels at most, however many are asked. Set <see cref="Reversible"/> to come
    /// closer, or leave both lists empty for an exact picture.
    /// </remarks>
    public IReadOnlyList<double> PeakSignalToNoise { get; init; } = [];

    /// <summary>
    /// Whether a lossy encode uses the reversible 5/3 wavelet, which a last ratio of 1 needs. False uses the 9/7
    /// wavelet, which looks better at the same size. A lossless encode is always reversible.
    /// </summary>
    public bool Reversible { get; init; }

    /// <summary>
    /// The tile side in pixels, at least 64, or 0 for one tile; 0 by default. A picture of more than 536,870,897 pixels,
    /// which does not fit one tile, is then stored in tiles of 4,096. A side that cuts the picture into more than 65,535
    /// tiles is refused.
    /// </summary>
    public int TileSize { get; init; }

    /// <summary>
    /// How many times the picture is halved, 0 to 32; 5 by default. A tile too small for that many is halved as often as
    /// its shorter side allows.
    /// </summary>
    public int Levels { get; init; } = 5;

    /// <summary>The packet order; <see cref="Jpeg2000Progression.LayerResolution"/> by default.</summary>
    public Jpeg2000Progression Progression { get; init; } = Jpeg2000Progression.LayerResolution;
}
