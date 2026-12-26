// Origin: https://dechifro.org/dcraw/dcraw.c (parse_kodak_ifd, linear_table)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Primitives;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Formats.Raw.Legacy;

/// <summary>Kodak's own directory, which an entry of a TIFF directory names: size, white balance and the table of the samples.</summary>
internal sealed class KodakDirectory
{
    // What dcraw reads; the cameras write fewer than 300.
    private const int MaxEntries = 1024;
    private const ulong MaxReals = 64;

    private readonly VendorTiff _tiff;
    private readonly TiffIfd _entries;

    private KodakDirectory(VendorTiff tiff, TiffIfd entries)
    {
        _tiff = tiff;
        _entries = entries;
    }

    /// <summary>The directory, or null when the file names none or it is damaged.</summary>
    public static KodakDirectory? Find(VendorTiff tiff)
    {
        const ushort DcsPointer = 33424;
        const ushort EasySharePointer = 65024;
        foreach (TiffIfd directory in tiff.Directories)
        {
            long offset = tiff.Value(directory, DcsPointer) is not 0 and var dcs ? dcs : tiff.Value(directory, EasySharePointer);
            if (offset == 0)
                continue;

            try
            {
                if (tiff.Reader.ReadIfd(offset) is { Entries.Count: <= MaxEntries } entries)
                    return new KodakDirectory(tiff, entries);
            }
            catch (MalformedFileException)
            {
                // As good as absent.
            }
        }

        return null;
    }

    /// <summary>The stored size of an EasyShare camera's picture; the height is even whatever the file says. 0 when not stated.</summary>
    public (int Width, int Height) Size => (Side(64019), Side(64020) + 1 & ~1);

    /// <summary>The part a viewer shows, in frame coordinates; null when none is stated.</summary>
    public RectI? Crop => Part(1003) ?? Part(64062, 64063, 64049, 64050);

    /// <summary>The gains of red, green and blue; empty when none are stated.</summary>
    public double[] Gains()
    {
        const ushort Balance = 1020;
        const ushort EasyShareBalance = 64013;
        if (SetInSoftware() is { Length: not 0 } software)
            return software;

        if (Values(EasyShareBalance) is [var easyShare, ..])
        {
            // The entry of each setting; two of them have none.
            ReadOnlySpan<ushort> places = [64037, 64040, 64039, 64041, 0, 0, 64042];
            return easyShare < (ulong)places.Length && Values(places[(int)easyShare]) is [var red, var green, var blue]
                ? [red, green, blue]
                : [];
        }

        return Values(Balance) is [< 10 and var balance, ..] ? Gains((int)balance) : [];
    }

    /// <summary>
    /// The table of 4,096 values that every stored sample goes through, its last value repeated when the file holds fewer; null
    /// when it holds none.
    /// </summary>
    public ushort[]? LinearTable() => LinearTable(_tiff, _entries, 2317);

    /// <summary><see cref="LinearTable()"/> of an entry of any directory.</summary>
    public static ushort[]? LinearTable(VendorTiff tiff, TiffIfd directory, ushort tag)
    {
        const int Length = 0x1000;
        ulong[] stated = tiff.Values(directory, tag);
        if (stated.Length == 0)
            return null;

        ushort[] table = new ushort[Length];
        for (int i = 0; i < table.Length; i++)
            table[i] = (ushort)Math.Min(stated[Math.Min(i, stated.Length - 1)], ushort.MaxValue);
        return table;
    }

    private double[] SetInSoftware()
    {
        const ushort Settings = 1021;
        const int SettingsBytes = 72;
        const int GainsAt = 40;
        if (_entries.Find(Settings) is not { Count: SettingsBytes } entry)
            return [];

        try
        {
            byte[] bytes = _tiff.Reader.ReadBytes(entry);
            return [Gain(0), Gain(1), Gain(2)];

            double Gain(int color) => 2048.0 / Read16(bytes.AsSpan(GainsAt + color * sizeof(ushort)));
        }
        catch (MalformedFileException)
        {
            return [];
        }
    }

    // The sensor's answers to a grey under each light, or for a colour temperature a polynomial of it.
    private double[] Gains(int balance)
    {
        const ushort Temperature = 2118;
        const ushort Answers = 2120;
        const ushort Corrections = 2130;
        const ushort Polynomials = 2140;
        const int Terms = 4;
        if (Reals((ushort)(Polynomials + balance)) is { Length: 3 * Terms } terms)
        {
            double hundreds = (Values(Temperature) is [var stated, ..] ? stated : 6500) / 100.0;
            double[] corrections = Reals((ushort)(Corrections + balance)) is { Length: 3 } found ? found : [1, 1, 1];
            double[] gains = new double[3];
            for (int color = 0; color < gains.Length; color++)
            {
                double sum = 0;
                for (int power = 0; power < Terms; power++)
                    sum += terms[color * Terms + power] * Math.Pow(hundreds, power);
                gains[color] = 2048 / (sum * corrections[color]);
            }

            return gains;
        }

        // Whole numbers with green's answer as the unit, which is how LibRaw states them; dcraw's 2048 over each answer is the
        // same balance to four digits.
        return Reals((ushort)(Answers + balance)) is [var red, var green, var blue]
            ? [Math.Truncate(green * green / red), green, Math.Truncate(green * green / blue)]
            : [];
    }

    private RectI? Part(ushort first) => Part(first, (ushort)(first + 1), (ushort)(first + 2), (ushort)(first + 3));

    // A part that starts at an odd column or row loses that one, so that it starts with the mosaic's first place.
    private RectI? Part(ushort left, ushort top, ushort width, ushort height)
    {
        if (Values(left) is not [var x, ..] || Values(top) is not [var y, ..] || Side(width) == 0 || Side(height) == 0)
            return null;

        (int oddColumn, int oddRow) = ((int)(x & 1), (int)(y & 1));
        return new RectI(
            (int)Math.Min(x, ushort.MaxValue) + oddColumn,
            (int)Math.Min(y, ushort.MaxValue) + oddRow,
            Side(width) - oddColumn,
            Side(height) - oddRow
        );
    }

    private int Side(ushort tag) => Values(tag) is [var side, ..] ? (int)Math.Min(side, 1 << 16) : 0;

    private ulong[] Values(ushort tag) => _tiff.Values(_entries, tag);

    private double[] Reals(ushort tag)
    {
        if (_entries.Find(tag) is not { Count: > 0 and <= MaxReals } entry)
            return [];

        try
        {
            return _tiff.Reader.ReadDoubles(entry);
        }
        catch (MalformedFileException)
        {
            return [];
        }
    }

    private int Read16(ReadOnlySpan<byte> bytes) =>
        _tiff.Reader.LittleEndian ? BinaryPrimitives.ReadUInt16LittleEndian(bytes) : BinaryPrimitives.ReadUInt16BigEndian(bytes);
}
