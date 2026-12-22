namespace Darkraise.Imaging.Codecs.JpegXl;

/// <summary>What a JPEG XL extra channel holds.</summary>
public enum JpegXlExtraChannelType
{
    /// <summary>Alpha, straight or premultiplied.</summary>
    Alpha = 0,

    /// <summary>Depth.</summary>
    Depth = 1,

    /// <summary>A spot colour, drawn over the image in <see cref="JpegXlExtraChannelInfo.SpotColor"/>.</summary>
    SpotColor = 2,

    /// <summary>A selection mask.</summary>
    SelectionMask = 3,

    /// <summary>The K channel of a CMYK image.</summary>
    Black = 4,

    /// <summary>A colour filter array channel.</summary>
    Cfa = 5,

    /// <summary>Thermal data.</summary>
    Thermal = 6,

    /// <summary>Data a decoder may ignore.</summary>
    Optional = 16,
}

/// <summary>One extra channel of a JPEG XL image.</summary>
public sealed record JpegXlExtraChannelInfo
{
    /// <summary>Creates an empty description, filled in with an object initializer.</summary>
    public JpegXlExtraChannelInfo() { }

    /// <summary>What the channel holds.</summary>
    public required JpegXlExtraChannelType Type { get; init; }

    /// <summary>The channel's name, possibly empty.</summary>
    public required string Name { get; init; }

    /// <summary>The bits of one stored sample.</summary>
    public required int BitsPerSample { get; init; }

    /// <summary>The exponent bits of a floating-point sample, 0 for an integer one.</summary>
    public required int ExponentBitsPerSample { get; init; }

    /// <summary>Whether samples are floating point.</summary>
    public bool IsFloat => ExponentBitsPerSample > 0;

    /// <summary>The channel is stored at the image size divided by 2 to this power, 0 to 3.</summary>
    public required int DimensionShift { get; init; }

    /// <summary>For alpha, whether the colour channels are premultiplied by it.</summary>
    public required bool AlphaPremultiplied { get; init; }

    /// <summary>For a spot colour, its linear red, green and blue and its solidity; otherwise empty.</summary>
    public required IReadOnlyList<float> SpotColor { get; init; }

    /// <summary>For a colour filter array channel, its index; otherwise 0.</summary>
    public required int CfaChannel { get; init; }
}
