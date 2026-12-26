// Origin: https://dechifro.org/dcraw/dcraw.c (parse_tiff, parse_tiff_ifd, apply_tiff, identify)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Text;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Formats.Raw.Cameras;

/// <summary>The TIFF structure of a maker's file: its directories, the camera's name, the picture and the previews.</summary>
internal sealed class VendorTiff
{
    /// <summary>The headers of a TIFF, an ORF (IIRO, IIRS, MMOR) and an RW2 or RWL (IIU).</summary>
    public static TiffHeaderRules Rules { get; } = new(true, true, true, true, [0x4F52, 0x5352, 0x0055]);

    private const int MaxDirectories = 64;
    private const int MaxEntries = 4096;
    private const int MaxValues = 65_536;
    private const long MaxValueBytes = 16L << 20;
    private const long MaxTotalBytes = 64L << 20;
    private const int LongestText = 64;

    private const ushort MakeTag = 271;
    private const ushort SubIfds = 330;
    private const ushort Exif = 34665;
    private const ushort LeafData = 34310;

    // The names in the order they are looked for: a camera of Pentax may be made by "RICOH IMAGING COMPANY" and then says
    // "PENTAX" in its model.
    private static readonly (string Part, string Name)[] s_makes =
    [
        ("Canon", "Canon"),
        ("Epson", "Epson"),
        ("Fujifilm", "Fujifilm"),
        ("Hasselblad", "Hasselblad"),
        ("Kodak", "Kodak"),
        ("Leaf", "Leaf"),
        ("Leica", "Leica"),
        ("Minolta", "Minolta"),
        ("Nikon", "Nikon"),
        ("Olympus", "Olympus"),
        ("OM Digital", "Olympus"),
        ("Panasonic", "Panasonic"),
        ("Ricoh", "Ricoh"),
        ("Pentax", "Pentax"),
        ("Phase One", "Phase One"),
        ("Samsung", "Samsung"),
        ("Sigma", "Sigma"),
        ("Sony", "Sony"),
    ];

    // Programs that write a camera's name into the finished pictures they make.
    private static readonly string[] s_converters = ["Adobe", "dcraw", "UFRaw", "Bibble", "Nikon Scan"];

    private readonly IByteSource _source;
    private readonly long _offset;
    private readonly RawDecodeContext _context;
    private readonly List<TiffIfd> _directories = [];
    private readonly HashSet<long> _seen = [];

    private VendorTiff(IByteSource source, long offset, RawDecodeContext context, TiffReader reader)
    {
        _source = source;
        _offset = offset;
        _context = context;
        Reader = reader;
    }

    /// <summary>
    /// Reads the first chain of directories, their SubIFDs and the Exif directory; at most 64 in all, each once. A damaged
    /// directory other than the first is left out.
    /// </summary>
    /// <param name="source">The file.</param>
    /// <param name="offset">Where the structure starts; offsets inside it count from here.</param>
    /// <param name="context">The decode.</param>
    /// <exception cref="MalformedFileException">The header or the first directory is damaged.</exception>
    /// <exception cref="ImageLimitExceededException">The file has more directories, or the first one too many entries.</exception>
    public static VendorTiff Open(IByteSource source, long offset, RawDecodeContext context)
    {
        if (offset < 0 || offset >= source.Length)
            throw new MalformedFileException($"The TIFF structure at {offset} is not in the file of {source.Length} bytes.");

        long most = context.Limits.MaxDecompressedBytes;
        var limits = new ContainerLimits(
            1,
            MaxDirectories,
            Math.Min(MaxValueBytes, most),
            Math.Min(MaxTotalBytes, most),
            MaxEntries
        );
        TiffReader reader = TiffReader.Open(source, offset, limits, Rules, context.CancellationToken);
        TiffIfd first = reader.ReadIfd(reader.FirstIfdOffset);
        var tiff = new VendorTiff(source, offset, context, reader);
        tiff._seen.Add(reader.FirstIfdOffset);
        tiff.Add(first);
        for (TiffIfd? last = first; last is { NextOffset: not 0 }; )
            last = tiff.TryAdd(last.NextOffset);

        tiff.Orientation = tiff.First(directory => tiff.Number(directory, 274)) is >= 1 and <= 8 and var turn ? (int)turn : 1;
        (tiff.Make, tiff.Model) = tiff.ReadName();
        return tiff;
    }

