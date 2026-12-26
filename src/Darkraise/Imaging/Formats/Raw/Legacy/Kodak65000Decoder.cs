// Origin: https://dechifro.org/dcraw/dcraw.c (kodak_65000_load_raw, kodak_65000_decode)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.Legacy;

/// <summary>
/// Kodak's compression 65000: blocks of up to 256 samples of a row, each with the lengths of its differences first, four bits
/// each. A length over 12 says that the block holds plain samples of 12 bits instead.
/// </summary>
/// <remarks>
/// The differences lie in 32 bits made of two big-endian words, the first one lowest, and are taken from the low end.
/// </remarks>
internal static class Kodak65000Decoder
{
    /// <summary>The TIFF compression that names it.</summary>
    public const int Compression = 65000;

    /// <summary>The fewest bits of a sample: its length, of a difference of 0.</summary>
    public const int LeastBits = 4;

    private const int BlockSamples = 256;
    private const int MostBits = 12;

    // The lengths, the word in front of a block of an odd number of fours, then twelve bits a sample in fours of bytes.
    private const int BlockBytes = BlockSamples / 2 + sizeof(ushort) + BlockSamples * MostBits / 8 + sizeof(uint);

    /// <summary>Fills every row of <paramref name="frame"/>.</summary>
    /// <param name="source">The file.</param>
    /// <param name="stream">The samples.</param>
    /// <param name="table">What a decoded sample stands for, 4,096 values; null when it is the sample itself.</param>
    /// <param name="littleEndian">The file's byte order, in which blocks of plain samples are stored.</param>
    /// <param name="frame">A frame of one channel.</param>
    /// <param name="context">The decode.</param>
    /// <exception cref="MalformedFileException">The stream ends early or a sample does not fit 12 bits.</exception>
    public static void Decode(
        IByteSource source,
        RawStream stream,
        ushort[]? table,
        bool littleEndian,
        RawFrame frame,
        RawDecodeContext context
    )
    {
        long length = Math.Min(stream.Length, source.Length - stream.Offset);
        if (length > context.Limits.MaxInputBytes)
        {
            throw new ImageLimitExceededException(
                $"The Kodak samples take {length} bytes; a decode may read {context.Limits.MaxInputBytes}."
            );
        }

        byte[] rented = CodecBuffers.Rent(RawBitReader.WindowBytes);
        try
        {
            var window = new Window(source, stream.Offset, length, rented);
            Span<short> block = stackalloc short[BlockSamples];
            for (int y = 0; y < frame.Height; y++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                Span<ushort> row = frame.Row(y);
                for (int x = 0; x < row.Length; x += BlockSamples)
                {
                    Span<ushort> samples = row.Slice(x, Math.Min(BlockSamples, row.Length - x));
                    ReadOnlySpan<byte> bytes = window.Next();
                    window.Take(ReadBlock(bytes, samples.Length, littleEndian, block, out bool isPlain));
                    if (!isPlain)
                        Predict(block[..samples.Length]);
                    Store(block, table, samples);
                }
            }
        }
        finally
        {
            CodecBuffers.Return(rented);
        }
    }

    // The bytes the block takes.
    private static int ReadBlock(ReadOnlySpan<byte> bytes, int samples, bool littleEndian, Span<short> block, out bool isPlain)
    {
        int count = samples + 3 & ~3;
        ReadOnlySpan<byte> lengths = bytes[..(count / 2)];
        isPlain = false;
        for (int i = 0; i < lengths.Length; i++)
            isPlain |= (lengths[i] & 15) > MostBits || lengths[i] >> 4 > MostBits;
        return isPlain ? ReadPlain(bytes, count, littleEndian, block) : ReadDifferences(bytes, lengths, count, block);
    }

