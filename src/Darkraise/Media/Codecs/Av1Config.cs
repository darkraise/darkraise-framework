using Darkraise.IO.Bits;

namespace Darkraise.Media.Codecs;

/// <summary>What a decoder of AV1 needs first (AV1 Codec ISO Media File Format Binding, 2.3), and what a packet is made of.</summary>
internal static class Av1Config
{
    private const int SequenceHeader = 1;
    private const int TemporalDelimiter = 2;

    /// <summary>What a stream says about itself.</summary>
    /// <param name="Width">The width of the largest picture.</param>
    /// <param name="Height">The height of the largest picture.</param>
    /// <param name="Data">The <c>AV1CodecConfigurationRecord</c>.</param>
    /// <param name="Color">What its samples mean.</param>
    internal sealed record Description(int Width, int Height, byte[] Data, CodedColor Color);

    /// <summary>What samples mean, in the numbers of ITU-T H.273.</summary>
    internal readonly record struct CodedColor(uint Primaries, uint Transfer, uint Matrix, bool IsFull);

    /// <summary>A part of a packet.</summary>
    private readonly record struct Obu(int Kind, int Start, int ContentStart, int End);

    /// <summary>Takes the mark away that a packet begins with in a stream, and that files leave out.</summary>
    internal static ReadOnlyMemory<byte> WithoutDelimiter(ReadOnlyMemory<byte> packet) =>
        ReadObu(packet.Span, 0) is { Kind: TemporalDelimiter } first ? packet[first.End..] : packet;

    /// <summary>Whether decoding can begin with a packet: files have a header of the sequence before every such picture.</summary>
    internal static bool IsKey(ReadOnlySpan<byte> packet) => FindSequence(packet) is not null;

    /// <summary>Describes the stream that a packet begins; null when it begins none, or is damaged.</summary>
    internal static Description? Describe(ReadOnlySpan<byte> packet) =>
        FindSequence(packet) is { } header
            ? ReadSequence(packet[header.ContentStart..header.End], packet[header.Start..header.End])
            : null;

    private static Obu? FindSequence(ReadOnlySpan<byte> packet)
    {
        for (int at = 0; ReadObu(packet, at) is { } obu; at = obu.End)
        {
            if (obu.Kind == SequenceHeader)
                return obu;
        }

        return null;
    }

    private static Obu? ReadObu(ReadOnlySpan<byte> packet, int start)
    {
        if (start >= packet.Length)
            return null;
        byte head = packet[start];
        int at = start + ((head & 4) != 0 ? 2 : 1),
            kind = head >> 3 & 15;
        if ((head & 2) == 0)
            return at > packet.Length ? null : new Obu(kind, start, at, packet.Length);
        long size = 0;
        for (int i = 0; ; i++)
        {
            if (at >= packet.Length || i == 8)
                return null;
            byte part = packet[at++];
            size |= (long)(part & 0x7F) << 7 * i;
            if (part < 0x80)
                break;
        }

        return size > packet.Length - at ? null : new Obu(kind, start, at, at + (int)size);
    }

    // The sequence header up to the colours (AV1 Bitstream & Decoding Process, 5.5).
    private static Description? ReadSequence(ReadOnlySpan<byte> content, ReadOnlySpan<byte> obu)
    {
        if (content.IsEmpty)
            return null;
        var bits = new MsbBitReader(content);
        uint profile = bits.Read(3),
            level,
            tier = 0;
        bits.Read(1);
        if (bits.Read(1) == 1)
        {
            level = bits.Read(5);
        }
        else
        {
            int delay = 0;
            bool hasModel = false;
            if (bits.Read(1) == 1)
            {
                bits.Read(32);
                bits.Read(32);
                if (bits.Read(1) == 1)
                    SkipLong(ref bits);
                hasModel = bits.Read(1) == 1;
                if (hasModel)
                {
                    delay = (int)bits.Read(5) + 1;
                    bits.Read(32);
                    bits.Read(10);
                }
            }

            bool hasDelays = bits.Read(1) == 1;
            level = 0;
            for (int points = (int)bits.Read(5), i = 0; i <= points; i++)
            {
                bits.Read(12);
                uint own = bits.Read(5),
                    ownTier = own > 7 ? bits.Read(1) : 0;
                if (i == 0)
                    (level, tier) = (own, ownTier);
                if (hasModel && bits.Read(1) == 1)
                {
                    bits.Read(delay);
                    bits.Read(delay);
                    bits.Read(1);
                }

                if (hasDelays && bits.Read(1) == 1)
                    bits.Read(4);
            }
        }

        int widthBits = (int)bits.Read(4) + 1,
            heightBits = (int)bits.Read(4) + 1,
            width = (int)bits.Read(widthBits) + 1,
            height = (int)bits.Read(heightBits) + 1;
        bool isStill = (content[0] & 8) != 0;
        if (!isStill && bits.Read(1) == 1)
            bits.Read(7);
        bits.Read(3);
        if (!isStill)
        {
            bits.Read(4);
            bool hasOrder = bits.Read(1) == 1;
            if (hasOrder)
                bits.Read(2);
            uint tools = bits.Read(1) == 1 ? 2 : bits.Read(1);
            if (tools > 0 && bits.Read(1) == 0)
                bits.Read(1);
            if (hasOrder)
                bits.Read(3);
        }

        bits.Read(3);
        bool isHigh = bits.Read(1) == 1,
            isTwelve = profile == 2 && isHigh && bits.Read(1) == 1,
            isGrey = profile != 1 && bits.Read(1) == 1;
        uint primaries = 2,
            transfer = 2,
            matrix = 2;
        if (bits.Read(1) == 1)
            (primaries, transfer, matrix) = (bits.Read(8), bits.Read(8), bits.Read(8));
        uint across = 1,
            down = 1,
            position = 0;
        bool isFull = true;
        if (isGrey)
        {
            isFull = bits.Read(1) == 1;
        }
        else if ((primaries, transfer, matrix) == (1, 13, 0))
        {
            across = down = 0;
        }
        else
        {
            isFull = bits.Read(1) == 1;
            if (profile == 1)
                across = down = 0;
            else if (profile == 2)
            {
                across = isTwelve ? bits.Read(1) : 1;
                down = isTwelve && across == 1 ? bits.Read(1) : 0;
            }

            if (across == 1 && down == 1)
                position = bits.Read(2);
        }

        if (bits.OverrunBits > 0)
            return null;
        byte[] data =
        [
            0x81,
            (byte)(profile << 5 | level),
            (byte)(
                tier << 7
                | (isHigh ? 0x40u : 0)
                | (isTwelve ? 0x20u : 0)
                | (isGrey ? 0x10u : 0)
                | across << 3
                | down << 2
                | position
            ),
            0,
            .. obu,
        ];
        return new Description(width, height, data, new CodedColor(primaries, transfer, matrix, isFull));
    }

    private static void SkipLong(ref MsbBitReader bits)
    {
        int zeros = 0;
        while (zeros < 32 && bits.Read(1) == 0)
            zeros++;
        bits.Read(Math.Min(zeros, 31));
    }
}