    /// <summary>Reads the values of the directories' entries.</summary>
    public TiffReader Reader { get; }

    /// <summary>Every directory, in the order of the file: a SubIFD follows its parent.</summary>
    public IReadOnlyList<TiffIfd> Directories => _directories;

    /// <summary>
    /// The maker's name, shortened to one of <see cref="CameraTable"/>'s spellings (Canon, Epson, Fujifilm, Hasselblad, Kodak,
    /// Leaf, Leica, Minolta, Nikon, Olympus, Panasonic, Pentax, Phase One, Ricoh, Samsung, Sigma, Sony; OM Digital Solutions
    /// is Olympus); a maker not among them as the file has it. Leaf's files state it by a directory entry of their own. Empty
    /// when the file states none.
    /// </summary>
    public string Make { get; private set; } = "";

    /// <summary>The maker's name as the file has it; empty when it states none.</summary>
    public string StatedMake => FirstText(MakeTag).Trim();

    /// <summary>The model without the maker's name in front, blanks at either end taken off.</summary>
    public string Model { get; private set; } = "";

    /// <summary>The EXIF orientation, 1-8; 1 when the file states none or another number.</summary>
    public int Orientation { get; private set; } = 1;

    /// <summary>
    /// The directory of the sensor's picture, by dcraw's rule: the largest one that is not a JPEG preview; of equal ones the
    /// one with more bits a sample. Null when there is none.
    /// </summary>
    /// <remarks>
    /// Large is the size in bits. A directory without a depth has the size and the depth of its lossless JPEG stream, as
    /// Canon's have. JPEG of compression 7 with 8 bits and three samples counts as a preview too, which dcraw does not do:
    /// Sony's cameras write one larger than the picture beside a picture of a part of the sensor.
    /// </remarks>
    /// <exception cref="UnsupportedFormatException">
    /// It is a finished picture: a converter or a scanner keeps the camera's name in the TIFF it writes.
    /// </exception>
    public TiffIfd? Picture
    {
        get
        {
            const long OldJpeg = 6;
            const long Jpeg = 7;
            TiffIfd? picture = null;
            PictureForm chosen = default;
            (long pixels, long bits) = (0, 0);
            foreach (TiffIfd directory in _directories)
            {
                var form = PictureForm.Read(this, directory);
                bool isPreview = form is { Compression: OldJpeg, Samples: 3 } or { Compression: Jpeg, Samples: 3, Bits: 8 };
                if (isPreview || (form.Width | form.Height) >= 0x1_0000)
                    continue;

                long size = form.Width * form.Height;
                if (size == 0 || (bits == 0 ? size <= pixels : size * form.Bits <= pixels * bits))
                    continue;

                (picture, chosen) = (directory, form);
                (pixels, bits) = (size, form.Bits);
            }

            if (picture is not null && (IsFinished(chosen) || _directories.Exists(IsWrittenByConverter)))
            {
                throw new UnsupportedFormatException(
                    $"The TIFF file names a camera of {Make}, but holds a finished picture and no raw samples."
                );
            }

            return picture;
        }
    }

    /// <summary>
    /// The integer values of an entry, or empty when the directory has none, it cannot be read or it holds more than 65,536.
    /// </summary>
    public ulong[] Values(TiffIfd directory, ushort tag)
    {
        if (directory.Find(tag) is not { Count: > 0 and <= MaxValues } entry)
            return [];

        try
        {
            return Reader.ReadUInt64s(entry);
        }
        catch (MalformedFileException)
        {
            return [];
        }
    }

    /// <summary>The maker note, or null when there is none or its form is not one <see cref="MakerNote.Open"/> knows.</summary>
    public MakerNote? OpenMakerNote()
    {
        const ushort Note = 37500;
        foreach (TiffIfd directory in _directories)
        {
            if (directory.Find(Note) is not { IsInline: false } entry || entry.ValueOrOffset >= (ulong)(_source.Length - _offset))
                continue;

            long length = (long)Math.Min(entry.Count, (ulong)_source.Length);
            return MakerNote.Open(
                _source,
                _offset + (long)entry.ValueOrOffset,
                length,
                _offset,
                Reader.LittleEndian,
                Make,
                _context
            );
        }

        return null;
    }

