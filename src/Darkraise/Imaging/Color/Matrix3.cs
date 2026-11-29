using System.Runtime.Intrinsics;

namespace Darkraise.Imaging.Color;

internal readonly struct Matrix3
{
    private readonly float _m00,
        _m01,
        _m02,
        _m10,
        _m11,
        _m12,
        _m20,
        _m21,
        _m22;

    public Matrix3(float m00, float m01, float m02, float m10, float m11, float m12, float m20, float m21, float m22)
    {
        _m00 = m00;
        _m01 = m01;
        _m02 = m02;
        _m10 = m10;
        _m11 = m11;
        _m12 = m12;
        _m20 = m20;
        _m21 = m21;
        _m22 = m22;
    }

    public static readonly Matrix3 Identity = new(1, 0, 0, 0, 1, 0, 0, 0, 1);

    public void Apply(float x, float y, float z, out float ox, out float oy, out float oz)
    {
        ox = _m00 * x + _m01 * y + _m02 * z;
        oy = _m10 * x + _m11 * y + _m12 * z;
        oz = _m20 * x + _m21 * y + _m22 * z;
    }

    // The scalar Apply's sums in its order, left to right, so each lane is that Apply's result.
    internal void Apply(
        Vector256<float> x,
        Vector256<float> y,
        Vector256<float> z,
        out Vector256<float> ox,
        out Vector256<float> oy,
        out Vector256<float> oz
    )
    {
        ox = Vector256.Create(_m00) * x + Vector256.Create(_m01) * y + Vector256.Create(_m02) * z;
        oy = Vector256.Create(_m10) * x + Vector256.Create(_m11) * y + Vector256.Create(_m12) * z;
        oz = Vector256.Create(_m20) * x + Vector256.Create(_m21) * y + Vector256.Create(_m22) * z;
    }

    internal void Apply(
        Vector128<float> x,
        Vector128<float> y,
        Vector128<float> z,
        out Vector128<float> ox,
        out Vector128<float> oy,
        out Vector128<float> oz
    )
    {
        ox = Vector128.Create(_m00) * x + Vector128.Create(_m01) * y + Vector128.Create(_m02) * z;
        oy = Vector128.Create(_m10) * x + Vector128.Create(_m11) * y + Vector128.Create(_m12) * z;
        oz = Vector128.Create(_m20) * x + Vector128.Create(_m21) * y + Vector128.Create(_m22) * z;
    }

    public Matrix3 Multiply(in Matrix3 b) =>
        new(
            _m00 * b._m00 + _m01 * b._m10 + _m02 * b._m20,
            _m00 * b._m01 + _m01 * b._m11 + _m02 * b._m21,
            _m00 * b._m02 + _m01 * b._m12 + _m02 * b._m22,
            _m10 * b._m00 + _m11 * b._m10 + _m12 * b._m20,
            _m10 * b._m01 + _m11 * b._m11 + _m12 * b._m21,
            _m10 * b._m02 + _m11 * b._m12 + _m12 * b._m22,
            _m20 * b._m00 + _m21 * b._m10 + _m22 * b._m20,
            _m20 * b._m01 + _m21 * b._m11 + _m22 * b._m21,
            _m20 * b._m02 + _m21 * b._m12 + _m22 * b._m22
        );

    public Matrix3 Inverse()
    {
        float det = _m00 * (_m11 * _m22 - _m12 * _m21) - _m01 * (_m10 * _m22 - _m12 * _m20) + _m02 * (_m10 * _m21 - _m11 * _m20);
        float inv = 1f / det;
        return new(
            (_m11 * _m22 - _m12 * _m21) * inv,
            (_m02 * _m21 - _m01 * _m22) * inv,
            (_m01 * _m12 - _m02 * _m11) * inv,
            (_m12 * _m20 - _m10 * _m22) * inv,
            (_m00 * _m22 - _m02 * _m20) * inv,
            (_m02 * _m10 - _m00 * _m12) * inv,
            (_m10 * _m21 - _m11 * _m20) * inv,
            (_m01 * _m20 - _m00 * _m21) * inv,
            (_m00 * _m11 - _m01 * _m10) * inv
        );
    }

    // Bradford chromatic adaptation from the ICC profile connection space (D50) to the D65 reference
    // every matrix below uses. ICC colorant tags are stored D50-adapted, so a matrix built from them
    // must pass through this before it can be combined with the built-ins — mixing the two white
    // points produces a systematic colour cast that no test on a single profile would reveal.
    public static readonly Matrix3 BradfordD50ToD65 = new(
        0.9555766f,
        -0.0230393f,
        0.0631636f,
        -0.0282895f,
        1.0099416f,
        0.0210077f,
        0.0122982f,
        -0.0204830f,
        1.3299098f
    );

    // Linear-RGB -> CIE XYZ (D65) primaries matrices (doc 03 §Profiles).
    public static readonly Matrix3 SRgbToXyz = new(
        0.4124564f,
        0.3575761f,
        0.1804375f,
        0.2126729f,
        0.7151522f,
        0.0721750f,
        0.0193339f,
        0.1191920f,
        0.9503041f
    );
    public static readonly Matrix3 AdobeRgbToXyz = new(
        0.5767309f,
        0.1855540f,
        0.1881852f,
        0.2973769f,
        0.6273491f,
        0.0752741f,
        0.0270343f,
        0.0706872f,
        0.9911085f
    );
    public static readonly Matrix3 DisplayP3ToXyz = new(
        0.4865709f,
        0.2656677f,
        0.1982173f,
        0.2289746f,
        0.6917385f,
        0.0792869f,
        0.0000000f,
        0.0451134f,
        1.0439444f
    );

    // ROMM RGB (ProPhoto) primaries -> CIE XYZ, D50-referenced as the ROMM specification defines them.
    // Private because it is the only matrix here in the wrong reference; nothing outside may compose it.
    private static readonly Matrix3 ProPhotoToXyzD50 = new(
        0.7976749f,
        0.1351917f,
        0.0313534f,
        0.2880402f,
        0.7118741f,
        0.0000857f,
        0.0000000f,
        0.0000000f,
        0.8252100f
    );

    // The develop working space's primaries (doc 03 §Display-referred develop encoding), adapted into
    // the D65 reference every other matrix here uses. Derived rather than transcribed: a precomputed
    // product would hide the adaptation direction, which is the one thing that goes wrong silently.
    public static readonly Matrix3 ProPhotoToXyz = BradfordD50ToD65.Multiply(ProPhotoToXyzD50);
}
