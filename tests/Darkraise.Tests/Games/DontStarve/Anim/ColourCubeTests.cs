namespace Darkraise.Tests.Games.DontStarve.Anim;

using Darkraise.Games.DontStarve.Anim.Render;
using Darkraise.Games.DontStarve.Formats;

public sealed class ColourCubeTests
{
    private static KtexFile Identity()
    {
        var px = new byte[1024 * 32 * 4];
        for (int g = 0; g < 32; g++)
        for (int b = 0; b < 32; b++)
        for (int r = 0; r < 32; r++)
        {
            int i = (g * 1024 + b * 32 + r) * 4;
            (px[i], px[i + 1], px[i + 2], px[i + 3]) = ((byte)(r * 255 / 31), (byte)(g * 255 / 31), (byte)(b * 255 / 31), 255);
        }
        return KtexFile.FromLevels(KtexPixelFormat.Rgba, [new KtexLevel(1024, 32, px)]);
    }

    [Fact]
    public void Identity_cube_keeps_every_pixel_within_one()
    {
        var cube = ColourCube.FromKtex(Identity());
        var rng = new Random(7);
        var bgra = new byte[4 * 1000];
        for (int p = 0; p < 1000; p++)
        {
            byte a = (byte)rng.Next(1, 256);
            for (int c = 0; c < 3; c++)
                bgra[p * 4 + c] = (byte)rng.Next(0, a + 1);
            bgra[p * 4 + 3] = a;
        }
        var before = (byte[])bgra.Clone();
        cube.Apply(bgra);
        for (int i = 0; i < bgra.Length; i++)
            Assert.InRange(bgra[i] - before[i], -1, 1);
    }

    [Fact]
    public void A_red_only_cube_maps_white_to_red()
    {
        var file = Identity();
        var px = file.Decode(0, KtexAlpha.Straight);
        for (int i = 0; i < px.Length; i += 4)
            (px[i + 1], px[i + 2]) = (0, 0);
        var cube = ColourCube.FromKtex(KtexFile.FromLevels(KtexPixelFormat.Rgba, [new KtexLevel(1024, 32, px)]));
        var bgra = new byte[] { 255, 255, 255, 255 };
        cube.Apply(bgra);
        Assert.Equal(new byte[] { 0, 0, 255, 255 }, bgra);
    }

    private static byte[] Sample()
    {
        var rng = new Random(7);
        var bgra = new byte[4 * 1000];
        for (int p = 0; p < 1000; p++)
        {
            byte a = (byte)rng.Next(1, 256);
            for (int c = 0; c < 3; c++)
                bgra[p * 4 + c] = (byte)rng.Next(0, a + 1);
            bgra[p * 4 + 3] = a;
        }
        return bgra;
    }

    private static ColourCube Load(string install, string name) =>
        ColourCube.FromKtex(KtexFile.Parse(File.ReadAllBytes(Path.Combine(install, "data", "images", "colour_cubes", name))));

    [Fact]
    public void DstAnimRender_identity_cube_from_the_install_is_identity()
    {
        string install = DstCorpus.RequireInstall();
        var before = Sample();

        var identity = (byte[])before.Clone();
        Load(install, "identity_colourcube.tex").Apply(identity);
        for (int i = 0; i < identity.Length; i++)
            Assert.InRange(identity[i] - before[i], -2, 2);

        var dusk = (byte[])before.Clone();
        Load(install, "dusk03_cc.tex").Apply(dusk);
        Assert.Contains(Enumerable.Range(0, dusk.Length), i => Math.Abs(dusk[i] - before[i]) > 8);
    }

    [Fact]
    public void Wrong_size_is_rejected() =>
        Assert.Throws<ArgumentException>(() =>
            ColourCube.FromKtex(KtexFile.FromLevels(KtexPixelFormat.Rgba, [new KtexLevel(4, 4, new byte[64])]))
        );
}