    /// <summary>
    /// The JPEG previews of the directories (JPEGInterchangeFormat, or one strip of compression 6, 7 or 34892 that is not
    /// lossless). A maker's other previews are the reader's to add.
    /// </summary>
    public IReadOnlyList<RawPreview> Previews()
    {
        var previews = new List<RawPreview>();
        foreach (TiffIfd directory in _directories)
        {
            if (
                PreviewOf(directory) is { } preview
                && !previews.Exists(other => other.Offset == preview.Offset)
                && JpegFrame.Read(_source, preview.Offset, preview.Length) is { IsLossless: false }
            )
            {
                previews.Add(preview);
            }
        }

        return previews;
    }

    /// <summary>
    /// Names a maker and a model as <see cref="Make"/> and <see cref="Model"/> do, for a file that is no TIFF.
    /// </summary>
    public static (string Make, string Model) Name(string make, string model)
    {
        make = make.Trim();
        foreach ((string part, string name) in s_makes)
        {
            if (make.Contains(part, StringComparison.OrdinalIgnoreCase))
            {
                make = name;
                break;
            }
        }

        if (make is "Kodak" or "Leica")
        {
            model = Before(model, " DIGITAL CAMERA", StringComparison.OrdinalIgnoreCase);
            model = Before(model, "FILE VERSION", StringComparison.Ordinal);
        }

        model = model.Trim();
        if (model.StartsWith("PENTAX", StringComparison.OrdinalIgnoreCase))
            make = "Pentax";
        if (make.Length != 0)
            model = After(model, make + " ", StringComparison.OrdinalIgnoreCase);
        model = After(model, "FinePix ", StringComparison.Ordinal);
        model = After(model, "Digital Camera ", StringComparison.Ordinal);
        return (make, model.Trim());
    }

    private static string Before(string text, string mark, StringComparison comparison) =>
        text.IndexOf(mark, comparison) is >= 0 and var at ? text[..at] : text;

    private static string After(string text, string start, StringComparison comparison) =>
        text.StartsWith(start, comparison) ? text[start.Length..] : text;

    private void Add(TiffIfd directory)
    {
        // Fujifilm's files hold their one directory behind an entry of their own.
        const ushort FujifilmIfd = 61440;
        _directories.Add(directory);
        foreach (ushort tag in (ReadOnlySpan<ushort>)[SubIfds, Exif, FujifilmIfd])
        {
            foreach (ulong offset in Values(directory, tag))
            {
                if (offset is 0 or > long.MaxValue)
                    continue;
                TryAdd((long)offset);
            }
        }
    }

    // Null when the directory is damaged or one read before.
    private TiffIfd? TryAdd(long offset)
    {
        if (!_seen.Add(offset))
            return null;
        if (_seen.Count > MaxDirectories)
            throw new ImageLimitExceededException($"The camera raw file has more than {MaxDirectories} directories.");

        TiffIfd directory;
        try
        {
            directory = Reader.ReadIfd(offset);
        }
        catch (FileFormatException)
        {
            return null;
        }

        Add(directory);
        return directory;
    }

    private (string Make, string Model) ReadName()
    {
        const ushort Model = 272;
        const ushort LeafParts = 34303;
        string model = FirstText(Model);
        return _directories.Exists(directory => directory.Find(LeafData) is not null || directory.Find(LeafParts) is not null)
            ? Name("Leaf", model)
            : Name(FirstText(MakeTag), model);
    }

    // The next directory may hold a sound name where one is damaged.
    private string FirstText(ushort tag)
    {
        foreach (TiffIfd directory in _directories)
        {
            if (Text(directory, tag) is { Length: not 0 } text)
                return text;
        }

        return "";
    }

    // Empty when there is none, or none to read.
    private string Text(TiffIfd directory, ushort tag)
    {
        const ushort Ascii = 2;
        if (directory.Find(tag) is not { Type: Ascii } entry)
            return "";

        try
        {
            Span<byte> buffer = stackalloc byte[LongestText];
            ReadOnlySpan<byte> bytes = buffer[..Reader.ReadBytes(entry, buffer)];
            int end = bytes.IndexOfAny((byte)0, (byte)'\n');
            return Encoding.UTF8.GetString(end < 0 ? bytes : bytes[..end]).Trim();
        }
        catch (MalformedFileException)
        {
            return "";
        }
    }

