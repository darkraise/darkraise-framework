// Origin: https://dechifro.org/dcraw/dcraw.c (identify, parse_tiff_ifd, apply_tiff)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using System.Text;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Formats.Raw.Fujifilm;

/// <summary>A Fujifilm RAF: its header, its directory, the TIFF structure of newer cameras, and what they say of the samples.</summary>
internal sealed class RafFile
{
    /// <summary>The one camera whose sensor lies on its side, which its file does not say.</summary>
    public const string S2Pro = "S2Pro";

    private const string Make = "Fujifilm";
    private const int HeaderBytes = 0x6C;

    private readonly IByteSource _source;
    private readonly RawDecodeContext _context;
    private readonly RafDirectory _directory;

    // From here on everything of the raw picture is counted: a TIFF structure, or the samples themselves.
    private readonly long _data;
    private readonly VendorTiff? _tiff;
    private readonly TiffIfd? _picture;

    private RafFile(IByteSource source, RafHeader header, RawDecodeContext context)
    {
        _source = source;
        _context = context;
        Header = header;
        if (header.Model.StartsWith("DBP", StringComparison.Ordinal))
            throw new UnsupportedFormatException("Fujifilm DBP, a digital back's RAF, is not supported.");

        _directory = RafDirectory.Read(source, header.Directory, context.CancellationToken);
        _data = header.Data;
        Span<byte> start = stackalloc byte[4];
        if (_data < source.Length && source.ReadAt(_data, start) == start.Length && IsTiff(start))
        {
            _tiff = VendorTiff.Open(source, _data, context);
            _picture =
                _tiff.Directories.FirstOrDefault(directory => directory.Find(RafTag.StripOffset) is not null)
                ?? throw new MalformedFileException("The RAF's TIFF structure names no samples.");
        }

        Size = ReadSize();
        context.Limits.CheckImage(Size.Width, Size.Height);
        Bits = ReadBits();
        Sensor = RafSensor.Read(_directory, header.Model, Size);
        // Turned upright, a SuperCCD's picture is longer on a side than its stored samples.
        if (Sensor.Grid is { } grid)
            context.Limits.CheckImage(grid.Turned.Width, grid.Turned.Height);
    }

    public RafHeader Header { get; }

    /// <summary>The stored size.</summary>
    public SizeI Size { get; }

    /// <summary>The bits of a stored sample.</summary>
    public int Bits { get; }

    public RafSensor Sensor { get; }

    /// <exception cref="MalformedFileException">The file is damaged.</exception>
    /// <exception cref="UnsupportedFormatException">It is a form this decoder does not read.</exception>
    /// <exception cref="ImageLimitExceededException">The stored size passes a limit.</exception>
    public static RafFile Open(IByteSource source, RawDecodeContext context) => new(source, RafHeader.Read(source), context);

    public RawFrameFacts ReadFacts()
    {
        RectI crop = Sensor.Grid is { } turned ? turned.TurnedPart(Sensor.Crop) : Sensor.Crop;
        int orientation = Header.Model == S2Pro ? 6 : OpenExif(_source, Header, _context)?.Orientation ?? 1;
        return new RawFrameFacts
        {
            Mosaic = Sensor.Mosaic,
            ActiveArea = Sensor.Area,
            Crop = crop,
            Levels = ReadLevels(),
            Color = ReadColor(),
            Orientation = orientation,
            LinearCorrections = Sensor.Grid is { } grid ? [new SuperCcdDiamondCorrection(grid)] : [],
            PictureCorrections = Sensor.Grid is { } back ? [new SuperCcdTurnCorrection(back)] : [],
        };
    }

    public RawCameraColor ReadColor()
    {
        RawCameraColor color = VendorFacts.Color(Make, TableName(Header.Model), ReadGains());
        return color with { Model = Header.Model };
    }

