namespace Darkraise.Tests.Games.DontStarve.Anim;

using System.IO.Compression;
using Darkraise.Games.DontStarve.Anim;

public class AnimMatrixTests
{
    private static (float X, float Y) Map(AnimAffine m, float x, float y) => (m.A * x + m.C * y + m.Tx, m.B * x + m.D * y + m.Ty);

    private static void Near(float expected, float actual, float tolerance = 1e-4f) =>
        Assert.True(MathF.Abs(expected - actual) <= tolerance, $"expected {expected}, got {actual}");

    private static void NearPoint(AnimAffine m, float x, float y, float expectedX, float expectedY)
    {
        var (px, py) = Map(m, x, y);
        Near(expectedX, px);
        Near(expectedY, py);
    }

    // The round-trip bound of spec A5: one part in 100,000 of the matrix's largest absolute entry.
    private static float RoundTripError(float a, float b, float c, float d)
    {
        var parts = AnimMatrix.Decompose(a, b, c, d)!.Value;
        var (a2, b2, c2, d2) = AnimMatrix.Compose(parts);
        float largest = MathF.Max(MathF.Max(MathF.Abs(a), MathF.Abs(b)), MathF.Max(MathF.Abs(c), MathF.Abs(d)));
        float worst = MathF.Max(MathF.Max(MathF.Abs(a2 - a), MathF.Abs(b2 - b)), MathF.Max(MathF.Abs(c2 - c), MathF.Abs(d2 - d)));
        return worst / largest;
    }

    [Fact]
    public void IdentityAndTranslation_MapPoints()
    {
        NearPoint(AnimAffine.Identity, 3, 4, 3, 4);
        NearPoint(AnimAffine.Translation(10, -2), 3, 4, 13, 2);
    }

    [Fact]
    public void RotationAbout_TurnsPositiveDegreesFromXTowardsY_AndFixesThePivot()
    {
        var m = AnimAffine.RotationAbout(90, 10, 0);
        NearPoint(m, 10, 0, 10, 0);
        NearPoint(m, 11, 0, 10, 1);
    }

    [Fact]
    public void ScaleAbout_FixesThePivot()
    {
        var m = AnimAffine.ScaleAbout(2, 3, 5, 5);
        NearPoint(m, 5, 5, 5, 5);
        NearPoint(m, 6, 6, 7, 8);
    }

    [Fact]
    public void SkewAbout_ShearsXByTanOfDegreesXAndYByTanOfDegreesY()
    {
        var x = AnimAffine.SkewAbout(45, 0, 0, 10);
        NearPoint(x, 0, 10, 0, 10);
        NearPoint(x, 0, 11, 1, 11);
        var y = AnimAffine.SkewAbout(0, 45, 10, 0);
        NearPoint(y, 10, 0, 10, 0);
        NearPoint(y, 11, 0, 11, 1);
    }

    [Fact]
    public void Then_AppliesThisFirstAndTheOperationSecond()
    {
        var translateThenScale = AnimAffine.Translation(10, 0).Then(AnimAffine.ScaleAbout(2, 2, 0, 0));
        NearPoint(translateThenScale, 1, 0, 22, 0);
        var scaleThenTranslate = AnimAffine.ScaleAbout(2, 2, 0, 0).Then(AnimAffine.Translation(10, 0));
        NearPoint(scaleThenTranslate, 1, 0, 12, 0);
    }

    [Fact]
    public void Inverse_UndoesTheMatrix_AndIsNullWhenSingular()
    {
        var m = AnimAffine.RotationAbout(33, 4, -7).Then(AnimAffine.ScaleAbout(2, -3, 1, 1));
        var identity = m.Then(m.Inverse()!.Value);
        NearPoint(identity, 5, 6, 5, 6);
        NearPoint(identity, -9, 2, -9, 2);
        Assert.Null(AnimAffine.ScaleAbout(0, 1, 0, 0).Inverse());
    }

    [Theory]
    [InlineData(0f, 1f, 1f, 0f)]
    [InlineData(30f, 2f, 3f, 0f)]
    [InlineData(-120f, 0.5f, 2f, 20f)]
    [InlineData(45f, 1.5f, -2f, -30f)]
    [InlineData(170f, 3f, 1f, 60f)]
    public void Decompose_RecoversWhatComposeBuilt(float rotation, float scaleX, float scaleY, float skew)
    {
        var (a, b, c, d) = AnimMatrix.Compose(new AnimDecomposition(rotation, scaleX, scaleY, skew));

        var got = AnimMatrix.Decompose(a, b, c, d);

        Assert.NotNull(got);
        Near(rotation, got!.Value.RotationDegrees, 1e-3f);
        Near(scaleX, got.Value.ScaleX, 1e-4f);
        Near(scaleY, got.Value.ScaleY, 1e-4f);
        Near(skew, got.Value.SkewDegrees, 1e-3f);
    }

