// Origin: https://github.com/Kalpanika/x3f (src/x3f_io.c, src/x3f_meta.c)
// Version: commit e8b48cac0de92c1f0e694ac87a9e0fc31d65cbe3, ported to C#.
// Licence: BSD 3-clause, Copyright 2015 Roland Karlsson, Erik Karlsson and Mark Roden (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using System.Text;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.Sigma;

/// <summary>A section of an X3F file.</summary>
/// <param name="Identifier">Its four letters, the first one lowest.</param>
/// <param name="Offset">Its first byte, inside the file.</param>
/// <param name="Length">Its bytes, inside the file, header included.</param>
/// <param name="Fields">The five numbers after its version.</param>
internal sealed record X3fSection(uint Identifier, long Offset, long Length, uint[] Fields)
{
    /// <summary>The bytes before the data of an image and of the camera's settings.</summary>
    public const int HeaderBytes = 28;

    /// <summary>The first byte after the header.</summary>
    public long DataOffset => Offset + HeaderBytes;

    /// <summary>The bytes after the header.</summary>
    public long DataLength => Math.Max(Length - HeaderBytes, 0);

    /// <summary>The kind of an image: its type times 65,536 plus its format.</summary>
    public uint Form => unchecked((Fields[0] << 16) + Fields[1]);

    /// <summary>Whether this is the sensor's picture, in whatever format.</summary>
    public bool IsRaw => Identifier == X3fDirectory.Image && Fields[0] is 1 or 3;
}

/// <summary>The header, the sections and the camera's name of a Sigma X3F file, whose directory lies at its end.</summary>
internal sealed class X3fDirectory
{
    /// <summary>SECi, an image.</summary>
    public const uint Image = 0x6943_4553;

    /// <summary>SECc, the camera's settings.</summary>
    public const uint Settings = 0x6343_4553;

    private const uint Properties = 0x7043_4553;
    private const uint Directory = 0x6443_4553;

    private const int MaxSections = 64;
    private const int LongestText = 64;

    // Files of version 4 have another header, whose meaning nobody has published.
    private const uint Version21 = 0x2_0001;
    private const uint Version40 = 0x4_0000;

    private readonly IByteSource _source;
    private readonly RawDecodeContext _context;

    private X3fDirectory(IByteSource source, RawDecodeContext context, IReadOnlyList<X3fSection> sections)
    {
        _source = source;
        _context = context;
        Sections = sections;
    }

    /// <summary>The sections in the order of the directory.</summary>
    public IReadOnlyList<X3fSection> Sections { get; }

    /// <summary>The name of the as-shot white balance, or empty when the header states none.</summary>
    public string Balance { get; private set; } = "";

    /// <summary>The maker's name, as <see cref="VendorTiff.Name"/> gives it.</summary>
    public string Make { get; private set; } = "";

    /// <summary>The model without the maker's name in front.</summary>
    public string Model { get; private set; } = "";

    /// <summary>The EXIF orientation, 1-8.</summary>
    public int Orientation { get; private set; } = 1;

    /// <summary>Reads the header and the directory.</summary>
    /// <exception cref="MalformedFileException">The file has no directory, or one that names bytes outside the file.</exception>
    /// <exception cref="ImageLimitExceededException">The directory has more than 64 sections.</exception>
    public static X3fDirectory Read(IByteSource source, RawDecodeContext context)
    {
        const int HeaderBytes = 72;
        Span<byte> header = stackalloc byte[HeaderBytes];
        header.Clear();
        if (source.ReadAt(0, header) < sizeof(ulong) || !header.StartsWith("FOVb"u8))
            throw new MalformedFileException("The file does not start with the letters of an X3F file.");

        uint version = U32(header[4..]);
        var directory = new X3fDirectory(source, context, ReadSections(source, context.CancellationToken));
        (string make, string model) = (directory.Property("CAMMANUF"), directory.Property("CAMMODEL"));
        VendorTiff? exif = version >= Version40 || model.Length == 0 ? directory.OpenExif() : null;
        (directory.Make, directory.Model) =
            model.Length == 0 ? (exif?.Make ?? "", exif?.Model ?? "") : VendorTiff.Name(make, model);
        if (version >= Version40)
        {
            directory.Orientation = exif?.Orientation ?? 1;
            return directory;
        }

        if (version >= Version21)
            directory.Balance = Ascii(header[40..]);
        directory.Orientation = U32(header[36..]) switch
        {
            90 => 6,
            180 => 3,
            270 => 8,
            _ => 1,
        };
        return directory;
    }

    /// <summary>The value of a name among the file's properties, or empty.</summary>
    public string Property(string name)
    {
        const int PropertiesHeader = 24;
        const int PairBytes = 8;
        const int MostPairs = 1024;
        if (Sections.FirstOrDefault(section => section.Identifier == Properties) is not { } list)
            return "";

        long count = Math.Min(Math.Min(list.Fields[0], MostPairs), (list.Length - PropertiesHeader) / PairBytes);
        long text = list.Offset + PropertiesHeader + list.Fields[0] * (long)PairBytes;
        long end = list.Offset + list.Length;
        Span<byte> pair = stackalloc byte[PairBytes];
        for (long i = 0; i < count; i++)
        {
            if (_source.ReadAt(list.Offset + PropertiesHeader + i * PairBytes, pair) < PairBytes)
                break;
            if (Utf16(text + U32(pair) * 2L, end) == name)
                return Utf16(text + U32(pair[4..]) * 2L, end);
        }

        return "";
    }