    /// <summary>How the samples lie in the file; null when they are compressed.</summary>
    /// <exception cref="MalformedFileException">The file holds too little for the size it states.</exception>
    public PackedLayout? ReadLayout(out RawStream stream)
    {
        long pixels = (long)Size.Width * Size.Height;
        if (_tiff is null)
        {
            stream = new RawStream(_data, Math.Max(0, _source.Length - _data), Bits);
            bool isLittleEndian = OpenExif(_source, Header, _context)?.Reader.LittleEndian ?? true;
            // A sensor with two kinds of places stores a row of the sensitive ones and then a row of the others.
            int rowsPerRow = _directory.HasShiftedRows && Header.SecondDirectory != 0 ? 2 : 1;
            return Words(stream, rowsPerRow, !isLittleEndian);
        }

        long offset = _data + Number(RafTag.StripOffset);
        long stated = Number(RafTag.StripBytes);
        if (offset >= _source.Length)
            throw new MalformedFileException($"The RAF's samples at {offset} are not in the file of {_source.Length} bytes.");

        long left = _source.Length - offset;
        stream = new RawStream(offset, stated == 0 ? left : Math.Min(stated, left), Bits);
        if (stated == 0)
            stated = left;
        bool isPacked14 = Bits == 14 && stated * 4 == pixels * 7;
        if (IsCompressed(offset))
        {
            // Every compressed form spends at least one bit a sample; the frame is rented before the stream is read.
            if (Math.Min(stated, left) * 8 < pixels)
            {
                throw new MalformedFileException(
                    $"The compressed RAF has {Math.Min(stated, left)} bytes for {Size.Width}x{Size.Height} samples."
                );
            }

            return null;
        }

        if (stated * 8 < pixels * Bits)
        {
            throw new MalformedFileException(
                $"The RAF has {stated} bytes for {Size.Width}x{Size.Height} samples of {Bits} bits and no compressed stream of that size."
            );
        }

        if (Bits != 12 && !isPacked14)
            return Words(stream, 1, !_tiff.Reader.LittleEndian);

        bool hasWideUnits = isPacked14 || Number(RafTag.WideUnits) != 0;
        return Checked(
            new PackedLayout(offset, (long)Size.Width * Bits / 8, Bits, hasWideUnits ? 4 : 3)
            {
                ColumnSwap = hasWideUnits ? 0 : 1,
            }
        );
    }

    /// <summary>
    /// The JPEG the camera shows, and the thumbnail inside it. The one camera whose sensor lies on its side stores them upright.
    /// </summary>
    public static IReadOnlyList<RawPreview> ReadPreviews(IByteSource source, RawDecodeContext context)
    {
        var header = RafHeader.Read(source);
        VendorTiff? exif = OpenExif(source, header, context);
        int orientation = exif?.Orientation ?? 1;
        var previews = new List<RawPreview>();
        if (
            header.JpegLength <= source.Length - header.Jpeg
            && JpegFrame.Read(source, header.Jpeg, header.JpegLength) is { IsLossless: false } frame
        )
        {
            previews.Add(
                new RawPreview(RawPreviewKind.Jpeg, header.Jpeg, header.JpegLength, frame.Width, frame.Height, orientation)
            );
        }

        if (exif is not null)
            previews.AddRange(exif.Previews().Select(preview => preview with { Orientation = orientation }));
        return previews;
    }

    // The header of a compressed stream repeats the stored size, which plain samples do not do by chance.
    private bool IsCompressed(long offset)
    {
        const int Signature = 0x4953;
        Span<byte> header = stackalloc byte[16];
        return _source.ReadAt(offset, header) == header.Length
            && BinaryPrimitives.ReadUInt16BigEndian(header) == Signature
            && BinaryPrimitives.ReadUInt16BigEndian(header[5..]) == Size.Height
            && BinaryPrimitives.ReadUInt16BigEndian(header[9..]) == Size.Width;
    }