    [Theory]
    [InlineData(1f, 0f, 0f, 1f)]
    [InlineData(0.5f, 0.8f, -0.3f, 0.9f)]
    [InlineData(-1f, 0f, 0f, 1f)]
    [InlineData(1f, 0f, 2f, 1f)]
    [InlineData(0f, 2f, -2f, 0f)]
    [InlineData(3e-6f, 0f, 0f, 3e-6f)]
    [InlineData(12.5f, -4f, 7f, -30f)]
    public void Decompose_ThenCompose_ReturnsTheMatrixWithinOnePartInOneHundredThousand(float a, float b, float c, float d)
    {
        Assert.True(RoundTripError(a, b, c, d) <= 1e-5f);
    }

    [Theory]
    [InlineData(0f, 0f, 1f, 1f)]
    [InlineData(5e-7f, 0f, 3f, 2f)]
    [InlineData(0f, 4e-7f, 3f, 2f)]
    public void Decompose_IsNullWhenTheFirstColumnIsShorterThanTheDegenerateScale(float a, float b, float c, float d)
    {
        Assert.Equal(1e-6f, AnimMatrix.DegenerateScale);
        Assert.Null(AnimMatrix.Decompose(a, b, c, d));
        Assert.NotNull(AnimMatrix.Decompose(2e-6f, 0f, c, d));
    }

    [Fact]
    public void Apply_PremultipliesTheOperation_AndKeepsSymbolFrameLayerAndZ()
    {
        var element = new AnimElement(11, 22, 33, 1, 0, 0, 1, 5, 0, 7.5f);

        var turned = AnimMatrix.Apply(element, AnimAffine.RotationAbout(90, 0, 0));

        Assert.Equal((11u, 22u, 33u, 7.5f), (turned.SymbolHash, turned.SymbolFrame, turned.LayerHash, turned.Z));
        Near(0, turned.A);
        Near(1, turned.B);
        Near(-1, turned.C);
        Near(0, turned.D);
        Near(0, turned.Tx);
        Near(5, turned.Ty);

        var scaled = AnimMatrix.Apply(new AnimElement(1, 0, 1, 2, 0, 0, 2, 10, 20, 0), AnimAffine.ScaleAbout(2, 2, 0, 0));
        Assert.Equal((4f, 0f, 0f, 4f, 20f, 40f), (scaled.A, scaled.B, scaled.C, scaled.D, scaled.Tx, scaled.Ty));
        Assert.Equal(element, AnimMatrix.Apply(element, AnimAffine.Identity));
    }

    [Fact]
    [Trait("Category", "Corpus")]
    public void Corpus_WagbossRobot_DecomposesAndComposesBack_AndStoredZFollowsTheKleiFormula()
    {
        string install = DstCorpus.RequireInstall();
        string animDir = Path.Combine(install, "data", "anim");
        var snap = DstCorpus.Snapshot(animDir);
        string copy = Path.Combine(DstCorpus.TempDir("animmatrix"), "wagboss_robot.zip");
        File.Copy(Path.Combine(animDir, "wagboss_robot.zip"), copy);
        AnimFile file;
        using (var zip = ZipFile.OpenRead(copy))
            file = AnimBinary.Read(DstCorpus.ReadAll(zip.GetEntry("anim.bin")!));

        int elements = 0,
            badRoundTrips = 0,
            frames = 0,
            framesWithKleiZ = 0;
        foreach (var frame in file.Animations.SelectMany(a => a.Frames))
        {
            foreach (var e in frame.Elements)
            {
                elements++;
                if (AnimMatrix.Decompose(e.A, e.B, e.C, e.D) is not null && RoundTripError(e.A, e.B, e.C, e.D) > 1e-5f)
                    badRoundTrips++;
            }
            if (frame.Elements.Count == 0)
                continue;
            frames++;
            var probe = new AnimFrame();
            probe.Elements.AddRange(frame.Elements);
            AnimFrameBounds.ApplyKleiZ(probe);
            if (
                probe
                    .Elements.Zip(frame.Elements)
                    .All(p => BitConverter.SingleToInt32Bits(p.First.Z) == BitConverter.SingleToInt32Bits(p.Second.Z))
            )
                framesWithKleiZ++;
        }

        Assert.True(elements > 100_000, $"only {elements} elements were read");
        Assert.Equal(0, badRoundTrips);
        Assert.True(framesWithKleiZ >= frames * 0.99, $"{framesWithKleiZ} of {frames} frames hold Klei's z");
        snap.AssertUnchanged();
    }
}
