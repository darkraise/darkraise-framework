// Origin: https://dechifro.org/dcraw/dcraw.c (parse_phase_one, romm_coeff)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using System.Text;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.MediumFormat;

/// <summary>
/// The directory of a Phase One IIQ file, checked: its offsets here count from the start of the file. It hangs behind a TIFF
/// header or starts the file itself.
/// </summary>
internal sealed class PhaseOneDirectory
{
    private const int HeaderBytes = 12;
    private const int EntryBytes = 16;
    private const int MaxEntries = 1000;
    private const int LongestName = 63;

    // From the 32 bytes at the start of a file, in which the directory's own header is looked for.
    private const int SearchedBytes = 32;

    private readonly IByteSource _source;
    private readonly long _base;

    private PhaseOneDirectory(IByteSource source, long start, bool littleEndian)
    {
        _source = source;
        _base = start;
        LittleEndian = littleEndian;
    }

    /// <summary>The byte order of the directory, the samples and the black tables.</summary>
    public bool LittleEndian { get; }

    /// <summary>The stored form: 0 to 3, 5, 6 or 8.</summary>
    public int Format { get; private set; }

    /// <summary>The stored columns.</summary>
    public int Width { get; private set; }

    /// <summary>The stored rows.</summary>
    public int Height { get; private set; }

    /// <summary>The first lit column as the file has it: the sensor's red samples are at its even distances.</summary>
    public int Left { get; private set; }

    /// <summary>The first lit row, likewise.</summary>
    public int Top { get; private set; }

    /// <summary>The lit part from the first even column and row on, so that it starts with a whole cell of the pattern.</summary>
    public RectI Area { get; private set; }

    /// <summary>The EXIF orientation.</summary>
    public int Orientation { get; private set; } = 1;

    /// <summary>The first byte of the samples.</summary>
    public long DataOffset { get; private set; }

    /// <summary>The bytes of the samples that the file holds.</summary>
    public long DataLength { get; private set; }

    /// <summary>The two numbers that mask the words of formats 1 and 2, in the order of the file.</summary>
    public (ushort Even, ushort Odd) Key { get; private set; }

    /// <summary>The table of the rows' places: 32 bits each, counted from <see cref="DataOffset"/>. 0 when there is none.</summary>
    public long RowOffsets { get; private set; }

    /// <summary>The black of every sample.</summary>
    public int Black { get; private set; }

    /// <summary>The first column of the sensor's right half, at most <see cref="Width"/>.</summary>
    public int SplitColumn { get; private set; }

    /// <summary>The first row of the sensor's lower half, at most <see cref="Height"/>.</summary>
    public int SplitRow { get; private set; }

    /// <summary>Two signed words a row, for the left and the right half; 0 when there are none.</summary>
    public long RowBlacks { get; private set; }

    /// <summary>Two signed words a column, for the upper and the lower half; 0 when there are none.</summary>
    public long ColumnBlacks { get; private set; }

    /// <summary>The block of the sensor's corrections.</summary>
    public long CorrectionsOffset { get; private set; }

    /// <summary>The bytes of <see cref="CorrectionsOffset"/>'s block; 0 when there is none.</summary>
    public long CorrectionsLength { get; private set; }

    /// <summary>Tag 0x210, a temperature that one correction counts with.</summary>
    public float Temperature { get; private set; }

    /// <summary>Tag 0x21a, which chooses among the tables of correction 0x412.</summary>
    public uint LinearityKey { get; private set; }

    /// <summary>The as-shot gains of red, green and blue, or empty.</summary>
    public double[] Gains { get; private set; } = [];

    /// <summary>The matrix from XYZ (D65) to the balanced camera, or empty when the file states none that has an inverse.</summary>
    public double[] XyzToCamera { get; private set; } = [];

    /// <summary>The back's name in its firmware's text, or empty.</summary>
    public string Name { get; private set; } = "";

