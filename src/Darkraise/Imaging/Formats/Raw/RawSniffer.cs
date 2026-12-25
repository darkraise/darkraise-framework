using System.Collections.Frozen;
using Darkraise.IO;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Formats.Raw;

/// <summary>Names a camera raw file by its content.</summary>
internal static class RawSniffer
{
    private const int HeaderLength = 32;
    private const ushort TagMake = 0x010F;
    private const ushort TagDngVersion = 0xC612;
    private const ushort TagLeafParts = 0x85FF;
    private const ushort TagLeafData = 0x8606;

    // One directory and a camera's name are read; a hostile file gets nothing larger.
    private static readonly ContainerLimits s_limits = new(1, 1, 1 << 22, 1 << 22);

    // Extensions whose files are a camera's sensor data in TIFF's own structure. They are what separates a raw from a
    // genuine TIFF for every maker but Adobe, whose DNG says so in its own bytes.
    private static readonly FrozenSet<string> s_extensions = FrozenSet.Create(
        StringComparer.OrdinalIgnoreCase,
        ".3fr",
        ".arw",
        ".cr2",
        ".cr3",
        ".crw",
        ".dcr",
        ".dng",
        ".erf",
        ".fff",
        ".gpr",
        ".iiq",
        ".kdc",
        ".mef",
        ".mos",
        ".mrw",
        ".nef",
        ".nrw",
        ".orf",
        ".ori",
        ".pef",
        ".raf",
        ".raw",
        ".rw2",
        ".rwl",
        ".sr2",
        ".srf",
        ".srw",
        ".x3f"
    );

    // A name is looked for anywhere in the file's: "SEIKO EPSON CORP.", "EASTMAN KODAK COMPANY".
    private static readonly (string Make, RawFileKind Kind)[] s_makers =
    [
        ("NIKON", RawFileKind.NikonNef),
        ("SONY", RawFileKind.SonyArw),
        ("PENTAX", RawFileKind.PentaxPef),
        ("RICOH", RawFileKind.PentaxPef),
        ("SAMSUNG", RawFileKind.SamsungSrw),
        ("OLYMPUS", RawFileKind.OlympusOrf),
        ("OM Digital", RawFileKind.OlympusOrf),
        ("Panasonic", RawFileKind.PanasonicRw2),
        ("LEICA", RawFileKind.PanasonicRw2),
        ("Hasselblad", RawFileKind.HasselbladFff),
        ("Phase One", RawFileKind.PhaseOneIiq),
        ("KODAK", RawFileKind.KodakRaw),
        ("Leaf", RawFileKind.LeafMos),
        ("EPSON", RawFileKind.EpsonErf),
    ];

    /// <summary>
    /// The kind of the file, or <see cref="RawFileKind.None"/>. Reads the header and at most one TIFF directory; never throws
    /// for a damaged file. <paramref name="extension"/> (with its dot, any case, or null) decides only between a plain TIFF
    /// and a raw one that has no signature of its own.
    /// </summary>
    public static RawFileKind Identify(IByteSource source, string? extension) =>
        Identify(source, isRawTiff: extension is not null && s_extensions.Contains(extension));

    /// <summary>
    /// The same for a file that its owner calls a camera raw, whatever its name: a TIFF with a camera's name in it is one.
    /// </summary>
    public static RawFileKind IdentifyRaw(IByteSource source) => Identify(source, isRawTiff: true);

    private static RawFileKind Identify(IByteSource source, bool isRawTiff)
    {
        Span<byte> buffer = stackalloc byte[HeaderLength];
        ReadOnlySpan<byte> header = buffer[..source.ReadAt(0, buffer)];
        RawFileKind signed = FromSignature(header);
        return signed != RawFileKind.None || !IsTiff(header) ? signed : FromDirectory(source, isRawTiff);
    }

    private static RawFileKind FromSignature(ReadOnlySpan<byte> header)
    {
        if (header.StartsWith("FUJIFILMCCD-RAW"u8))
            return RawFileKind.FujifilmRaf;
        if (header.StartsWith("IIRO"u8) || header.StartsWith("IIRS"u8) || header.StartsWith("MMOR"u8))
            return RawFileKind.OlympusOrf;
        if (header.StartsWith("IIU\0"u8))
            return RawFileKind.PanasonicRw2;
        if (header.StartsWith("FOVb"u8))
            return RawFileKind.SigmaX3f;
        if (header.StartsWith("\0MRM"u8))
            return RawFileKind.MinoltaMrw;
        if (HasAt(header, 4, "ftypcrx "u8))
            return RawFileKind.CanonCr3;
        if (HasAt(header, 6, "HEAPCCDR"u8))
            return RawFileKind.CanonCrw;
        if (header.StartsWith("II*\0"u8) && HasAt(header, 8, "CR\x2"u8))
            return RawFileKind.CanonCr2;

        // The EOS-1D and 1Ds call their files .TIF; four bytes and the place of the sensor's directory follow the header.
        if (header.StartsWith("MM\0*"u8) && HasAt(header, 8, [0xBA, 0xB0, 0xAC, 0xBB]))
            return RawFileKind.CanonCr2;
        return IsPhaseOne(header) ? RawFileKind.PhaseOneIiq : RawFileKind.None;
    }

    private static bool HasAt(ReadOnlySpan<byte> header, int offset, ReadOnlySpan<byte> signature) =>
        header.Length >= offset && header[offset..].StartsWith(signature);

    // Phase One's own directory starts with its byte order, four letters, and the word "Raw" in that order. In a file with a
    // TIFF header it comes a few bytes after it.
    private static bool IsPhaseOne(ReadOnlySpan<byte> header)
    {
        int little = header.IndexOf("IIII"u8);
        int big = header.IndexOf("MMMM"u8);
        return (little >= 0 && HasAt(header, little + 5, "waR"u8)) || (big >= 0 && HasAt(header, big + 4, "Raw"u8));
    }

    private static bool IsTiff(ReadOnlySpan<byte> header) =>
        header.StartsWith("II*\0"u8)
        || header.StartsWith("MM\0*"u8)
        || header.StartsWith("II+\0"u8)
        || header.StartsWith("MM\0+"u8);

    private static RawFileKind FromDirectory(IByteSource source, bool isRawTiff)
    {
        try
        {
            TiffReader reader = TiffReader.Open(source, 0, s_limits, TiffHeaderRules.Tiff);
            TiffIfd first = reader.ReadIfd(reader.FirstIfdOffset);
            if (first.Find(TagDngVersion) is not null)
                return RawFileKind.Dng;
            if (!isRawTiff)
                return RawFileKind.None;

            // Leaf's files may name no maker.
            if (first.Find(TagLeafData) is not null || first.Find(TagLeafParts) is not null)
                return RawFileKind.LeafMos;
            return first.Find(TagMake) is { } make ? FromMaker(reader, make) : RawFileKind.None;
        }
        catch (FileFormatException)
        {
            return RawFileKind.None;
        }
    }

    private static RawFileKind FromMaker(TiffReader reader, TiffEntry entry)
    {
        const int Ascii = 2;
        if (entry.Type != Ascii)
            return RawFileKind.OtherTiff;

        string make = reader.ReadAscii(entry);
        foreach ((string start, RawFileKind kind) in s_makers)
        {
            if (make.Contains(start, StringComparison.OrdinalIgnoreCase))
                return kind;
        }

        return RawFileKind.OtherTiff;
    }
}
