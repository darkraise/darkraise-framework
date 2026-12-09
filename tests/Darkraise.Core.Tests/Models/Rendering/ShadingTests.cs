using System.Numerics;
using Darkraise.Models.Rendering;

namespace Darkraise.Tests.Models.Rendering;

public sealed class ShadingTests
{
    private static readonly Vector3 Out = Vector3.UnitZ;

    [Fact]
    public void Shade_IgnoresALightBehindTheSurface()
    {
        LightRig rig = Lights(new RigLight(-Out, new Vector3(3)));

        Vector3 lit = PbrShading.Shade(Surface(Vector3.One, metallic: 0, roughness: 0.5f), rig);

        Assert.Equal(Vector3.Zero, lit);
    }

    [Fact]
    public void Shade_GivesDiffuseLightByTheCosineOfTheLightsIncidence()
    {
        // The specular term does not depend on a dielectric's colour, so white minus black is the diffuse term alone.
        float Diffuse(Vector3 toLight)
        {
            LightRig rig = Lights(new RigLight(toLight, Vector3.One));
            return (PbrShading.Shade(Surface(Vector3.One, 0, 1), rig) - PbrShading.Shade(Surface(Vector3.Zero, 0, 1), rig)).X;
        }

        float head = Diffuse(Out);
        float oblique = Diffuse(Vector3.Normalize(new Vector3(MathF.Sqrt(3), 0, 1)));

        Assert.True(head > 0.5f);
        Assert.Equal(0.5f, oblique / head, 1e-4f);
    }

    [Fact]
    public void Shade_TintsAMetalsHighlightWithItsColourButNotADielectrics()
    {
        LightRig rig = Lights(new RigLight(Out, Vector3.One));
        var red = new Vector3(1, 0, 0);

        Vector3 metal = PbrShading.Shade(Surface(red, metallic: 1, roughness: 0.5f), rig);
        Vector3 plastic = PbrShading.Shade(Surface(red, metallic: 0, roughness: 0.5f), rig);

        Assert.True(metal.X > 0);
        Assert.Equal(0, metal.Y);
        Assert.Equal(0, metal.Z);
        Assert.True(plastic.Y > 0 && plastic.Z > 0);
    }

    [Fact]
    public void Shade_GivesASmootherSurfaceABrighterButNarrowerHighlight()
    {
        float Highlight(Vector3 toLight, float roughness) =>
            PbrShading.Shade(Surface(Vector3.Zero, 0, roughness), Lights(new RigLight(toLight, Vector3.One))).X;
        Vector3 off = Vector3.Normalize(new Vector3(MathF.Sin(0.7f), 0, MathF.Cos(0.7f)));

        Assert.True(Highlight(Out, 0.2f) > Highlight(Out, 0.8f));
        Assert.True(Highlight(off, 0.2f) < Highlight(off, 0.8f));
    }

    [Fact]
    public void Shade_DarkensOnlyAmbientLightByOcclusion()
    {
        LightRig ambient = new([], Sky: Vector3.One, Ground: new Vector3(0.2f), Up: Vector3.UnitY);
        LightRig direct = Lights(new RigLight(Out, Vector3.One));
        var colour = new Vector3(0.8f, 0.5f, 0.2f);

        Vector3 open = PbrShading.Shade(Surface(colour, 0, 0.6f), ambient);
        Vector3 halfOccluded = PbrShading.Shade(Surface(colour, 0, 0.6f) with { Occlusion = 0.5f }, ambient);

        Assert.True(open.X > 0);
        Assert.Equal(open * 0.5f, halfOccluded);
        Assert.Equal(
            PbrShading.Shade(Surface(colour, 0, 0.6f), direct),
            PbrShading.Shade(Surface(colour, 0, 0.6f) with { Occlusion = 0 }, direct)
        );
    }

    [Fact]
    public void Shade_LightsFromTheSkyAboveAndTheGroundBelow()
    {
        LightRig ambient = new([], Sky: Vector3.One, Ground: Vector3.Zero, Up: Vector3.UnitY);

        Vector3 up = PbrShading.Shade(Surface(Vector3.One, 0, 1) with { Normal = Vector3.UnitY, ToEye = Vector3.UnitY }, ambient);
        Vector3 down = PbrShading.Shade(
            Surface(Vector3.One, 0, 1) with
            {
                Normal = -Vector3.UnitY,
                ToEye = -Vector3.UnitY,
            },
            ambient
        );

        Assert.True(up.X > 0.5f);
        Assert.Equal(Vector3.Zero, down);
    }

    [Fact]
    public void Shade_AddsEmissionWhateverTheLight()
    {
        var glow = new Vector3(0.3f, 0.6f, 0.9f);

        Vector3 dark = PbrShading.Shade(Surface(Vector3.One, 0, 1) with { Emissive = glow }, Lights());

        Assert.Equal(glow, dark);
    }

    private static LightRig Lights(params RigLight[] lights) =>
        new(lights, Sky: Vector3.Zero, Ground: Vector3.Zero, Up: Vector3.UnitY);

    private static SurfaceSample Surface(Vector3 baseColor, float metallic, float roughness) =>
        new(
            Normal: Out,
            ToEye: Out,
            BaseColor: baseColor,
            Metallic: metallic,
            Roughness: roughness,
            Occlusion: 1,
            Emissive: Vector3.Zero
        );
}
