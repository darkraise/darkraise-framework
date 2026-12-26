// Origin: https://dechifro.org/dcraw/dcraw.c (parse_fuji)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.Fujifilm;

/// <summary>Fujifilm's own directory of a RAF: big-endian entries of a tag, a length and that many bytes.</summary>
internal sealed class RafDirectory
{
    private const int MaxEntries = 255;
    private const int LongestValue = 256;
    private const int XTransPlaces = 36;

    private RafDirectory() { }

    /// <summary>The stored size, or 0 x 0 when the directory states none.</summary>
    public SizeI Stored { get; private set; }

    /// <summary>The size of the lit part in the directory's own units, or 0 x 0.</summary>
    public SizeI Lit { get; private set; }

    /// <summary>The camera's default crop from the frame's corner, in the directory's own units; empty when it states none.</summary>
    public RectI Crop { get; private set; }

    /// <summary>Whether the sensor's samples stand on lines turned by 45 degrees.</summary>
    public bool IsSuperCcd { get; private set; }

    /// <summary>
    /// Whether a stored row of a SuperCCD holds one line of the sensor, every second one shifted by half a place; the
    /// directory then states half its rows and twice its columns. Otherwise two neighbouring columns hold one line.
    /// </summary>
    public bool HasShiftedRows { get; private set; }

    /// <summary>The colours of an X-Trans sensor from the frame's corner, 6 rows of 6; null for another sensor.</summary>
    public byte[]? XTrans { get; private set; }

    /// <summary>The as-shot gains of green, red, green and blue, or empty.</summary>
    public ushort[] Gains { get; private set; } = [];

    /// <summary>The black levels of the green in the red rows, red, the other green and blue, or empty.</summary>
    public ushort[] Black { get; private set; } = [];

    /// <exception cref="MalformedFileException">The directory is not in the file or not Fujifilm's.</exception>
    public static RafDirectory Read(IByteSource source, long offset, CancellationToken cancellationToken)
    {
        var directory = new RafDirectory();
        Span<byte> header = stackalloc byte[4];
        Span<byte> value = stackalloc byte[LongestValue];
        ReadExactly(source, offset, header);
        uint entries = BinaryPrimitives.ReadUInt32BigEndian(header);
        if (entries > MaxEntries)
            throw new MalformedFileException($"The RAF directory at {offset} states {entries} entries.");

        long at = offset + header.Length;
        for (uint i = 0; i < entries; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ReadExactly(source, at, header);
            int tag = BinaryPrimitives.ReadUInt16BigEndian(header);
            int length = BinaryPrimitives.ReadUInt16BigEndian(header[2..]);
            if (IsKnown(tag))
            {
                Span<byte> bytes = value[..Math.Min(length, LongestValue)];
                ReadExactly(source, at + header.Length, bytes);
                directory.Take(tag, length, bytes);
            }

            at += header.Length + length;
        }

        return directory;
    }

    private static bool IsKnown(int tag) =>
        tag is 0x100 or 0x110 or 0x111 or 0x121 or 0x130 or 0x131 or 0x2FF0 or 0x4000 or 0xC000;

    private void Take(int tag, int length, ReadOnlySpan<byte> value)
    {
        const int Pair = 4;
        const int FourWords = 8;
        switch (tag)
        {
            case 0x100 when value.Length >= Pair:
                Stored = Size(value);
                break;
            case 0x110 when value.Length >= Pair:
                SizeI corner = Size(value);
                Crop = Crop with { X = corner.Width, Y = corner.Height };
                break;
            case 0x111 when value.Length >= Pair:
                SizeI size = Size(value);
                Crop = Crop with { Width = size.Width, Height = size.Height };
                break;
            case 0x121 when value.Length >= Pair:
                Lit = Size(value);
                if (Lit.Width == 4284)
                    Lit = Lit with { Width = 4287 };
                break;
            case 0x130 when value.Length >= 2:
                IsSuperCcd = (value[1] & 8) == 0;
                HasShiftedRows = IsSuperCcd && (value[0] & 0x80) != 0;
                break;
            case 0x131 when value.Length >= XTransPlaces:
                XTrans = Backwards(value[..XTransPlaces]);
                break;
            case 0x2FF0 when value.Length >= FourWords:
                Gains = Words(value);
                break;
            case 0x4000 when value.Length >= FourWords:
                Black = Words(value);
                break;
            case 0xC000 when length > 20_000:
                TakeLit(value);
                break;
        }
    }

    // The first number that can be a width is one, and the height follows it.
    private void TakeLit(ReadOnlySpan<byte> table)
    {
        for (int i = 0; i + 8 <= table.Length; i += 4)
        {
            uint width = BinaryPrimitives.ReadUInt32LittleEndian(table[i..]);
            if (width > Stored.Width)
                continue;

            uint height = BinaryPrimitives.ReadUInt32LittleEndian(table[(i + 4)..]);
            if (width != 0 && height is not 0 && height <= Stored.Height)
                Lit = new SizeI((int)width, (int)height);
            return;
        }
    }

    private static SizeI Size(ReadOnlySpan<byte> value) =>
        new(BinaryPrimitives.ReadUInt16BigEndian(value[2..]), BinaryPrimitives.ReadUInt16BigEndian(value));

    private static ushort[] Words(ReadOnlySpan<byte> value)
    {
        ushort[] words = new ushort[4];
        for (int i = 0; i < words.Length; i++)
            words[i] = BinaryPrimitives.ReadUInt16BigEndian(value[(i * sizeof(ushort))..]);
        return words;
    }

    private static byte[] Backwards(ReadOnlySpan<byte> pattern)
    {
        byte[] colors = new byte[pattern.Length];
        for (int i = 0; i < colors.Length; i++)
        {
            int color = pattern[^(i + 1)] & 3;
            if (color == 3)
                throw new MalformedFileException("The RAF's X-Trans pattern names a colour other than red, green and blue.");
            colors[i] = (byte)color;
        }

        return colors;
    }

    private static void ReadExactly(IByteSource source, long offset, Span<byte> bytes)
    {
        if (offset > source.Length - bytes.Length || source.ReadAt(offset, bytes) < bytes.Length)
            throw new MalformedFileException($"The RAF directory runs past the end of the {source.Length}-byte file.");
    }
}
