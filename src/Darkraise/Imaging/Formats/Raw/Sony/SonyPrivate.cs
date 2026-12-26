// Origin: https://dechifro.org/dcraw/dcraw.c (sony_decrypt, parse_tiff_ifd)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.IO;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Formats.Raw.Sony;

/// <summary>
/// Sony's own entries on levels and balance: in the picture's directory in newer files, and in an encrypted directory in the
/// other ones.
/// </summary>
internal static class SonyPrivate
{
    private const int LongestDirectory = 1 << 20;
    private const ushort FirstBlack = 0x7300;
    private const ushort FirstGains = 0x7303;
    private const ushort Black = 0x7310;
    private const ushort Gains = 0x7313;

    /// <summary>What the file states; an array is empty when it does not.</summary>
    /// <param name="Black">The levels of the 2x2 places from the active area's corner, row by row.</param>
    /// <param name="Gains">Red, green and blue in some scale.</param>
    public readonly record struct Facts(int[] Black, double[] Gains);

    /// <param name="source">The file.</param>
    /// <param name="tiff">Its directories.</param>
    /// <param name="picture">The directory of the raw picture.</param>
    /// <param name="mosaic">The sensor's pattern; the first files give their levels by colour.</param>
    /// <param name="context">The decode.</param>
    public static Facts Read(IByteSource source, VendorTiff tiff, TiffIfd picture, RawMosaic mosaic, RawDecodeContext context)
    {
        Facts plain = Read(tag => Array.ConvertAll(tiff.Values(picture, tag), value => (long)value), mosaic);
        if (plain is { Black: not [], Gains: not [] } || OpenEncrypted(source, tiff, context) is not { } directory)
            return plain;

        Facts hidden = Read(tag => directory.Integers(tag), mosaic);
        return new Facts(plain.Black is [] ? hidden.Black : plain.Black, plain.Gains is [] ? hidden.Gains : plain.Gains);
    }

    private static Facts Read(Func<ushort, long[]> read, RawMosaic mosaic)
    {
        int[] black = [];
        double[] gains = [];
        if (Four(read(Black)) is { } levels)
            black = levels;
        else if (Four(read(FirstBlack)) is { } byColor)
            black = ByPlace(byColor, mosaic);

        if (Four(read(Gains)) is { } pattern)
            gains = [pattern[0], pattern[1], pattern[3]];
        else if (Four(read(FirstGains)) is { } early)
            gains = [early[1], early[0], early[2]];
        return new Facts(black, gains);
    }

    private static int[]? Four(long[] values) =>
        values.Length == 4 && !values.AsSpan().ContainsAnyExceptInRange(0, ushort.MaxValue)
            ? Array.ConvertAll(values, value => (int)value)
            : null;

    // Red, the green of the first row, blue, the green of the second.
    private static int[] ByPlace(int[] levels, RawMosaic mosaic)
    {
        const int SecondGreen = 3;
        int[] places = new int[levels.Length];
        for (int place = 0; place < places.Length; place++)
        {
            int color = mosaic.Colors[place];
            places[place] = levels[color == 1 && place > 1 ? SecondGreen : color];
        }

        return places;
    }

    private static MakerNote? OpenEncrypted(IByteSource source, VendorTiff tiff, RawDecodeContext context)
    {
        const ushort Offset = 0x7200;
        const ushort Length = 0x7201;
        const ushort Key = 0x7221;
        const int DirectoryBytes = 4096;
        bool isLittle = tiff.Reader.LittleEndian;
        foreach (TiffIfd directory in tiff.Directories)
        {
            if (OffsetOf(tiff, directory) is not { } start)
                continue;

            MakerNote? plain = MakerNote.Open(source, start, DirectoryBytes, 0, isLittle, tiff.Make, context);
            if (
                plain?.Integers(Offset) is not [> 0 and var offset]
                || plain.Integers(Length) is not [> 0 and <= LongestDirectory and var length]
                || plain.Bytes(Key) is not { Length: sizeof(uint) } key
                || offset > source.Length - length
            )
            {
                return null;
            }

            byte[] bytes = AllocationHook.Allocate<byte>(length);
            if (source.ReadAt(offset, bytes) < bytes.Length)
                return null;

            Decrypt(bytes, ReadWord(key, isLittle));
            return MakerNote.Open(new Decrypted(source, offset, bytes), offset, length, 0, isLittle, tiff.Make, context);
        }

        return null;
    }

    /// <summary>Where the directory's entry for private data points to, or null; it holds the offset as four bytes.</summary>
    internal static uint? OffsetOf(VendorTiff tiff, TiffIfd directory)
    {
        const ushort Private = 50740;
        ulong[] values = tiff.Values(directory, Private);
        if (values.Length != sizeof(uint) || values.AsSpan().ContainsAnyExceptInRange(0UL, byte.MaxValue))
            return null;

        return ReadWord(Array.ConvertAll(values, value => (byte)value), tiff.Reader.LittleEndian);
    }

    private static uint ReadWord(ReadOnlySpan<byte> bytes, bool isLittle) =>
        isLittle ? BinaryPrimitives.ReadUInt32LittleEndian(bytes) : BinaryPrimitives.ReadUInt32BigEndian(bytes);

    /// <summary>Takes the encryption off whole big-endian words; bytes after the last one stay.</summary>
    internal static void Decrypt(Span<byte> bytes, uint key)
    {
        const int Words = 128;
        const int Tap = 64;
        const uint Multiplier = 48_828_125;
        Span<uint> pad = stackalloc uint[Words];
        for (int i = 0; i < 4; i++)
            pad[i] = key = key * Multiplier + 1;
        pad[3] = pad[3] << 1 | (pad[0] ^ pad[2]) >> 31;
        for (int i = 4; i < Words - 1; i++)
            pad[i] = (pad[i - 4] ^ pad[i - 2]) << 1 | (pad[i - 3] ^ pad[i - 1]) >> 31;

        int at = Words;
        for (; bytes.Length >= sizeof(uint); bytes = bytes[sizeof(uint)..], at++)
        {
            uint word = pad[at % Words] ^ pad[(at + Tap) % Words];
            pad[(at - 1) % Words] = word;
            BinaryPrimitives.WriteUInt32BigEndian(bytes, BinaryPrimitives.ReadUInt32BigEndian(bytes) ^ word);
        }
    }

    // The file with one part in the clear, so that the offsets in it stay true.
    private sealed class Decrypted(IByteSource source, long start, byte[] bytes) : IByteSource
    {
        public long Length => source.Length;

        public int ReadAt(long offset, Span<byte> buffer)
        {
            int count = source.ReadAt(offset, buffer);
            long from = Math.Max(start, offset);
            long to = Math.Min(start + bytes.Length, offset + count);
            if (from < to)
                bytes.AsSpan((int)(from - start), (int)(to - from)).CopyTo(buffer[(int)(from - offset)..]);
            return count;
        }

        // The file is its owner's to dispose.
        public void Dispose() { }
    }
}