    private static int ReadDifferences(ReadOnlySpan<byte> bytes, ReadOnlySpan<byte> lengths, int count, Span<short> block)
    {
        int at = lengths.Length;
        ulong bits = 0;
        int held = 0;
        if ((count & 7) == 4)
        {
            bits = BinaryPrimitives.ReadUInt16BigEndian(bytes[at..]);
            held = 16;
            at += sizeof(ushort);
        }

        for (int i = 0; i < count; i++)
        {
            int length = lengths[i >> 1] >> ((i & 1) * 4) & 15;
            if (held < length)
            {
                uint low = BinaryPrimitives.ReadUInt16BigEndian(bytes[at..]);
                uint high = BinaryPrimitives.ReadUInt16BigEndian(bytes[(at + sizeof(ushort))..]);
                bits |= (ulong)(high << 16 | low) << held;
                held += 32;
                at += sizeof(uint);
            }

            // A first bit of 0 means a negative number, as in JPEG.
            int range = 1 << length;
            int value = (int)bits & range - 1;
            bits >>= length;
            held -= length;
            block[i] = (short)(value < range >> 1 ? value - range + 1 : value);
        }

        return at;
    }

    // Eight samples in six words: two of them in the words' high four bits.
    private static int ReadPlain(ReadOnlySpan<byte> bytes, int count, bool littleEndian, Span<short> block)
    {
        const int Group = 8;
        const int Words = 6;
        const int Low = 0xFFF;
        Span<int> words = stackalloc int[Words];
        int at = 0;
        for (int i = 0; i < count; i += Group)
        {
            for (int word = 0; word < Words; word++, at += sizeof(ushort))
            {
                ReadOnlySpan<byte> stored = bytes[at..];
                words[word] = littleEndian
                    ? BinaryPrimitives.ReadUInt16LittleEndian(stored)
                    : BinaryPrimitives.ReadUInt16BigEndian(stored);
                block[i + 2 + word] = (short)(words[word] & Low);
            }

            block[i] = (short)(words[0] >> 12 << 8 | words[2] >> 12 << 4 | words[4] >> 12);
            block[i + 1] = (short)(words[1] >> 12 << 8 | words[3] >> 12 << 4 | words[5] >> 12);
        }

        return at;
    }

    // Each difference is to the sample two columns before, and to 0 for the first two of a block. A sum past the type's ends
    // stays at them: Store refuses such a sample.
    private static void Predict(Span<short> block)
    {
        for (int i = 2; i < block.Length; i++)
            block[i] = (short)Math.Clamp(block[i] + block[i - 2], short.MinValue, short.MaxValue);
    }

    private static void Store(ReadOnlySpan<short> block, ushort[]? table, Span<ushort> samples)
    {
        for (int i = 0; i < samples.Length; i++)
        {
            int value = block[i];
            if ((uint)value >> MostBits != 0)
                throw new MalformedFileException($"A Kodak sample of {value} does not fit {MostBits} bits.");
            samples[i] = table is null ? (ushort)value : table[value];
        }
    }

    // The bytes of the stream, at least a block's behind the next one.
    private struct Window(IByteSource source, long offset, long length, byte[] buffer)
    {
        private long _next = offset;
        private long _left = length;
        private int _at;
        private int _filled;

        // Past the end of the stream they are zeros, up to a block of them.
        public ReadOnlySpan<byte> Next()
        {
            if (_filled - _at < BlockBytes)
            {
                buffer.AsSpan(_at, _filled - _at).CopyTo(buffer);
                _filled -= _at;
                _at = 0;
                int read = (int)Math.Min(RawBitReader.WindowBytes - _filled, _left);
                if (source.ReadAt(_next, buffer.AsSpan(_filled, read)) != read)
                    throw new MalformedFileException($"The file ends inside the {read} bytes at {_next}.");
                _next += read;
                _left -= read;
                _filled += read;
                if (_filled < BlockBytes)
                    buffer.AsSpan(_filled, BlockBytes - _filled).Clear();
            }

            return buffer.AsSpan(_at, BlockBytes);
        }

        public void Take(int bytes)
        {
            _at += bytes;
            if (_at > _filled)
                throw new MalformedFileException("The Kodak samples end before their picture does.");
        }
    }
}
