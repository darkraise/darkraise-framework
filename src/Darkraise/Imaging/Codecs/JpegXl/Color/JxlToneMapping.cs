// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/cms/tone_mapping.h
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.JpegXl.Color;

// The scalar tone mappers of libjxl's ICC writer: BT.2408's for PQ, the HLG OOTF, and the gamut map. Every step is
// float arithmetic, as in libjxl; Min, Max and Clamp keep std::min's, std::max's and Clamp1's NaN behaviour.
internal static class JxlToneMapping
{
    // Desaturates an out-of-gamut pixel by mixing in gray of its luminance, then scales its largest component to 1.
    public static void GamutMapScalar(Span<float> rgb, ReadOnlySpan<float> primariesLuminances, float preserveSaturation = 0.1f)
    {
        float luminance =
            (primariesLuminances[0] * rgb[0]) + (primariesLuminances[1] * rgb[1]) + (primariesLuminances[2] * rgb[2]);
        float grayMixSaturation = 0.0f;
        float grayMixLuminance = 0.0f;
        for (int idx = 0; idx < 3; idx++)
        {
            float val = rgb[idx];
            float valMinusGray = val - luminance;
            float invValMinusGray = 1.0f / ((valMinusGray == 0.0f) ? 1.0f : valMinusGray);
            float valOverValMinusGray = val * invValMinusGray;
            grayMixSaturation = (valMinusGray >= 0.0f) ? grayMixSaturation : Max(grayMixSaturation, valOverValMinusGray);
            grayMixLuminance = Max(
                grayMixLuminance,
                (valMinusGray <= 0.0f) ? grayMixSaturation : (valOverValMinusGray - invValMinusGray)
            );
        }
        float grayMix = Clamp((preserveSaturation * (grayMixSaturation - grayMixLuminance)) + grayMixLuminance, 0.0f, 1.0f);
        for (int idx = 0; idx < 3; idx++)
            rgb[idx] = (grayMix * (luminance - rgb[idx])) + rgb[idx];
        float maxClr = Max(Max(Max(1.0f, rgb[0]), rgb[1]), rgb[2]);
        float normalizer = 1.0f / maxClr;
        for (int idx = 0; idx < 3; idx++)
            rgb[idx] *= normalizer;
    }

    internal static float Min(float a, float b) => b < a ? b : a;

    internal static float Max(float a, float b) => a < b ? b : a;

    internal static float Clamp(float val, float low, float hi) =>
        val < low ? low
        : val > hi ? hi
        : val;

    // Rec2408ToneMapperBase: maps luminance from a source range of nits to a target range.
    internal sealed class Rec2408ToneMapper
    {
        private readonly float _sourceMax;
        private readonly float _targetMax;
        private readonly float _redY;
        private readonly float _greenY;
        private readonly float _blueY;
        private readonly float _pqMasteringMin;
        private readonly float _pqMasteringRange;
        private readonly float _invPqMasteringRange;
        private readonly float _minLum;
        private readonly float _maxLum;
        private readonly float _ks;
        private readonly float _invOneMinusKs;
        private readonly float _normalizer;
        private readonly float _invTargetPeak;

        public Rec2408ToneMapper(
            (float Min, float Max) sourceRange,
            (float Min, float Max) targetRange,
            ReadOnlySpan<float> primariesLuminances
        )
        {
            _sourceMax = sourceRange.Max;
            _targetMax = targetRange.Max;
            _redY = primariesLuminances[0];
            _greenY = primariesLuminances[1];
            _blueY = primariesLuminances[2];
            _pqMasteringMin = InvEotf(sourceRange.Min);
            float pqMasteringMax = InvEotf(sourceRange.Max);
            _pqMasteringRange = pqMasteringMax - _pqMasteringMin;
            _invPqMasteringRange = 1.0f / _pqMasteringRange;
            _minLum = (InvEotf(targetRange.Min) - _pqMasteringMin) * _invPqMasteringRange;
            _maxLum = (InvEotf(targetRange.Max) - _pqMasteringMin) * _invPqMasteringRange;
            _ks = (1.5f * _maxLum) - 0.5f;
            _invOneMinusKs = 1.0f / Max(1e-6f, 1.0f - _ks);
            _normalizer = sourceRange.Max / targetRange.Max;
            _invTargetPeak = 1.0f / targetRange.Max;
        }

        public void ToneMap(Span<float> rgb)
        {
            float luminance = _sourceMax * ((_redY * rgb[0]) + (_greenY * rgb[1]) + (_blueY * rgb[2]));
            float normalizedPq = Min(1.0f, (InvEotf(luminance) - _pqMasteringMin) * _invPqMasteringRange);
            float e2 = (normalizedPq < _ks) ? normalizedPq : P(normalizedPq);
            float oneMinusE2 = 1 - e2;
            float oneMinusE2Squared = oneMinusE2 * oneMinusE2;
            float oneMinusE2Fourth = oneMinusE2Squared * oneMinusE2Squared;
            float e3 = (_minLum * oneMinusE2Fourth) + e2;
            float e4 = (e3 * _pqMasteringRange) + _pqMasteringMin;
            float d4 = (float)JxlTransferFunctions.PqDisplayFromEncoded(1.0f, e4);
            float newLuminance = Clamp(d4, 0.0f, _targetMax);
            const float MinLuminance = 1e-6f;
            bool useCap = luminance <= MinLuminance;
            float ratio = newLuminance / Max(luminance, MinLuminance);
            float cap = newLuminance * _invTargetPeak;
            float multiplier = ratio * _normalizer;
            for (int idx = 0; idx < 3; idx++)
                rgb[idx] = useCap ? cap : rgb[idx] * multiplier;
        }

        private static float InvEotf(float luminance) => (float)JxlTransferFunctions.PqEncodedFromDisplay(1.0f, luminance);

        private float T(float a) => (a - _ks) * _invOneMinusKs;

        private float P(float b)
        {
            float tB = T(b);
            float tB2 = tB * tB;
            float tB3 = tB2 * tB;
            return (((2 * tB3) - (3 * tB2) + 1) * _ks)
                + ((tB3 - (2 * tB2) + tB) * (1 - _ks))
                + (((-2 * tB3) + (3 * tB2)) * _maxLum);
        }
    }

    // HlgOOTF_Base: the HLG OOTF between two peak luminances, as a power of the pixel's luminance.
    internal sealed class HlgOotf
    {
        private readonly float _exponent;
        private readonly bool _applyOotf;
        private readonly float _redY;
        private readonly float _greenY;
        private readonly float _blueY;

        public HlgOotf(float sourceLuminance, float targetLuminance, ReadOnlySpan<float> primariesLuminances)
        {
            float gamma = MathF.Pow(1.111f, MathF.Log2(targetLuminance / sourceLuminance));
            _exponent = gamma - 1;
            _applyOotf = _exponent < -0.01f || 0.01f < _exponent;
            _redY = primariesLuminances[0];
            _greenY = primariesLuminances[1];
            _blueY = primariesLuminances[2];
        }

        public void Apply(Span<float> rgb)
        {
            if (!_applyOotf)
                return;
            float luminance = (_redY * rgb[0]) + (_greenY * rgb[1]) + (_blueY * rgb[2]);
            float ratio = Min(MathF.Pow(luminance, _exponent), 1e9f);
            rgb[0] *= ratio;
            rgb[1] *= ratio;
            rgb[2] *= ratio;
        }
    }
}