    /// <summary>Whether the samples are compressed, each row on its own, with the file's row table.</summary>
    public bool IsRowCompressed => Format is 3 or 5 or 8;

    /// <summary>Reads the directory and checks the picture's size against the limits.</summary>
    /// <exception cref="UnsupportedFormatException">The file holds no such directory, or samples of an unknown form.</exception>
    /// <exception cref="MalformedFileException">The directory is damaged, or names parts that are not in the file.</exception>
    /// <exception cref="ImageLimitExceededException">The picture passes a limit, or the directory has too many entries.</exception>
    public static PhaseOneDirectory Read(IByteSource source, RawDecodeContext context)
    {
        Span<byte> head = stackalloc byte[SearchedBytes];
        head = head[..source.ReadAt(0, head)];
        int little = head.IndexOf("IIII"u8);
        int start = little >= 0 ? little : head.IndexOf("MMMM"u8);
        if (start < 0)
            throw new UnsupportedFormatException("The Phase One file has no directory of its own for its raw samples.");

        var directory = new PhaseOneDirectory(source, start, little >= 0);
        directory.ReadEntries(context.CancellationToken);
        directory.Check(context.Limits);
        return directory;
    }

    /// <summary>Whether the sample at a place of the frame is red (0), green beside red (1), blue (2) or green beside blue (3).</summary>
    public int ColorAt(int x, int y)
    {
        int column = (x - Left) & 1;
        return ((y - Top) & 1) == 0 ? column : 3 - column;
    }

    /// <summary>Reads a table of 16-bit words of this file.</summary>
    public short[] ReadWords(long offset, int count)
    {
        short[] words = AllocationHook.Allocate<short>(count);
        byte[] bytes = CodecBuffers.Rent(count * sizeof(short));
        try
        {
            Fill(offset, bytes.AsSpan(0, count * sizeof(short)));
            for (int i = 0; i < words.Length; i++)
                words[i] = (short)U16(bytes.AsSpan(i * sizeof(short)));
            return words;
        }
        finally
        {
            CodecBuffers.Return(bytes);
        }
    }

    /// <summary>A 16-bit number in the file's byte order.</summary>
    public ushort U16(ReadOnlySpan<byte> bytes) =>
        LittleEndian ? BinaryPrimitives.ReadUInt16LittleEndian(bytes) : BinaryPrimitives.ReadUInt16BigEndian(bytes);

    /// <summary>A 32-bit number in the file's byte order.</summary>
    public uint U32(ReadOnlySpan<byte> bytes) =>
        LittleEndian ? BinaryPrimitives.ReadUInt32LittleEndian(bytes) : BinaryPrimitives.ReadUInt32BigEndian(bytes);

    private void ReadEntries(CancellationToken cancellationToken)
    {
        Span<byte> header = stackalloc byte[HeaderBytes];
        Fill(_base, header);
        if (U32(header[4..]) >> 8 != 0x526177)
            throw new MalformedFileException("The Phase One file's own directory does not start with its signature.");

        long offset = _base + U32(header[8..]);
        Fill(offset, header[..8]);
        uint count = U32(header);
        if (count > MaxEntries)
            throw new ImageLimitExceededException($"The Phase One directory has {count} entries; the most is {MaxEntries}.");

        cancellationToken.ThrowIfCancellationRequested();
        byte[] entries = new byte[count * EntryBytes];
        Fill(offset + 8, entries);
        for (int at = 0; at < entries.Length; at += EntryBytes)
        {
            ReadOnlySpan<byte> entry = entries.AsSpan(at, EntryBytes);
            Take(U32(entry), U32(entry[8..]), U32(entry[12..]), entry[12..]);
        }
    }

