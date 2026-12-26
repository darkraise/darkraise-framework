// Origin: https://dechifro.org/dcraw/dcraw.c (parse_mos, romm_coeff)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.IO;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Formats.Raw.Legacy;

/// <summary>
/// The records of a Leaf file: each a mark, a name of 40 bytes, a length and a value, which is text or records again.
/// </summary>
internal sealed class LeafRecords
{
    private const ushort Tag = 34310;
    private const int HeadBytes = 52;
    private const int NameAt = 8;
    private const int NameBytes = 40;
    private const int MaxRecords = 4096;
    private const int MaxDepth = 16;
    private const int LongestText = 256;

    private static readonly string[] s_models =
    [
        "",
        "DCB2",
        "Volare",
        "Cantare",
        "CMost",
        "Valeo 6",
        "Valeo 11",
        "Valeo 22",
        "Valeo 11p",
        "Valeo 17",
        "",
        "Aptus 17",
        "Aptus 22",
        "Aptus 75",
        "Aptus 65",
        "Aptus 54S",
        "Aptus 65S",
        "Aptus 75S",
        "AFi 5",
        "AFi 6",
        "AFi 7",
        "AFi-II 7",
        "Aptus-II 7",
        "",
        "Aptus-II 6",
        "",
        "",
        "Aptus-II 10",
        "Aptus-II 5",
        "",
        "",
        "",
        "",
        "Aptus-II 10R",
        "Aptus-II 8",
        "",
        "Aptus-II 12",
        "",
        "AFi-II 12",
    ];

    private readonly IByteSource _source;
    private readonly RawDecodeContext _context;
    private int _count;
    private int _storedTurn;
    private int? _turn;

    private LeafRecords(IByteSource source, RawDecodeContext context)
    {
        _source = source;
        _context = context;
    }

    /// <summary>The name of the digital back; empty when it is none dcraw lists.</summary>
    public string Model { get; private set; } = "";

    /// <summary>The gains of red, green and blue; empty when none are stated.</summary>
    public double[] Gains { get; private set; } = [];

    /// <summary>
    /// From the balanced samples to the RGB of ROMM (ProPhoto), nine numbers row by row; empty when none are stated.
    /// </summary>
    public double[] CameraToRomm { get; private set; } = [];

    /// <summary>The colours of a place: 1 for a mosaic, more for a picture of several shots; 0 when not stated.</summary>
    public int Planes { get; private set; }

    /// <summary>The place of red, 0-3 row by row, in a sensor that is not turned.</summary>
    public int RedPlace { get; private set; }

    /// <summary>The quarter turns by which the samples are stored.</summary>
    public int StoredQuarterTurns => _storedTurn / 90;

    /// <summary>The EXIF orientation, 1-8; null when the records state no turn.</summary>
    public int? Orientation
    {
        get
        {
            if (_turn is not { } degrees)
                return null;

            int turn = (degrees % 360 + 360) % 360;
            return turn switch
            {
                90 => 6,
                180 => 3,
                270 => 8,
                _ => 1,
            };
        }
    }

    /// <summary>The bytes of the JPEG preview in the file; (0, 0) when there is none.</summary>
    public (long Offset, long Length) Preview { get; private set; }

    /// <summary>Reads the records of the first directory that has some.</summary>
    /// <exception cref="ImageLimitExceededException">The file has more than 4,096 of them.</exception>
    public static LeafRecords Read(IByteSource source, VendorTiff tiff, RawDecodeContext context)
    {
        var records = new LeafRecords(source, context);
        foreach (TiffIfd directory in tiff.Directories)
        {
            if (directory.Find(Tag) is not { IsInline: false } entry || entry.ValueOrOffset >= (ulong)source.Length)
                continue;

            long offset = (long)entry.ValueOrOffset;
            records.ReadLevel(offset, offset + (long)Math.Min(entry.Count, (ulong)(source.Length - offset)), 1);
            break;
        }

        return records;
    }

