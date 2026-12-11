namespace Darkraise.Imaging.Codecs.Avif.Av1;

internal enum Av1ChromaLayout
{
    Mono,
    Y420,
    Y422,
    Y444,
}

// One AV1 stream's coding choices; the colour fields are the CICP code points the sequence header carries.
internal sealed record Av1EncodeSettings
{
    public int BaseQIndex { get; init; }

    public int Speed { get; init; } = 6;

    public int BitDepth { get; init; } = 8;

    public Av1ChromaLayout Layout { get; init; } = Av1ChromaLayout.Y420;

    public bool Lossless { get; init; }

    public bool StillPicture { get; init; } = true;

    public int MatrixCoefficients { get; init; } = 6;

    public int ColourPrimaries { get; init; } = 1;

    public int TransferCharacteristics { get; init; } = 13;

    public bool FullRange { get; init; } = true;
}
