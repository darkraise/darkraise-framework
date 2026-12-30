// Origin: https://download.osgeo.org/libtiff/tiff-4.7.1.tar.gz (libtiff/tif_color.c)
// Version: libtiff 4.7.1, ported to C#.
// Licence: LibTIFF licence (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.Tiff;

// libtiff's YCbCr to RGB conversion of 8-bit samples, TIFFYCbCrToRGBInit and TIFFYCbCrtoRGB: the TIFF 6.0 equations
// in 16-bit fixed point over tables indexed by the stored values, built from a page's YCbCrCoefficients and
// ReferenceBlackWhite. The float steps are single precision and in libtiff's order, so the tables are libtiff's own.
internal sealed class TiffYCbCr
{
    private const int Shift = 16;
    private const int OneHalf = 1 << (Shift - 1);

    private readonly int[] _crR = new int[256];
    private readonly int[] _cbB = new int[256];
    private readonly int[] _crG = new int[256];
    private readonly int[] _cbG = new int[256];
    private readonly int[] _y = new int[256];

    // luma and referenceBlackWhite are valid as Validate checks them.
    public TiffYCbCr(ReadOnlySpan<float> luma, ReadOnlySpan<float> referenceBlackWhite)
    {
        float lumaRed = luma[0];
        float lumaGreen = luma[1];
        float lumaBlue = luma[2];
        float f1 = 2 - (2 * lumaRed);
        int d1 = Fix(Clamp(f1, 0f, 2f));
        float f2 = lumaRed * f1 / lumaGreen;
        int d2 = -Fix(Clamp(f2, 0f, 2f));
        float f3 = 2 - (2 * lumaBlue);
        int d3 = Fix(Clamp(f3, 0f, 2f));
        float f4 = lumaBlue * f3 / lumaGreen;
        int d4 = -Fix(Clamp(f4, 0f, 2f));

        // i is the stored value, x the same value centred on 0; Cb and Cr come from the range ReferenceBlackWhite
        // gives them.
        for (int i = 0, x = -128; i < 256; i++, x++)
        {
            int cr = (int)ClampW(
                Code2V(x, referenceBlackWhite[4] - 128f, referenceBlackWhite[5] - 128f, 127),
                -128f * 32,
                128f * 32
            );
            int cb = (int)ClampW(
                Code2V(x, referenceBlackWhite[2] - 128f, referenceBlackWhite[3] - 128f, 127),
                -128f * 32,
                128f * 32
            );
            _crR[i] = ((d1 * cr) + OneHalf) >> Shift;
            _cbB[i] = ((d3 * cb) + OneHalf) >> Shift;
            _crG[i] = d2 * cr;
            _cbG[i] = (d4 * cb) + OneHalf;
            _y[i] = (int)ClampW(Code2V(x + 128, referenceBlackWhite[0], referenceBlackWhite[1], 255), -128f * 32, 128f * 32);
        }
    }

    // initYCbCrConversion's checks (tif_getimage.c): coefficients that are not NaN with a green one other than 0, and
    // ReferenceBlackWhite values that the integer steps can hold. Returns the fault, or null.
    public static string? Validate(ReadOnlySpan<float> luma, ReadOnlySpan<float> referenceBlackWhite)
    {
        if (float.IsNaN(luma[0]) || float.IsNaN(luma[1]) || luma[1] == 0f || float.IsNaN(luma[2]))
        {
            return $"YCbCrCoefficients {luma[0]}, {luma[1]}, {luma[2]} are invalid";
        }

        foreach (float value in referenceBlackWhite)
        {
            if (!(value > (float)(-0x7FFFFFFF + 128) && value < (float)0x7FFFFFFF))
            {
                return $"ReferenceBlackWhite holds {value}, which is invalid";
            }
        }

        return null;
    }

    public void ToRgb(int y, int cb, int cr, Span<byte> rgb)
    {
        int luma = _y[y];
        rgb[0] = Byte(luma + _crR[cr]);
        rgb[1] = Byte(luma + ((_cbG[cb] + _crG[cr]) >> Shift));
        rgb[2] = Byte(luma + _cbB[cb]);
    }

    private static byte Byte(int value) => (byte)Math.Clamp(value, 0, 255);

    // FIX: the float scaled by 2^16 in single precision, then rounded in double, as C promotes it for the 0.5.
    private static int Fix(float value) => (int)((double)(value * 65536f) + 0.5);

    // CLAMP, written so that NaN gives the minimum.
    private static float Clamp(float value, float min, float max) =>
        !(value >= min) ? min
        : value > max ? max
        : value;

    private static float ClampW(float value, float min, float max) =>
        value < min ? min
        : value > max ? max
        : value;

    // Code2V: the code's distance from the reference black, as an integer, scaled to the range in single precision.
    private static float Code2V(int code, float black, float white, int range)
    {
        float span = white - black;
        return (code - (int)black) * (float)range / (span != 0 ? span : 1f);
    }
}
