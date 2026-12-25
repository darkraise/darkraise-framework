using Darkraise.Imaging.Formats.Raw.Dng;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw;

/// <summary>The camera raw formats this build reads: a maker's format is one reader in this list.</summary>
internal static class RawFormats
{
    private static readonly IRawFormatReader[] s_readers = [new DngReader()];

    /// <summary>The reader of a kind, or null when it has none.</summary>
    public static IRawFormatReader? Find(RawFileKind kind) => Array.Find(s_readers, reader => reader.Kinds.Contains(kind));

    /// <summary>The reader of a file that its owner calls a camera raw.</summary>
    /// <exception cref="UnsupportedFormatException">The file is no camera raw, or of a kind without a reader.</exception>
    public static IRawFormatReader Resolve(IByteSource source)
    {
        RawFileKind kind = RawSniffer.IdentifyRaw(source);
        if (kind == RawFileKind.None)
            throw new UnsupportedFormatException("The file is not a camera raw file of a known format.");
        return Find(kind) ?? throw new UnsupportedFormatException(NoReader(kind));
    }

    /// <summary>
    /// Why a file of a known camera raw format cannot be decoded, or null when its format has a reader or is not known. Reads
    /// what <see cref="RawSniffer"/> reads.
    /// </summary>
    public static string? MissingReader(IByteSource source)
    {
        RawFileKind kind = RawSniffer.IdentifyRaw(source);
        return kind == RawFileKind.None || Find(kind) is not null ? null : NoReader(kind);
    }

    private static string NoReader(RawFileKind kind) => $"The file is {Name(kind)}, a camera raw format with no decoder.";

    private static string Name(RawFileKind kind) =>
        kind switch
        {
            RawFileKind.Dng => "a DNG",
            RawFileKind.CanonCr2 => "a Canon CR2",
            RawFileKind.CanonCr3 => "a Canon CR3",
            RawFileKind.CanonCrw => "a Canon CRW",
            RawFileKind.NikonNef => "a Nikon NEF",
            RawFileKind.SonyArw => "a Sony ARW",
            RawFileKind.FujifilmRaf => "a Fujifilm RAF",
            RawFileKind.OlympusOrf => "an Olympus ORF",
            RawFileKind.PanasonicRw2 => "a Panasonic RW2",
            RawFileKind.PentaxPef => "a Pentax PEF",
            RawFileKind.SamsungSrw => "a Samsung SRW",
            RawFileKind.PhaseOneIiq => "a Phase One IIQ",
            RawFileKind.HasselbladFff => "a Hasselblad 3FR or FFF",
            RawFileKind.MinoltaMrw => "a Minolta MRW",
            RawFileKind.SigmaX3f => "a Sigma X3F",
            RawFileKind.KodakRaw => "a Kodak KDC or DCR",
            RawFileKind.LeafMos => "a Leaf MOS",
            RawFileKind.EpsonErf => "an Epson ERF",
            _ => "a camera's own TIFF",
        };
}
