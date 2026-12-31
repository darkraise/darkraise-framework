namespace Darkraise.Imaging.Codecs.JpegXl.Encoding.Bitstream;

// One symbol for the entropy coder: a value in a context, or, after LZ77 has run over a stream, a match length.
internal readonly struct JxlToken(uint context, uint value, bool isLz77Length = false)
{
    private const uint LengthFlag = 1u << 31;

    private readonly uint _context = context | (isLz77Length ? LengthFlag : 0);

    public uint Context => _context & ~LengthFlag;

    public uint Value { get; } = value;

    public bool IsLz77Length => (_context & LengthFlag) != 0;
}

// The tokens of one section in coding order, eight bytes each: a lossless frame holds one per sample, so sections are
// written and their buffers cleared as early as the shared histograms allow.
internal sealed class JxlTokenBuffer
{
    private JxlToken[] _tokens = [];

    public int Count { get; private set; }

    public Span<JxlToken> Tokens => _tokens.AsSpan(0, Count);

    public void Add(uint context, uint value)
    {
        if (Count == _tokens.Length)
        {
            Reserve(1);
        }

        _tokens[Count++] = new JxlToken(context, value);
    }

    // Makes room for more tokens; exact when the buffer is empty, so a caller that knows the count wastes nothing.
    public void Reserve(int more)
    {
        int needed = checked(Count + more);
        if (needed > _tokens.Length)
        {
            Array.Resize(ref _tokens, Count == 0 ? needed : (int)Math.Max(needed, Math.Min(Array.MaxLength, 2L * Count)));
        }
    }

    // Replaces the tokens, as LZ77 does; the array belongs to the buffer from then on.
    public void Replace(JxlToken[] tokens, int count)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, tokens.Length);
        _tokens = tokens;
        Count = count;
    }

    // Drops the tokens and their memory.
    public void Clear()
    {
        _tokens = [];
        Count = 0;
    }
}
