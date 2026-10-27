namespace Darkraise.Tests.Games.DontStarve.Anim;

using System.IO.Compression;
using Darkraise.Games.DontStarve.Anim;
using Darkraise.Games.DontStarve.Anim.Render;
using Darkraise.Games.DontStarve.Formats;
using Darkraise.Imaging.Formats.Png;
using Darkraise.Imaging.Primitives;

public sealed class DstAnimRenderProbe
{
    private const int Gap = 16;

    [Fact]
    [Trait("Category", "Corpus")]
    public void DstAnimRender_probe_writes_frames()
    {
        string install = DstCorpus.RequireInstall();
        string animDir = Path.Combine(install, "data", "anim");
        using var wz = ZipFile.OpenRead(Path.Combine(animDir, "wilson.zip"));
        using var pz = ZipFile.OpenRead(Path.Combine(animDir, "player_basic.zip"));
        var build = BuildBinary.Read(DstCorpus.ReadAll(wz.GetEntry("build.bin")!));
        var src = new DstAnimRenderBench.OneBuild(build, new DstAnimRenderBench.ZipPages(wz, build));
        var anim = AnimBinary.Read(DstCorpus.ReadAll(pz.GetEntry("anim.bin")!));

        var renders = new List<AnimRender>();
        foreach (var (name, frame) in new[] { ("idle_loop", 0), ("run_loop", 5), ("atk", 6) })
        foreach (var a in anim.Animations.Where(an => an.Name == name))
        {
            var r = AnimCompositor.Compose(
                new AnimRenderInput
                {
                    Animation = a,
                    Frame = frame,
                    Symbols = src,
                },
                default
            );
            Assert.True(r.Width > 0 && r.Height > 0, $"{name} {a.Facing} composed empty");
            renders.Add(r);
        }

        int rowH = renders.Max(r => r.Height);
        int totalW = renders.Sum(r => r.Width) + Gap * (renders.Count - 1);
        var sheet = new byte[totalW * rowH * 4];
        int x0 = 0;
        foreach (var r in renders)
        {
            for (int y = 0; y < r.Height; y++)
            for (int x = 0; x < r.Width; x++)
            {
                int s = (y * r.Width + x) * 4;
                int d = (y * totalW + x0 + x) * 4;
                int inv = 255 - r.Bgra[s + 3];
                for (int c = 0; c < 3; c++)
                    sheet[d + c] = (byte)Math.Min(255, r.Bgra[s + c] + 128 * inv / 255);
                sheet[d + 3] = 255;
            }
            x0 += r.Width + Gap;
        }
        for (int i = 0; i < sheet.Length; i += 4)
            if (sheet[i + 3] == 0)
            {
                sheet[i] = sheet[i + 1] = sheet[i + 2] = 128;
                sheet[i + 3] = 255;
            }

        string path = Path.Combine(Path.GetTempPath(), "dst-anim-probe.png");
        File.WriteAllBytes(path, PngEncoder.Encode(sheet, new SizeI(totalW, rowH), TileFormat.Bgra8));
        Assert.True(File.Exists(path));
    }
}
