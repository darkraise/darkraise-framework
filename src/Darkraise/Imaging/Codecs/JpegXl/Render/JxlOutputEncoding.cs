// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/dec_xyb.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Color;

namespace Darkraise.Imaging.Codecs.JpegXl.Render;

// OutputEncodingInfo after SetFromMetadata: the encoding an XYB image is delivered in
// (JxlImageMetadata.OutputEncoding), the opsin inverse matrix to its primaries (SetColorEncoding, scaled by
// InitSIMDInverseMatrix), its primaries' luminances and the inverse gamma of a gamma or DCI transfer. The desired
// intensity target is the original's: the codec never tone maps (D4), so libjxl's tone-mapping stage, which runs only
// when they differ, has no work here.
internal sealed class JxlOutputEncoding
{
    // kSRGBLuminances.
    private static readonly float[] SrgbLuminances = [0.2126f, 0.7152f, 0.0722f];

    private JxlOutputEncoding(JxlColorEncoding color, float intensityTarget, float[] inverseMatrix, float[] luminances)
    {
        Color = color;
        IntensityTarget = intensityTarget;
        InverseMatrix = inverseMatrix;
        Luminances = luminances;
        InverseGamma = color.Transfer switch
        {
            JxlTransfer.Gamma => (float)color.GammaValue,
            JxlTransfer.Dci => 1.0f / 2.6f,
            _ => 1.0f,
        };
    }

    public JxlColorEncoding Color { get; }

    public float IntensityTarget { get; }

    // Row-major, scaled from absolute luminance back to the original intensity target.
    public float[] InverseMatrix { get; }

    public float[] Luminances { get; }

    public float InverseGamma { get; }

    // Whether an XYB image can be delivered in this encoding: RGB or gray, whatever its primaries, white point and
    // enumerated transfer (CanOutputToColorEncoding has already sent an ICC profile or an unknown transfer to linear
    // sRGB).
    public static bool CanDeliver(JxlColorEncoding output) => output.ColorSpace is JxlColorSpace.Rgb or JxlColorSpace.Gray;

    public static JxlOutputEncoding Create(JxlCodecMetadata codec)
    {
        var c = codec.Image.OutputEncoding;
        float[] inverse = [.. codec.Transform.InverseMatrix];
        float[] luminances = SrgbLuminances;
        bool gray = c.ColorSpace == JxlColorSpace.Gray;
        if ((c.Primaries != JxlPrimaries.Srgb || c.WhitePoint != JxlWhitePoint.D65) && !gray)
        {
            var srgb = JxlColorEncoding.Srgb;
            var (sr, sg, sb) = srgb.PrimariesXy;
            var (swx, swy) = srgb.WhitePointXy;
            var (r, g, b) = c.PrimariesXy;
            var (wx, wy) = c.WhitePointXy;
            if (
                !JxlIccProfiles.PrimariesToXyzD50(
                    (float)sr.X,
                    (float)sr.Y,
                    (float)sg.X,
                    (float)sg.Y,
                    (float)sb.X,
                    (float)sb.Y,
                    (float)swx,
                    (float)swy,
                    out float[] srgbToXyzD50
                )
                || !JxlIccProfiles.PrimariesToXyz(
                    (float)r.X,
                    (float)r.Y,
                    (float)g.X,
                    (float)g.Y,
                    (float)b.X,
                    (float)b.Y,
                    (float)wx,
                    (float)wy,
                    out float[] originalToXyz
                )
                || !JxlIccProfiles.AdaptToXyzD50((float)wx, (float)wy, out float[] adaptToD50)
            )
            {
                throw new MalformedFileException("A JPEG XL image's primaries or white point have no XYZ matrix.");
            }

            luminances = [originalToXyz[3], originalToXyz[4], originalToXyz[5]];
            float[] xyzD50ToOriginal = JxlMatrix.Mul3x3Matrix(adaptToD50, originalToXyz);
            if (!JxlMatrix.Inv3x3Matrix(xyzD50ToOriginal))
            {
                throw new MalformedFileException("A JPEG XL image's primaries give a singular XYZ matrix.");
            }

            float[] srgbToOriginal = JxlMatrix.Mul3x3Matrix(xyzD50ToOriginal, srgbToXyzD50);
            inverse = JxlMatrix.Mul3x3Matrix(srgbToOriginal, inverse);
        }

        if (gray)
        {
            float[] l = luminances;
            inverse = JxlMatrix.Mul3x3Matrix([l[0], l[1], l[2], l[0], l[1], l[2], l[0], l[1], l[2]], inverse);
        }

        float intensityTarget = codec.Image.ToneMapping.IntensityTarget;
        float scale = 255.0f / intensityTarget;
        return new JxlOutputEncoding(c, intensityTarget, [.. inverse.Select(entry => entry * scale)], luminances);
    }
}
