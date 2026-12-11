namespace Darkraise.Imaging.Codecs.Jpeg;

/// <summary>
/// Where a scan decoder writes coefficients: one block's 64 values in natural order, the block row counted
/// from the top of the image. Blocks past a component's edge that an interleaved MCU covers are addressed too.
/// </summary>
internal interface IJpegCoefficientSink
{
    /// <summary>The 64 coefficients of one block of one component.</summary>
    /// <param name="component">The component's index in the frame.</param>
    /// <param name="blockRow">The block row, from the top of the image.</param>
    /// <param name="blockColumn">The block column.</param>
    Span<short> Block(int component, int blockRow, int blockColumn);
}

/// <summary>
/// The state the scan decoders share across one decode: the input, the read position and the sink, coefficients for a
/// DCT frame or samples for a lossless one.
/// </summary>
internal sealed class JpegDecodeState
{
    private readonly IJpegCoefficientSink? _coefficients;
    private readonly JpegSampleStore? _samples;

    /// <summary>The state of a DCT decode.</summary>
    public JpegDecodeState(byte[] input, JpegHeaders headers, IJpegCoefficientSink coefficients)
        : this(input, headers) => _coefficients = coefficients ?? throw new ArgumentNullException(nameof(coefficients));

    /// <summary>The state of a lossless decode.</summary>
    public JpegDecodeState(byte[] input, JpegHeaders headers, JpegSampleStore samples)
        : this(input, headers) => _samples = samples ?? throw new ArgumentNullException(nameof(samples));

    private JpegDecodeState(byte[] input, JpegHeaders headers)
    {
        Input = input ?? throw new ArgumentNullException(nameof(input));
        Headers = headers ?? throw new ArgumentNullException(nameof(headers));
    }

    /// <summary>The whole file.</summary>
    public byte[] Input { get; }

    /// <summary>The headers read so far; a scan decoder reads its tables and restart interval from them.</summary>
    public JpegHeaders Headers { get; }

    /// <summary>Receives the coefficients of DCT scans.</summary>
    /// <exception cref="InvalidOperationException">The state is a lossless decode's.</exception>
    public IJpegCoefficientSink Coefficients =>
        _coefficients ?? throw new InvalidOperationException("A lossless decode has no coefficient sink.");

    /// <summary>Receives the samples of lossless scans.</summary>
    /// <exception cref="InvalidOperationException">The state is a DCT decode's.</exception>
    public JpegSampleStore Samples => _samples ?? throw new InvalidOperationException("A DCT decode has no sample store.");

    /// <summary>The offset of the next unread byte; a scan decoder leaves it just past the entropy data it used.</summary>
    public int Position { get; set; }

    /// <summary>The number n of the RSTn marker the next restart expects (libjpeg's <c>next_restart_num</c>).</summary>
    public int NextRestart { get; set; }

    /// <summary>
    /// The MCU row (in a non-interleaved scan, the row of MCU rows its component's blocks form) of the last MCU a scan
    /// started with data left (libjpeg's <c>last_good_iMCU_row</c>).
    /// </summary>
    public int LastGoodMcuRow { get; set; }

    /// <summary>The warnings of this decode.</summary>
    public JpegWarnings Warnings { get; } = new();
}

/// <summary>
/// The warnings of one decode, each code kept once with its first message. The end of the input is libjpeg's virtual EOI:
/// once it is reached, no recovery that follows adds a warning.
/// </summary>
internal sealed class JpegWarnings
{
    /// <summary>The entropy data ended before the image did.</summary>
    public const string Truncated = "jpeg.truncated";

    /// <summary>The entropy data held something that is not data, and the decoder recovered.</summary>
    public const string CorruptData = "jpeg.corrupt-data";

    private readonly List<DecodeWarning> _warnings = [];

    /// <summary>The warnings recorded, in the order of their first occurrence.</summary>
    public IReadOnlyList<DecodeWarning> All => _warnings;

    /// <summary>Whether a read went past the end of the input (libjpeg's <c>JWRN_JPEG_EOF</c>).</summary>
    public bool EndReached { get; private set; }

    /// <summary>Records that the input ended before its EOI marker.</summary>
    public void InputEnded()
    {
        if (EndReached)
            return;
        EndReached = true;
        Add(Truncated, "Premature end of JPEG file.");
    }

    /// <summary>Records a recovery from corrupt data, unless the input has already ended.</summary>
    public void Corrupt(string message)
    {
        if (!EndReached)
            Add(CorruptData, message);
    }

    private void Add(string code, string message)
    {
        foreach (DecodeWarning warning in _warnings)
            if (warning.Code == code)
                return;
        _warnings.Add(new DecodeWarning(code, message));
    }
}

/// <summary>Seams the decoder's tests observe.</summary>
internal static class JpegTestHooks
{
    /// <summary>
    /// Called once per MCU row with the stage: <c>"sequential"</c>, <c>"progressive"</c>, <c>"output"</c>,
    /// <c>"lossless"</c> or <c>"arithmetic"</c>.
    /// </summary>
    [ThreadStatic]
    internal static Action<string>? OnMcuRow;
}