    private void Take(uint tag, uint length, uint value, ReadOnlySpan<byte> bytes)
    {
        switch (tag)
        {
            case 0x100:
                Orientation = (value & 3) switch
                {
                    1 => 6,
                    2 => 8,
                    3 => 3,
                    _ => 1,
                };
                break;
            case 0x106:
                XyzToCamera = Inverse(ReadFloats(value, 9));
                break;
            case 0x107:
                Gains = Array.ConvertAll(ReadFloats(value, 3), gain => (double)gain);
                break;
            case 0x108:
                Width = Side(value);
                break;
            case 0x109:
                Height = Side(value);
                break;
            case 0x10a:
                Left = Side(value);
                break;
            case 0x10b:
                Top = Side(value);
                break;
            case 0x10c:
                Area = Area with { Width = Side(value) };
                break;
            case 0x10d:
                Area = Area with { Height = Side(value) };
                break;
            case 0x10e:
                Format = Side(value);
                break;
            case 0x10f:
                (DataOffset, DataLength) = (_base + value, length);
                break;
            case 0x110:
                (CorrectionsOffset, CorrectionsLength) = (_base + value, length);
                break;
            case 0x112:
                Key = (U16(bytes), U16(bytes[2..]));
                break;
            case 0x210:
                Temperature = BitConverter.UInt32BitsToSingle(value);
                break;
            case 0x21a:
                LinearityKey = value;
                break;
            case 0x21c:
                RowOffsets = _base + value;
                break;
            case 0x21d:
                Black = Side(value);
                break;
            case 0x222:
                SplitColumn = Side(value);
                break;
            case 0x223:
                RowBlacks = _base + value;
                break;
            case 0x224:
                SplitRow = Side(value);
                break;
            case 0x225:
                ColumnBlacks = _base + value;
                break;
            case 0x301:
                Name = ReadName(value, length);
                break;
        }

        // A number no picture's side reaches stands for any larger one.
        static int Side(uint value) => (int)Math.Min(value, int.MaxValue / 4);
    }

    private void Check(DecodeLimits limits)
    {
        if (Format is not ((>= 0 and <= 3) or 5 or 6 or 8))
            throw new UnsupportedFormatException($"Phase One IIQ samples of format {Format} are not supported.");

        limits.CheckImage(Width, Height);
        if (Area.Width < 1 || Area.Height < 1 || Left + Area.Width > Width || Top + Area.Height > Height)
        {
            throw new MalformedFileException(
                $"The Phase One file's picture of {Area.Width}x{Area.Height} at {Left}, {Top} is not in its {Width}x{Height} samples."
            );
        }

        (int right, int bottom) = (Left + Area.Width, Top + Area.Height);
        (int x, int y) = (Left + (Left & 1), Top + (Top & 1));
        if (x >= right || y >= bottom)
            throw new MalformedFileException("The Phase One file's picture is one row or column.");

        Area = new RectI(x, y, right - x, bottom - y);
        SplitColumn = Math.Min(SplitColumn, Width);
        SplitRow = Math.Min(SplitRow, Height);
        if (Black >= ushort.MaxValue - 3)
            throw new MalformedFileException($"The Phase One file's black level of {Black} leaves no light.");

        // The least bits a sample takes: a row's code lengths are 5 bits at least, and format 6 is a later decoder's.
        long leastBits = Format switch
        {
            3 or 5 or 8 => 5,
            6 => 1,
            _ => 16,
        };
        DataLength = Math.Min(DataLength, Math.Max(0, _source.Length - DataOffset));
        if (DataLength * 8 < Width * leastBits * Height)
        {
            throw new MalformedFileException(
                $"The Phase One file has {DataLength} bytes for its {Width}x{Height} samples of format {Format}."
            );
        }

        CheckTable(RowOffsets, IsRowCompressed || Format == 6 ? Height * 4L : 0, "row starts");
        CheckTable(RowBlacks, RowBlacks == 0 ? 0 : Height * 4L, "rows' black levels");
        CheckTable(ColumnBlacks, ColumnBlacks == 0 ? 0 : Width * 4L, "columns' black levels");
        CheckTable(CorrectionsOffset, CorrectionsLength, "corrections");
        if (CorrectionsLength > limits.MaxMetadataBytes)
        {
            throw new ImageLimitExceededException(
                $"The Phase One file's corrections take {CorrectionsLength} bytes; the MaxMetadataBytes limit is {limits.MaxMetadataBytes}."
            );
        }
    }

