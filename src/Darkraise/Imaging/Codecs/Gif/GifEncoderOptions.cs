namespace Darkraise.Imaging.Codecs.Gif;

/// <summary>Options for <see cref="GifCodec"/> encoding.</summary>
public sealed record GifEncoderOptions : EncoderOptions
{
    /// <summary>Creates options that loop forever without dithering.</summary>
    public GifEncoderOptions() { }

    /// <summary>Whether the animation loops forever (a NETSCAPE2.0 block) rather than playing once.</summary>
    public bool LoopForever { get; init; } = true;

    /// <summary>Whether quantising dithers.</summary>
    public bool Dither { get; init; }
}