    private PackedLayout Words(RawStream stream, int rowsPerRow, bool isBigEndian) =>
        Checked(
            new PackedLayout(stream.Offset, (long)Size.Width * sizeof(ushort) * rowsPerRow, 16, 1)
            {
                IsWords = true,
                BigEndianWords = isBigEndian,
            }
        );

    // PackedSamples takes a file with half of its rows; one with fewer is refused before its frame is rented.
    private PackedLayout Checked(PackedLayout layout)
    {
        if ((_source.Length - layout.Offset) * 2 < (Size.Height - 2) * layout.RowBytes)
        {
            throw new MalformedFileException(
                $"The RAF has {Math.Max(0, _source.Length - layout.Offset)} bytes for {Size.Height} rows of {layout.RowBytes}."
            );
        }

        return layout;
    }

    private SizeI ReadSize()
    {
        (long width, long height) = (Number(RafTag.Width), Number(RafTag.Height));
        if (width == 0)
            width = _directory.Stored.Width;
        if (height == 0)
            height = _directory.Stored.Height;
        if (width is < 1 or > ushort.MaxValue || height is < 1 or > ushort.MaxValue)
            throw new MalformedFileException($"The RAF states a size of {width}x{height}.");
        return new SizeI((int)width, (int)height);
    }

    // The files without a TIFF structure hold words and do not state how many bits of one count.
    private int ReadBits()
    {
        const int Unstated = 14;
        long bits = Number(RafTag.Bits);
        if (bits == 0)
            return Header.Model == S2Pro ? 12 : Unstated;
        if (bits is not (12 or 14 or 16))
            throw new UnsupportedFormatException($"A RAF with samples of {bits} bits is not read.");
        return (int)bits;
    }

    private double[] ReadGains()
    {
        // Green, red, blue.
        ulong[] shot = _picture is null ? [] : _tiff!.Values(_picture, RafTag.Gains);
        if (shot.Length >= 3)
            return [shot[1], shot[0], shot[2]];
        if (_directory.Gains is not [var green, var red, _, var blue])
            return [];

        return LaterFacts.FujifilmGains(Header.Model, [red, green, blue]);
    }

    private RawLevels ReadLevels()
    {
        const int DarkerWhite = 15872;
        bool isDarker = _tiff is null ? Bits == 14 : Bits == 14 && Header.Model.StartsWith("GFX", StringComparison.Ordinal);
        var levels = new FileLevels { Bits = Bits, White = isDarker ? DarkerWhite : 0 };
        return VendorFacts.Levels(Make, TableName(Header.Model), WithBlack(levels));
    }

    private FileLevels WithBlack(FileLevels levels)
    {
        const int LargestSide = 8;
        ulong[] stated = _picture is null ? [] : _tiff!.Values(_picture, RafTag.Black);
        int side = (int)Math.Sqrt(stated.Length);
        if (side is > 0 and <= LargestSide)
        {
            int[] black = new int[side * side];
            for (int i = 0; i < black.Length; i++)
                black[i] = (int)Math.Min(stated[i], int.MaxValue);
            return levels with { Black = black, BlackColumns = side, BlackRows = side };
        }

        RawMosaic mosaic = Sensor.Mosaic;
        if (_directory.Black.Length == 0 || _directory.XTrans is not null)
            return levels;

        int[] byColor = new int[mosaic.Colors.Length];
        for (int i = 0; i < byColor.Length; i++)
            byColor[i] = _directory.Black[BlackOf(i % mosaic.Columns, i / mosaic.Columns)];
        return levels with { Black = byColor, BlackColumns = mosaic.Columns, BlackRows = mosaic.Rows };
    }

    // The entry of RafDirectory.Black for a place of the mosaic.
    private int BlackOf(int x, int y)
    {
        (RawMosaic mosaic, PointI place) = Sensor.Grid is { } grid
            ? (grid.DiamondMosaic, grid.ToDiamond(x, y))
            : (Sensor.Mosaic, new PointI(x, y));
        return mosaic.ColorAt(place.X, place.Y) switch
        {
            0 => 1,
            2 => 3,
            _ => mosaic.ColorAt(place.X + 1, place.Y) == 0 ? 0 : 2,
        };
    }

