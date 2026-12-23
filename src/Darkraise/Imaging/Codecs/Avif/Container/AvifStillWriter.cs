// Origin: https://github.com/AOMediaCodec/libavif/blob/v1.4.2/src/write.c
// Version: libavif 1.4.2, ported to C#.
// Licence: BSD 2-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Heif;
using Darkraise.Imaging.Codecs.Heif.Writing;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Codecs.Avif.Container;

// One coded AV1 image item: its OBUs (the sample), its av1C property payload as written (libavif writes the 4-byte
// record without configOBUs), its size, and the bit depth and channel count its pixi property states.
internal sealed record AvifItem(byte[] Av1Data, byte[] Av1C, SizeI Size, int Depth, int Channels);

// The AVIF half of the still writer: AV1's item type, configuration property and alpha type, and AVIF's brands.
internal static class AvifStillWriter
{
    internal static void Write(
        Stream output,
        AvifItem colour,
        AvifItem? alpha,
        byte[]? exif,
        byte[]? xmp,
        byte[]? icc,
        HeifColourBox nclx,
        int orientation = 1
    ) => HeifStillWriter.Write(output, Still(colour, alpha, exif, xmp, icc, nclx, orientation));

    internal static HeifStill Still(
        AvifItem colour,
        AvifItem? alpha,
        byte[]? exif,
        byte[]? xmp,
        byte[]? icc,
        HeifColourBox nclx,
        int orientation,
        bool sequence = false
    )
    {
        ArgumentNullException.ThrowIfNull(colour);
        return new HeifStill
        {
            Colour = Image(colour, nameof(colour)),
            Alpha = alpha is null ? null : Image(alpha, nameof(alpha)),
            AlphaUrn = HeifAuxiliaryItem.AlphaUrn,
            Brands = Brands(colour, sequence),
            Nclx = nclx,
            Icc = icc,
            Exif = exif,
            Xmp = xmp,
            Orientation = orientation,
        };
    }

    // A sequence made only of sync samples adds avio, then avis, msf1 and iso8.
    private static string[] Brands(AvifItem colour, bool sequence)
    {
        List<string> brands = sequence ? ["avis", "avif", "avio", "avis", "msf1", "iso8"] : ["avif", "avif"];
        brands.Add("mif1");
        brands.Add("miaf");
        // libavif decides the AVIF baseline and advanced profile brands from the image's depth and YUV format alone.
        if (colour.Depth is 8 or 10)
        {
            byte layout = colour.Av1C[2];
            bool monochrome = (layout & 0x10) != 0;
            bool subsampledX = (layout & 0x08) != 0;
            bool subsampledY = (layout & 0x04) != 0;
            if (!monochrome && subsampledX && subsampledY)
                brands.Add("MA1B");
            else if (!monochrome && !subsampledX && !subsampledY)
                brands.Add("MA1A");
        }
        return [.. brands];
    }

    private static HeifCodedImage Image(AvifItem item, string paramName)
    {
        ArgumentNullException.ThrowIfNull(item.Av1Data, paramName);
        ArgumentNullException.ThrowIfNull(item.Av1C, paramName);
        if (item.Av1C.Length < 4)
            throw new ArgumentException("The av1C record is shorter than its 4 fixed bytes.", paramName);
        return new HeifCodedImage("av01", "av1C", item.Av1C, [item.Av1Data], 1, item.Size, item.Size, item.Depth, item.Channels);
    }
}
