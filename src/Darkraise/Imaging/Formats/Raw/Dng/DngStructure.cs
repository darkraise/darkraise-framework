using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw.Compression;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.Dng;

/// <summary>What a DNG says of its raw picture, without the samples and the lists of its strips or tiles.</summary>
/// <param name="Directory">The raw picture's directory.</param>
/// <param name="Version">The file's DNGVersion.</param>
/// <param name="Picture">Its size and samples.</param>
/// <param name="Facts">The facts, without the corrections of the three lists.</param>
/// <param name="StoredOpcodes">OpcodeList1 as stored, or empty.</param>
/// <param name="LinearOpcodes">OpcodeList2 as stored, or empty.</param>
/// <param name="PictureOpcodes">OpcodeList3 as stored, or empty.</param>
internal sealed record DngStructure(
    DngDirectory Directory,
    uint Version,
    DngPicture Picture,
    RawFrameFacts Facts,
    byte[] StoredOpcodes,
    byte[] LinearOpcodes,
    byte[] PictureOpcodes
)
{
    /// <exception cref="UnsupportedFormatException">The file asks for something the decoder does not do.</exception>
    /// <exception cref="MalformedFileException">The file is cut short or contradicts itself.</exception>
    /// <exception cref="ImageLimitExceededException">A declared size passes a limit.</exception>
    public static DngStructure Read(IByteSource source, RawDecodeContext context)
    {
        DngFile file = DngFile.Open(source, context);
        DngDirectory raw = file.FindRaw();
        DngPicture picture = DngPicture.Read(raw, context.Limits);
        byte[] stored = raw.Bytes(DngTags.OpcodeList1);
        if (DngTrims.Count(stored) > 0 && (picture.IsFloat || picture.Bits > 16))
        {
            throw new UnsupportedFormatException(
                $"An OpcodeList1 on {(picture.IsFloat ? "floating-point" : $"{picture.Bits}-bit")} samples is not supported."
            );
        }

        return new DngStructure(
            raw,
            file.Version,
            picture,
            DngFacts.Read(file, raw, picture),
            stored,
            raw.Bytes(DngTags.OpcodeList2),
            raw.Bytes(DngTags.OpcodeList3)
        );
    }

    /// <summary>
    /// How the samples are stored. Its lists can take several times the bytes that the file gives to them, so only a decode of
    /// the samples asks for it.
    /// </summary>
    public RawSegmentLayout ReadLayout(DecodeLimits limits) => DngLayout.Read(Directory, Picture, Version, limits);
}
