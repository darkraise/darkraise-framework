namespace Darkraise.Pdf;

/// <summary>What reading a PDF file may cost. Past one, it fails with <see cref="Darkraise.IO.LimitExceededException"/>.</summary>
public sealed record PdfLimits
{
    /// <summary>The limits used unless others are given.</summary>
    public static PdfLimits Default { get; } = new();

    /// <summary>
    /// The most bytes a document's structure may take, counted for as long as the document is open: objects as they are read,
    /// object streams and cross-reference streams once they are unpacked. 256 MiB unless set, and four times the file's
    /// length on top.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is less than 1.</exception>
    public long MaxStructureBytes
    {
        get;
        init => field = Positive(value);
    } = 1L << 28;

    /// <summary>The most bytes the data of one stream may have at any step of its unpacking: 512 MiB unless set.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not from 1 to <see cref="Array.MaxLength"/>.</exception>
    public long MaxStreamBytes
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, Array.MaxLength);
            field = Positive(value);
        }
    } = 1L << 29;

    /// <summary>
    /// The most bytes that following the content of one page may take: its streams and those of its forms as often as they are
    /// shown, what is kept of its texts, about 200 bytes a character, and what its curved patches are cut into. 512 MiB
    /// unless set.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is less than 1.</exception>
    public long MaxContentBytes
    {
        get;
        init => field = Positive(value);
    } = 1L << 29;

    /// <summary>
    /// The most steps that drawing one page may take, where a step is about one pixel painted once or one value of a picture
    /// read, and each point of the outline of a line or its dashes is 16: 8,000,000,000 unless set.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is less than 1.</exception>
    public long MaxDrawingWork
    {
        get;
        init => field = Positive(value);
    } = 8_000_000_000;

    /// <summary>The most pages a document may have: 1,000,000 unless set.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is less than 1.</exception>
    public int MaxPages
    {
        get;
        init => field = (int)Positive(value);
    } = 1_000_000;

    private static long Positive(long value)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
        return value;
    }
}