    private void CheckTable(long offset, long length, string what)
    {
        if (length != 0 && (offset == 0 || length > _source.Length - offset))
            throw new MalformedFileException($"The Phase One file does not hold its table of {what}.");
    }

    private float[] ReadFloats(uint offset, int count)
    {
        Span<byte> bytes = stackalloc byte[9 * sizeof(float)];
        bytes = bytes[..(count * sizeof(float))];
        Fill(_base + offset, bytes);
        float[] values = new float[count];
        for (int i = 0; i < count; i++)
            values[i] = BitConverter.UInt32BitsToSingle(U32(bytes[(i * sizeof(float))..]));
        return values;
    }

    // "P65+-M, Firmware: Main=5.2.2, ...": the back, and the mount it was made for.
    private string ReadName(uint offset, uint length)
    {
        Span<byte> bytes = stackalloc byte[(int)Math.Min(length, LongestName)];
        Fill(_base + offset, bytes);
        int end = bytes.IndexOfAny((byte)0, (byte)',');
        string name = Encoding.ASCII.GetString(end < 0 ? bytes : bytes[..end]);
        int camera = name.IndexOf(" camera", StringComparison.Ordinal);
        if (camera >= 0)
            name = name[..camera];
        name = name.Trim();
        return name.Length > 2 && name[^2] == '-' ? name[..^2] : name;
    }

    // The file's matrix takes the balanced camera to ROMM RGB; the table of the cameras has the way from XYZ.
    private static double[] Inverse(float[] cameraToRomm)
    {
        ReadOnlySpan<double> rommToSrgb =
        [
            2.034193,
            -0.727420,
            -0.306766,
            -0.228811,
            1.231729,
            -0.002922,
            -0.008565,
            -0.153273,
            1.161839,
        ];
        ReadOnlySpan<double> srgbToXyz =
        [
            0.4124564,
            0.3575761,
            0.1804375,
            0.2126729,
            0.7151522,
            0.0721750,
            0.0193339,
            0.1191920,
            0.9503041,
        ];
        double[] cameraToSrgb = new double[9];
        double[] cameraToXyz = new double[9];
        CameraColorBuilder.Multiply(rommToSrgb, Array.ConvertAll(cameraToRomm, value => (double)value), cameraToSrgb);
        CameraColorBuilder.Multiply(srgbToXyz, cameraToSrgb, cameraToXyz);
        ReadOnlySpan<double> m = cameraToXyz;
        double[] adjugate =
        [
            m[4] * m[8] - m[5] * m[7],
            m[2] * m[7] - m[1] * m[8],
            m[1] * m[5] - m[2] * m[4],
            m[5] * m[6] - m[3] * m[8],
            m[0] * m[8] - m[2] * m[6],
            m[2] * m[3] - m[0] * m[5],
            m[3] * m[7] - m[4] * m[6],
            m[1] * m[6] - m[0] * m[7],
            m[0] * m[4] - m[1] * m[3],
        ];
        double determinant = m[0] * adjugate[0] + m[1] * adjugate[3] + m[2] * adjugate[6];
        return Math.Abs(determinant) > 1e-6 && double.IsFinite(determinant)
            ? Array.ConvertAll(adjugate, value => value / determinant)
            : [];
    }

    private void Fill(long offset, Span<byte> bytes)
    {
        if (offset > _source.Length - bytes.Length || _source.ReadAt(offset, bytes) < bytes.Length)
            throw new MalformedFileException($"The Phase One file ends before the {bytes.Length} bytes at {offset}.");
    }
}
