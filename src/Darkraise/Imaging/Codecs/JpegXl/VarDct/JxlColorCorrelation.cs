// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/chroma_from_luma.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.JpegXl.Bitstream;

namespace Darkraise.Imaging.Codecs.JpegXl.VarDct;

// ColorCorrelation: chroma from luma, the ratios of X and B to Y per 64 x 64 tile (the factors of the maps) and for the
// DC. The decoder's map is created for XYB, so the base B correlation is kYToBRatio whatever the colour transform.
internal sealed class JxlColorCorrelation
{
    public const int TileDimInBlocks = 8;
    public const int CflFixedPointPrecision = 11;
    private const uint DefaultColorFactor = 84;

    private uint _colorFactor = DefaultColorFactor;
    private float _colorScale = 1.0f / DefaultColorFactor;
    private float _baseX;
    private float _baseB = 1.0f;

    // dc_factors_: the X and B ratios of the DC (index 1 unused).
    public float[] DcFactors { get; } = new float[3];

    // IsJPEGCompatible: no base correlation, no DC correlation and the default colour factor, as a recompressed JPEG
    // signals.
    public bool IsJpegCompatible { get; private set; }

    // RatioJPEG: a map factor as the fixed-point ratio a recompressed JPEG's chroma takes from its luma.
    public static int RatioJpeg(int factor) => factor * (1 << CflFixedPointPrecision) / (int)DefaultColorFactor;

    public float YToXRatio(int factor) => _baseX + (factor * _colorScale);

    public float YToBRatio(int factor) => _baseB + (factor * _colorScale);

    // ColorCorrelation::DecodeDC.
    public static JxlColorCorrelation Read(JxlBitReader reader)
    {
        var result = new JxlColorCorrelation();
        int ytoxDc = 0;
        int ytobDc = 0;
        if (!reader.ReadBool())
        {
            uint factor = reader.ReadU32(
                JxlU32.Val(DefaultColorFactor),
                JxlU32.Val(256),
                JxlU32.BitsOffset(8, 2),
                JxlU32.BitsOffset(16, 258)
            );
            result._colorFactor = factor;
            result._colorScale = 1.0f / factor;
            var fields = JxlFields.Reading(reader);
            result._baseX = fields.F16(0);
            if (MathF.Abs(result._baseX) > 4.0f)
            {
                throw new MalformedFileException("A JPEG XL base X correlation is out of range.");
            }

            result._baseB = fields.F16(0);
            if (MathF.Abs(result._baseB) > 4.0f)
            {
                throw new MalformedFileException("A JPEG XL base B correlation is out of range.");
            }

            ytoxDc = (int)reader.ReadBits(8) + sbyte.MinValue;
            ytobDc = (int)reader.ReadBits(8) + sbyte.MinValue;
        }

        result.IsJpegCompatible =
            result._baseX == 0 && result._baseB == 0 && ytoxDc == 0 && ytobDc == 0 && result._colorFactor == DefaultColorFactor;
        result.DcFactors[0] = result.YToXRatio(ytoxDc);
        result.DcFactors[2] = result.YToBRatio(ytobDc);
        return result;
    }
}
