namespace Darkraise.Imaging.Tests.Codecs.WebP;

// Writes a VP8L bitstream by hand, least significant bit first, as the format packs it.
internal sealed class Vp8LTestStream
{
    private readonly List<byte> _bytes = [];
    private int _bitCount;

    public Vp8LTestStream Bits(uint value, int count)
    {
        for (int i = 0; i < count; i++)
        {
            if (_bitCount % 8 == 0)
                _bytes.Add(0);
            if (((value >> i) & 1) != 0)
                _bytes[^1] |= (byte)(1 << (_bitCount % 8));
            _bitCount++;
        }
        return this;
    }

    public Vp8LTestStream Bit(bool value) => Bits(value ? 1u : 0u, 1);

    public int BitCount => _bitCount;

    // The 5-byte image header: signature, the 14-bit sides less one, the alpha hint and version 0.
    public Vp8LTestStream Header(int width, int height, bool alpha = false) =>
        Bits(0x2f, 8).Bits((uint)(width - 1), 14).Bits((uint)(height - 1), 14).Bit(alpha).Bits(0, 3);

    // A simple code of one or two symbols, each 1 bit long when there are two; a lone symbol consumes no bits.
    public Vp8LTestStream SimpleCode(params int[] symbols)
    {
        Bit(true).Bits((uint)(symbols.Length - 1), 1);
        if (symbols[0] < 2)
            Bit(false).Bits((uint)symbols[0], 1);
        else
            Bit(true).Bits((uint)symbols[0], 8);
        if (symbols.Length == 2)
            Bits((uint)symbols[1], 8);
        return this;
    }

    private static readonly int[] CodeLengthOrder = [17, 18, 0, 1, 2, 3, 4, 5, 16, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15];

    // A normal code: its code-length code gives each literal length 0-15 a 4-bit code (the length's own value, sent
    // most significant bit first), and every symbol of the alphabet then has its length written that way.
    public Vp8LTestStream NormalCode(int alphabetSize, params (int Symbol, int Length)[] lengths)
    {
        Bit(false).Bits(15, 4);
        foreach (int symbol in CodeLengthOrder)
            Bits(symbol < 16 ? 4u : 0u, 3);
        Bit(false);
        var table = new int[alphabetSize];
        foreach ((int symbol, int length) in lengths)
            table[symbol] = length;
        foreach (int length in table)
            for (int bit = 3; bit >= 0; bit--)
                Bits((uint)(length >> bit) & 1, 1);
        return this;
    }

    // Five lone-symbol codes: every pixel is the literal (alpha, red, green, blue) and reads no bits.
    public Vp8LTestStream TrivialGroup(int green = 0, int red = 0, int blue = 0, int alpha = 0) =>
        SimpleCode(green).SimpleCode(red).SimpleCode(blue).SimpleCode(alpha).SimpleCode(0);

    public byte[] ToArray() => [.. _bytes];
}
