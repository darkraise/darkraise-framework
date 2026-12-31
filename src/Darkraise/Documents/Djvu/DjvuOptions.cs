using Darkraise.IO;

namespace Darkraise.Documents.Djvu;

/// <summary>What a DjVu file may take, and where the other files of a document are.</summary>
public sealed record DjvuOptions
{
    /// <summary>The defaults.</summary>
    public static DjvuOptions Default { get; } = new();

    /// <summary>The most pixels a page may have, as it is stored and as it is drawn: 2^28 unless set.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is less than 1 or more than an array holds.</exception>
    public long MaxPixels
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, Array.MaxLength);
            field = value;
        }
    } = 1L << 28;

    /// <summary>
    /// The most bytes a part of a page may have, packed or not, and each file of a document that is spread over several: 2^28
    /// unless set.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is less than 1 or more than an array holds.</exception>
    public long MaxPartBytes
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, Array.MaxLength);
            field = value;
        }
    } = 1L << 28;

    /// <summary>
    /// Opens a file of a document that is spread over several, by its name; null where there is none. A document that is
    /// opened by its path finds them beside it unless this is set. The names are always plain ones, without a folder.
    /// </summary>
    public Func<string, IByteSource?>? OpenFile { get; init; }
}