    private long Number(ushort tag)
    {
        ulong[] values = _picture is null ? [] : _tiff!.Values(_picture, tag);
        return values.Length == 0 ? 0 : (long)Math.Min(values[0], uint.MaxValue);
    }

    // The JPEG starts with the camera's Exif segment. A damaged one costs what only it says.
    private static VendorTiff? OpenExif(IByteSource source, RafHeader header, RawDecodeContext context)
    {
        const int ExifStart = 12;
        try
        {
            return VendorTiff.Open(source, header.Jpeg + ExifStart, context);
        }
        catch (FileFormatException)
        {
            return null;
        }
    }

    // The camera table has a blank in names like "GFX 50S", which later cameras leave out.
    private static string TableName(string model) =>
        model.StartsWith("GFX", StringComparison.Ordinal) && model.Length > 3 && char.IsAsciiDigit(model[3])
            ? $"GFX {model[3..]}"
            : model;

    private static bool IsTiff(ReadOnlySpan<byte> start) => start.SequenceEqual("II*\0"u8) || start.SequenceEqual("MM\0*"u8);

    private static class RafTag
    {
        public const ushort Width = 0xF001;
        public const ushort Height = 0xF002;
        public const ushort Bits = 0xF003;
        public const ushort WideUnits = 0xF006;
        public const ushort StripOffset = 0xF007;
        public const ushort StripBytes = 0xF008;
        public const ushort Black = 0xF00A;
        public const ushort Gains = 0xF00E;
    }
}

/// <summary>The fixed part at the start of a RAF.</summary>
/// <param name="Model">The camera's name without "FinePix".</param>
/// <param name="Jpeg">Where the JPEG starts.</param>
/// <param name="JpegLength">Its bytes.</param>
/// <param name="Directory">Where Fujifilm's directory of the first picture starts.</param>
/// <param name="SecondDirectory">
/// Where that of the second picture starts, or 0. A sensor with two kinds of places has one: the less sensitive places make a
/// picture of their own, which is not read.
/// </param>
/// <param name="Data">Where the raw data of the first picture start.</param>
internal sealed record RafHeader(string Model, long Jpeg, long JpegLength, long Directory, long SecondDirectory, long Data)
{
    /// <exception cref="MalformedFileException">The file is no RAF or ends inside its header.</exception>
    public static RafHeader Read(IByteSource source)
    {
        const int SecondDirectoryAt = 0x78;
        Span<byte> header = stackalloc byte[SecondDirectoryAt + sizeof(uint)];
        if (source.ReadAt(0, header) < header.Length || !header.StartsWith("FUJIFILM"u8))
            throw new MalformedFileException("The file has no RAF header.");

        // Older files have the JPEG in the place of the second directory's offset.
        long jpeg = BinaryPrimitives.ReadUInt32BigEndian(header[0x54..]);
        long second = jpeg > SecondDirectoryAt ? BinaryPrimitives.ReadUInt32BigEndian(header[SecondDirectoryAt..]) : 0;
        return new RafHeader(
            ReadModel(header.Slice(0x1C, 32)),
            jpeg,
            BinaryPrimitives.ReadUInt32BigEndian(header[0x58..]),
            BinaryPrimitives.ReadUInt32BigEndian(header[0x5C..]),
            second,
            BinaryPrimitives.ReadUInt32BigEndian(header[0x64..])
        );
    }

    private static string ReadModel(ReadOnlySpan<byte> field)
    {
        int end = field.IndexOf((byte)0);
        string name = Encoding.ASCII.GetString(end < 0 ? field : field[..end]).Trim();
        return name.StartsWith("FinePix", StringComparison.Ordinal) ? name["FinePix".Length..].Trim() : name;
    }
}
