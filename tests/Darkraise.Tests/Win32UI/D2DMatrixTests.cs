using Darkraise.Win32UI.Graphics.Direct2D;

namespace Darkraise.Tests.Win32UI;

public class D2DMatrixTests
{
    private const float Epsilon = 0.001f;

    // ── Identity ──

    [Fact]
    public void Identity_IsCorrect()
    {
        var id = D2D1_MATRIX_3X2_F.Identity;
        Assert.Equal(1f, id.M11);
        Assert.Equal(0f, id.M12);
        Assert.Equal(0f, id.M21);
        Assert.Equal(1f, id.M22);
        Assert.Equal(0f, id.M31);
        Assert.Equal(0f, id.M32);
    }

    // ── Translation ──

    [Fact]
    public void Translation_SetsOffsetComponents()
    {
        var t = D2D1_MATRIX_3X2_F.Translation(10f, 20f);
        Assert.Equal(1f, t.M11);
        Assert.Equal(0f, t.M12);
        Assert.Equal(0f, t.M21);
        Assert.Equal(1f, t.M22);
        Assert.Equal(10f, t.M31);
        Assert.Equal(20f, t.M32);
    }

    // ── Scaling ──

    [Fact]
    public void Scaling_SetsDiagonal()
    {
        var s = D2D1_MATRIX_3X2_F.Scaling(2f, 3f);
        Assert.Equal(2f, s.M11);
        Assert.Equal(0f, s.M12);
        Assert.Equal(0f, s.M21);
        Assert.Equal(3f, s.M22);
        Assert.Equal(0f, s.M31);
        Assert.Equal(0f, s.M32);
    }

    // ── Rotation ──

    [Fact]
    public void Rotation_90Degrees_SwapsAxes()
    {
        var r = D2D1_MATRIX_3X2_F.Rotation(90f);
        Assert.InRange(r.M11, -Epsilon, Epsilon);     // cos(90) ≈ 0
        Assert.InRange(r.M12 - 1f, -Epsilon, Epsilon); // sin(90) ≈ 1
        Assert.InRange(r.M21 + 1f, -Epsilon, Epsilon); // -sin(90) ≈ -1
        Assert.InRange(r.M22, -Epsilon, Epsilon);       // cos(90) ≈ 0
    }

    [Fact]
    public void Rotation_360Degrees_IsIdentity()
    {
        var r = D2D1_MATRIX_3X2_F.Rotation(360f);
        Assert.InRange(r.M11 - 1f, -Epsilon, Epsilon);
        Assert.InRange(r.M12, -Epsilon, Epsilon);
        Assert.InRange(r.M21, -Epsilon, Epsilon);
        Assert.InRange(r.M22 - 1f, -Epsilon, Epsilon);
    }

    // ── Multiplication ──

    [Fact]
    public void Multiply_IdentityTimesAny_ReturnsOriginal()
    {
        var m = D2D1_MATRIX_3X2_F.Translation(5f, 10f);
        var result = D2D1_MATRIX_3X2_F.Multiply(D2D1_MATRIX_3X2_F.Identity, m);
        Assert.Equal(m.M11, result.M11);
        Assert.Equal(m.M12, result.M12);
        Assert.Equal(m.M21, result.M21);
        Assert.Equal(m.M22, result.M22);
        Assert.Equal(m.M31, result.M31);
        Assert.Equal(m.M32, result.M32);
    }

    [Fact]
    public void Multiply_AnyTimesIdentity_ReturnsOriginal()
    {
        var m = D2D1_MATRIX_3X2_F.Scaling(2f, 3f);
        var result = D2D1_MATRIX_3X2_F.Multiply(m, D2D1_MATRIX_3X2_F.Identity);
        Assert.Equal(m.M11, result.M11);
        Assert.Equal(m.M22, result.M22);
    }

    [Fact]
    public void Multiply_TranslationComposition()
    {
        var t1 = D2D1_MATRIX_3X2_F.Translation(10f, 20f);
        var t2 = D2D1_MATRIX_3X2_F.Translation(5f, 15f);
        var result = D2D1_MATRIX_3X2_F.Multiply(t1, t2);

        Assert.InRange(result.M31 - 15f, -Epsilon, Epsilon); // 10 + 5
        Assert.InRange(result.M32 - 35f, -Epsilon, Epsilon); // 20 + 15
    }

    [Fact]
    public void Multiply_ScaleAndTranslation()
    {
        var scale = D2D1_MATRIX_3X2_F.Scaling(2f, 2f);
        var translate = D2D1_MATRIX_3X2_F.Translation(10f, 10f);

        // Scale first, then translate
        var result = D2D1_MATRIX_3X2_F.Multiply(scale, translate);

        Assert.InRange(result.M11 - 2f, -Epsilon, Epsilon);
        Assert.InRange(result.M22 - 2f, -Epsilon, Epsilon);
        Assert.InRange(result.M31 - 10f, -Epsilon, Epsilon);
        Assert.InRange(result.M32 - 10f, -Epsilon, Epsilon);
    }

    [Fact]
    public void Multiply_TranslationAndScale()
    {
        var translate = D2D1_MATRIX_3X2_F.Translation(10f, 10f);
        var scale = D2D1_MATRIX_3X2_F.Scaling(2f, 2f);

        // Translate first, then scale — translation gets scaled
        var result = D2D1_MATRIX_3X2_F.Multiply(translate, scale);

        Assert.InRange(result.M11 - 2f, -Epsilon, Epsilon);
        Assert.InRange(result.M22 - 2f, -Epsilon, Epsilon);
        Assert.InRange(result.M31 - 20f, -Epsilon, Epsilon); // 10 * 2
        Assert.InRange(result.M32 - 20f, -Epsilon, Epsilon); // 10 * 2
    }

    // ── Combined transforms ──

    [Fact]
    public void Multiply_ThreeTransforms_Associative()
    {
        var a = D2D1_MATRIX_3X2_F.Translation(5f, 0f);
        var b = D2D1_MATRIX_3X2_F.Scaling(2f, 2f);
        var c = D2D1_MATRIX_3X2_F.Translation(0f, 10f);

        var ab_c = D2D1_MATRIX_3X2_F.Multiply(D2D1_MATRIX_3X2_F.Multiply(a, b), c);
        var a_bc = D2D1_MATRIX_3X2_F.Multiply(a, D2D1_MATRIX_3X2_F.Multiply(b, c));

        Assert.InRange(ab_c.M31 - a_bc.M31, -Epsilon, Epsilon);
        Assert.InRange(ab_c.M32 - a_bc.M32, -Epsilon, Epsilon);
        Assert.InRange(ab_c.M11 - a_bc.M11, -Epsilon, Epsilon);
        Assert.InRange(ab_c.M22 - a_bc.M22, -Epsilon, Epsilon);
    }
}
