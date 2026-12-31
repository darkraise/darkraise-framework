namespace Darkraise.Documents.Djvu;

/// <summary>How the pages of a document become pictures of a book.</summary>
public sealed record DjvuBookOptions
{
    /// <summary>The defaults.</summary>
    public static DjvuBookOptions Default { get; } = new();

    /// <summary>
    /// The most pixels that an inch of a page gets; pages that were scanned finer are made smaller. 300 unless set.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is less than 1.</exception>
    public int MaxDpi
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            field = value;
        }
    } = 300;

    /// <summary>The quality of the pages with colours, which become JPEG pictures: 1 to 100, and 80 unless set.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not from 1 to 100.</exception>
    public int JpegQuality
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, 100);
            field = value;
        }
    } = 80;
}
