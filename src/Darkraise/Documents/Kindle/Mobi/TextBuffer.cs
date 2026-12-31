using Darkraise.Imaging;

namespace Darkraise.Documents.Kindle.Mobi;

/// <summary>The unpacked text of a book, which grows up to a limit.</summary>
/// <param name="max">The limit.</param>
/// <param name="cancellationToken">Ends the unpacking.</param>
internal sealed class TextBuffer(long max, CancellationToken cancellationToken)
{
    private byte[] _bytes = new byte[1 << 16];

    internal int Length { get; private set; }

    /// <summary>How many steps were made that gave nothing; they count against the limit too.</summary>
    internal long Steps { get; set; }

    internal ReadOnlySpan<byte> Written => _bytes.AsSpan(0, Length);

    internal void Add(byte value)
    {
        Ensure(1);
        _bytes[Length++] = value;
    }

    internal void Add(ReadOnlySpan<byte> values)
    {
        Ensure(values.Length);
        values.CopyTo(_bytes.AsSpan(Length));
        Length += values.Length;
    }

    internal void Repeat(int distance, int length)
    {
        Ensure(length);
        for (; length > 0; length--, Length++)
            _bytes[Length] = _bytes[Length - distance];
    }

    internal void CountStep()
    {
        if (++Steps > max)
            throw TooLong();
        if (Steps % 4096 == 0)
            cancellationToken.ThrowIfCancellationRequested();
    }

    private void Ensure(int count)
    {
        if (count > max - Length)
            throw TooLong();
        if (count > _bytes.Length - Length)
            Array.Resize(ref _bytes, (int)Math.Min(Array.MaxLength, Math.Max(_bytes.Length * 2L, (long)Length + count)));
    }

    private ImageLimitExceededException TooLong() => new($"The text of the book has more than {max} bytes.");
}