    /// <summary>The JPEG previews, and those whose rows of colours follow each other without a gap.</summary>
    public IReadOnlyList<RawPreview> Previews()
    {
        const uint Rows = 0x2_0003;
        var previews = new List<RawPreview>();
        foreach (X3fSection section in Sections)
        {
            if (section.Identifier != Image || section.IsRaw)
                continue;
            if (IsJpeg(section))
            {
                if (VendorPreviews.Find(_source, section.DataOffset, (ulong)section.DataLength, Orientation) is { } found)
                    previews.Add(found);
                continue;
            }

            (long width, long height, long stride) = (section.Fields[2], section.Fields[3], section.Fields[4]);
            if (
                section.Form == Rows
                && width is > 0 and <= ushort.MaxValue
                && height is > 0 and <= ushort.MaxValue
                && stride == width * 3
                && stride * height <= section.DataLength
            )
            {
                previews.Add(
                    new RawPreview(RawPreviewKind.Rgb8, section.DataOffset, stride * height, (int)width, (int)height, Orientation)
                );
            }
        }

        return previews;
    }

    /// <summary>A little-endian number of 32 bits.</summary>
    public static uint U32(ReadOnlySpan<byte> bytes) => BinaryPrimitives.ReadUInt32LittleEndian(bytes);

    /// <summary>The letters up to a zero byte or the end.</summary>
    public static string Ascii(ReadOnlySpan<byte> bytes)
    {
        bytes = bytes[..Math.Min(bytes.Length, LongestText)];
        int end = bytes.IndexOf((byte)0);
        return Encoding.Latin1.GetString(end < 0 ? bytes : bytes[..end]);
    }

    private static X3fSection[] ReadSections(IByteSource source, CancellationToken cancellationToken)
    {
        const int EntryBytes = 12;
        Span<byte> head = stackalloc byte[X3fSection.HeaderBytes];
        Span<byte> place = head[..sizeof(uint)];
        long offset = source.ReadAt(source.Length - place.Length, place) == place.Length ? U32(place) : 0;
        if (source.ReadAt(offset, head[..EntryBytes]) < EntryBytes || U32(head) != Directory)
            throw new MalformedFileException("The X3F file has no directory at its end.");

        uint count = U32(head[8..]);
        if (count > MaxSections)
            throw new ImageLimitExceededException($"The X3F file has {count} sections; the most is {MaxSections}.");

        var sections = new X3fSection[count];
        for (int i = 0; i < sections.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (source.ReadAt(offset + EntryBytes + (long)i * EntryBytes, head[..EntryBytes]) < EntryBytes)
                throw new MalformedFileException("The X3F file ends inside its directory.");

            (uint start, uint length) = (U32(head), U32(head[4..]));
            Span<byte> header = head[..(int)Math.Min(length, head.Length)];
            head.Clear();
            if (start + (long)length > source.Length || source.ReadAt(start, header) < header.Length)
            {
                throw new MalformedFileException(
                    $"A section of {length} bytes at {start} is not in the X3F file of {source.Length} bytes."
                );
            }

            uint[] fields = new uint[(head.Length - sizeof(ulong)) / sizeof(uint)];
            for (int field = 0; field < fields.Length; field++)
                fields[field] = U32(head[(sizeof(ulong) + field * sizeof(uint))..]);
            sections[i] = new X3fSection(U32(head), start, length, fields);
        }

        return sections;
    }

    private string Utf16(long offset, long end)
    {
        Span<byte> bytes = stackalloc byte[LongestText * sizeof(char)];
        bytes = bytes[..(int)Math.Clamp(end - offset, 0, bytes.Length)];
        bytes = bytes[..(_source.ReadAt(offset, bytes) & ~1)];
        string text = Encoding.Unicode.GetString(bytes);
        int stop = text.IndexOf('\0', StringComparison.Ordinal);
        return stop < 0 ? text : text[..stop];
    }

    // 2/18, and 2/25 of the dp Quattros.
    private static bool IsJpeg(X3fSection section) => section.Form is 0x2_0012 or 0x2_0019;

    // The directory of the first JPEG preview that has one, which states the name of a camera without properties.
    private VendorTiff? OpenExif()
    {
        const int TiffOffset = 12;
        Span<byte> start = stackalloc byte[TiffOffset];
        foreach (X3fSection section in Sections)
        {
            if (section.Identifier != Image || !IsJpeg(section) || _source.ReadAt(section.DataOffset, start) < start.Length)
                continue;
            if (!start.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF, 0xE1]) || !start[6..].SequenceEqual("Exif\0\0"u8))
                continue;

            try
            {
                return VendorTiff.Open(_source, section.DataOffset + TiffOffset, _context);
            }
            catch (FileFormatException)
            {
                // The sensor's picture does not need it.
            }
        }

        return null;
    }
}
