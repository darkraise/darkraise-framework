using System.Buffers.Binary;
using System.Text;

namespace Darkraise.Imaging.Tests.Codecs.Pnm;

// Builds PNM, PAM and PFM files byte by byte: the header (and a plain form's numbers) as text, then the raster's
// bytes as given.
internal static class PnmFiles
{
    internal static byte[] Text(string text) => Encoding.Latin1.GetBytes(text);

    internal static byte[] File(string text, params byte[] raster) => [.. Text(text), .. raster];

    // A PAM with its header lines in the usual order; an empty tuple type writes no TUPLTYPE line.
    internal static byte[] Pam(int width, int height, int depth, int maxval, string tupleType, params byte[] raster) =>
        File(
            $"P7\nWIDTH {width}\nHEIGHT {height}\nDEPTH {depth}\nMAXVAL {maxval}\n"
                + (tupleType.Length == 0 ? "" : $"TUPLTYPE {tupleType}\n")
                + "ENDHDR\n",
            raster
        );

    // A PFM: PF holds three floats a pixel, Pf one. The floats are written in the order given, which is the file's
    // order: the image's bottom row first.
    internal static byte[] Pfm(bool colour, int width, int height, string scale, bool bigEndian, params float[] stored) =>
        File($"P{(colour ? 'F' : 'f')}\n{width} {height}\n{scale}\n", Floats(bigEndian, stored));

    internal static byte[] Floats(bool bigEndian, params float[] values)
    {
        var bytes = new byte[values.Length * 4];
        for (int k = 0; k < values.Length; k++)
        {
            if (bigEndian)
                BinaryPrimitives.WriteSingleBigEndian(bytes.AsSpan(k * 4), values[k]);
            else
                BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(k * 4), values[k]);
        }
        return bytes;
    }

    // Two-byte samples, the most significant byte first.
    internal static byte[] Wide(params int[] samples)
    {
        var bytes = new byte[samples.Length * 2];
        for (int k = 0; k < samples.Length; k++)
            BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(k * 2), (ushort)samples[k]);
        return bytes;
    }
}
