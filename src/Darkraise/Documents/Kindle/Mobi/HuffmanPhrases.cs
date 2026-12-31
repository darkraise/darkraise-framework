using System.Buffers.Binary;
using Darkraise.Imaging;

namespace Darkraise.Documents.Kindle.Mobi;

/// <summary>
/// Text as numbers of phrases, which may be such numbers themselves (HUFF and CDIC records), after foliate-js (MIT; John
/// Factotum).
/// </summary>
internal sealed class HuffmanPhrases
{
    private const int MaxDepth = 32;
    private const int MaxPhrases = 1 << 22;

    // The length of a code by its first eight bits, whether it is all of it, and the phrase of the last code as long.
    private readonly (int Length, bool IsWhole, uint Last)[] _starts = new (int, bool, uint)[256];

    // The first code of each length, and the phrase of the last one.
    private readonly (uint First, uint Last)[] _lengths = new (uint, uint)[33];
    private readonly List<(byte[] Record, int Start, int Length, bool IsPlain)> _phrases = [];

    internal HuffmanPhrases(PalmDatabase database, int start, MobiHeader header)
    {
        if (header.Phrases >= database.Count || header.PhraseRecords == 0 || header.PhraseRecords > database.Count)
            throw Damaged();
        int first = start + (int)header.Phrases;
        byte[] record = database.Record(first);
        if (record.Length < 16 || !record.AsSpan().StartsWith("HUFF"u8))
            throw Damaged();
        ReadOnlySpan<byte> starts = Part(record, Number(record, 8), 256 * 4),
            lengths = Part(record, Number(record, 12), 32 * 8);
        for (int i = 0; i < 256; i++)
        {
            uint value = BinaryPrimitives.ReadUInt32BigEndian(starts[(i * 4)..]);
            _starts[i] = ((int)(value & 0x1F), (value & 0x80) != 0, value >> 8);
        }

        for (int i = 0; i < 32; i++)
        {
            _lengths[i + 1] = (
                BinaryPrimitives.ReadUInt32BigEndian(lengths[(i * 8)..]),
                BinaryPrimitives.ReadUInt32BigEndian(lengths[((i * 8) + 4)..])
            );
        }

        for (int i = 1; i < header.PhraseRecords; i++)
            ReadPhrases(database.Record(first + i));
    }

    internal void Unpack(ReadOnlySpan<byte> packed, TextBuffer text) => Unpack(packed, text, 0);

    private static MalformedFileException Damaged() => PalmDatabase.Damaged("the phrases of its text are not valid");

    private static uint Number(byte[] record, int at) => BinaryPrimitives.ReadUInt32BigEndian(record.AsSpan(at));

    private static ReadOnlySpan<byte> Part(byte[] record, uint start, int length) =>
        start <= record.Length - length ? record.AsSpan((int)start, length) : throw Damaged();

    private void ReadPhrases(byte[] record)
    {
        if (record.Length < 16 || !record.AsSpan().StartsWith("CDIC"u8))
            throw Damaged();
        uint start = Number(record, 4),
            total = Number(record, 8),
            bits = Number(record, 12);
        if (total > MaxPhrases || bits > 22 || start > record.Length)
            throw Damaged();
        long count = Math.Min(1 << (int)bits, total - _phrases.Count);
        for (int i = 0; i < count; i++)
        {
            long at = start + BinaryPrimitives.ReadUInt16BigEndian(Part(record, (uint)(start + (i * 2)), 2));
            int length = BinaryPrimitives.ReadUInt16BigEndian(Part(record, (uint)at, 2));
            Part(record, (uint)at + 2, length & 0x7FFF);
            _phrases.Add((record, (int)at + 2, length & 0x7FFF, (length & 0x8000) != 0));
        }
    }

    private void Unpack(ReadOnlySpan<byte> packed, TextBuffer text, int depth)
    {
        if (depth == MaxDepth)
            throw Damaged();
        ulong bits = 0;
        int ready = 0,
            next = 0;
        while (true)
        {
            for (; ready <= 56 && next < packed.Length; ready += 8)
                bits |= (ulong)packed[next++] << (56 - ready);
            if (ready == 0)
                return;
            uint code = (uint)(bits >> 32);
            (int length, bool isWhole, uint last) = _starts[code >> 24];
            if (length == 0)
                throw Damaged();
            if (!isWhole)
            {
                while (length <= 32 && code >> (32 - length) < _lengths[length].First)
                    length++;
                if (length > 32)
                    throw Damaged();
                last = _lengths[length].Last;
            }

            // The bits that are left fill the last byte.
            if (length > ready)
                return;
            bits <<= length;
            ready -= length;
            uint phrase = last - (code >> (32 - length));
            if (phrase >= _phrases.Count)
                throw Damaged();
            text.CountStep();
            (byte[] record, int start, int count, bool isPlain) = _phrases[(int)phrase];
            if (isPlain)
                text.Add(record.AsSpan(start, count));
            else
                Unpack(record.AsSpan(start, count), text, depth + 1);
        }
    }
}