    private void ReadLevel(long at, long end, int depth)
    {
        Span<byte> head = stackalloc byte[HeadBytes];
        while (end - at >= HeadBytes && _source.ReadAt(at, head) == HeadBytes && head.StartsWith("PKTS"u8))
        {
            _context.CancellationToken.ThrowIfCancellationRequested();
            if (++_count > MaxRecords)
                throw new ImageLimitExceededException($"The Leaf file has more than {MaxRecords} records.");

            ReadOnlySpan<byte> name = head.Slice(NameAt, NameBytes);
            int nameEnd = name.IndexOf((byte)0);
            long value = at + HeadBytes;
            long length = Math.Min(BinaryPrimitives.ReadUInt32BigEndian(head[(NameAt + NameBytes)..]), end - value);
            Take(nameEnd < 0 ? name : name[..nameEnd], value, length);
            if (depth < MaxDepth)
                ReadLevel(value, value + length, depth + 1);
            at = value + length;
        }
    }

    private void Take(ReadOnlySpan<byte> name, long value, long length)
    {
        if (name.SequenceEqual("JPEG_preview_data"u8))
        {
            Preview = (value, length);
        }
        else if (name.SequenceEqual("ShootObj_back_type"u8))
        {
            if (Integers(value, length, 1) is [var model] && (uint)model < (uint)s_models.Length)
                Model = s_models[model];
        }
        else if (name.SequenceEqual("icc_camera_to_tone_matrix"u8))
        {
            TakeMatrix(Singles(value, length));
        }
        else if (name.SequenceEqual("CaptProf_color_matrix"u8))
        {
            TakeMatrix(Array.ConvertAll(Words(value, length, 9), Real));
        }
        else if (name.SequenceEqual("CaptProf_number_of_planes"u8))
        {
            Planes = Integers(value, length, 1) is [var planes] ? planes : Planes;
        }
        else if (name.SequenceEqual("CaptProf_raw_data_rotation"u8))
        {
            if (Integers(value, length, 1) is [var turn])
                (_storedTurn, _turn) = (turn, turn);
        }
        else if (name.SequenceEqual("CaptProf_mosaic_pattern"u8))
        {
            // 0 is the first green, 1 red; the places go around the four, not row by row.
            if (Array.IndexOf(Integers(value, length, 4), 1) is >= 0 and var red)
                RedPlace = red ^ red >> 1;
        }
        else if (name.SequenceEqual("ImgProf_rotation_angle"u8))
        {
            if (Integers(value, length, 1) is [var angle])
                _turn = unchecked(angle - _storedTurn);
        }
        else if (name.SequenceEqual("NeutObj_neutrals"u8) && Gains.Length == 0)
        {
            if (Integers(value, length, 4) is [var white, var red, var green, var blue])
                Gains = [(double)white / red, (double)white / green, (double)white / blue];
        }
    }

    private void TakeMatrix(double[] matrix)
    {
        if (matrix.Length == 9 && Array.TrueForAll(matrix, double.IsFinite))
            CameraToRomm = matrix;
    }

    private double[] Singles(long value, long length)
    {
        const int Numbers = 9;
        Span<byte> bytes = stackalloc byte[Numbers * sizeof(float)];
        if (length < bytes.Length || _source.ReadAt(value, bytes) != bytes.Length)
            return [];

        double[] numbers = new double[Numbers];
        for (int i = 0; i < numbers.Length; i++)
            numbers[i] = BinaryPrimitives.ReadSingleBigEndian(bytes[(i * sizeof(float))..]);
        return numbers;
    }

    // Empty unless there are so many numbers.
    private int[] Integers(long value, long length, int count)
    {
        string[] words = Words(value, length, count);
        int[] numbers = new int[words.Length];
        for (int i = 0; i < words.Length; i++)
        {
            if (!int.TryParse(words[i], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out numbers[i]))
                return [];
        }

        return numbers;
    }

    private static double Real(string word) =>
        double.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) ? number : double.NaN;

    // The first words of a text; empty when it holds fewer.
    private string[] Words(long value, long length, int count)
    {
        Span<byte> bytes = stackalloc byte[LongestText];
        bytes = bytes[..(int)Math.Min(length, LongestText)];
        bytes = bytes[.._source.ReadAt(value, bytes)];
        int end = bytes.IndexOf((byte)0);
        string text = Encoding.ASCII.GetString(end < 0 ? bytes : bytes[..end]);
        string[] words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return words.Length < count ? [] : words[..count];
    }
}