    // Three samples a pixel in none of the makers' own compressions, or 8 bits: dcraw's sign of a developed picture. Its
    // exceptions for 8 bits are these two makers, and Sony's compression whose directories say 8. Three samples of a Leaf are
    // three shots, which its reader refuses by name.
    private bool IsFinished(PictureForm form)
    {
        const long SonyBlocks = 32767;
        const long FirstMakers = 32768;
        const long LastMakers = FirstMakers + 15;
        bool isMakers = form.Compression is 6 or 7 or 99 or 34713 or 65000 or (>= FirstMakers and <= LastMakers);
        return (form.Samples == 3 && !isMakers && Make != "Leaf")
            || (form.Bits == 8 && form.Compression != SonyBlocks && Make is not ("Kodak" or "Phase One"));
    }

    private bool IsWrittenByConverter(TiffIfd directory)
    {
        const ushort Software = 305;
        string software = Text(directory, Software);
        return software == "Digital Photo Professional"
            || Array.Exists(s_converters, name => software.StartsWith(name, StringComparison.Ordinal));
    }

    private long First(Func<TiffIfd, long> read)
    {
        foreach (TiffIfd directory in _directories)
        {
            if (read(directory) is not 0 and var value)
                return value;
        }

        return 0;
    }

    // The first value of an entry, or 0 when there is none to read.
    private long Number(TiffIfd directory, ushort tag)
    {
        if (directory.Find(tag) is not { Count: > 0 } entry)
            return 0;

        try
        {
            Span<ulong> value = stackalloc ulong[1];
            Reader.ReadUInt64s(entry, value);
            return (long)Math.Min(value[0], long.MaxValue);
        }
        catch (MalformedFileException)
        {
            return 0;
        }
    }

    private RawPreview? PreviewOf(TiffIfd directory)
    {
        const ushort StripOffsets = 273;
        const ushort JpegTables = 347;
        (long offset, long length) = (Number(directory, 513), Number(directory, 514));
        if (offset == 0)
        {
            bool isStream =
                Number(directory, 259) is 6 or 7 or 34892
                && directory.Find(StripOffsets) is { Count: 1 }
                && directory.Find(JpegTables) is null;
            (offset, length) = isStream ? (Number(directory, StripOffsets), Number(directory, 279)) : (0, 0);
        }

        long most = _source.Length - _offset;
        if (offset <= 0 || length <= 0 || offset > most || length > most - offset)
            return null;

        return new RawPreview(
            RawPreviewKind.Jpeg,
            _offset + offset,
            length,
            Side(Number(directory, 256)),
            Side(Number(directory, 257)),
            Orientation
        );

        static int Side(long size) => size is > 0 and <= ushort.MaxValue ? (int)size : 0;
    }

    // What dcraw keeps of a directory to choose the picture's.
    private readonly record struct PictureForm(long Width, long Height, long Bits, long Compression, long Samples)
    {
        private const ushort PanasonicMagic = 0x55;

        public static PictureForm Read(VendorTiff tiff, TiffIfd directory)
        {
            // An RW2 states its sensor's size with numbers of its own, and Fujifilm's directory everything.
            bool isPanasonic = tiff.Reader.Magic == PanasonicMagic;
            long width = Either(256, isPanasonic ? (ushort)2 : (ushort)61441);
            long height = Either(257, isPanasonic ? (ushort)3 : (ushort)61442);
            long bits = Either(258, 61443);
            long samples = Either(277, 0);
            if (samples == 0)
                samples = directory.Find(258)?.Count is > 0 and <= 7 and var depths ? (long)depths : 0;
            long compression = Either(259, 0);
            if (bits == 0 && Either(273, 513) is > 0 and var offset && offset < tiff._source.Length - tiff._offset)
            {
                offset += tiff._offset;
                if (JpegFrame.Read(tiff._source, offset, tiff._source.Length - offset) is { } frame)
                    return new PictureForm(frame.Width, frame.Height, frame.Bits, 6, frame.Samples);
            }

            return new PictureForm(width, height, bits, compression, samples);

            long Either(ushort tag, ushort other) =>
                tiff.Number(directory, tag) is not 0 and var value ? value : tiff.Number(directory, other);
        }
    }
}
