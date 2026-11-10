namespace Darkraise.Tests.Games.DontStarve.Anim;

using System.IO.Compression;
using Darkraise.Games.DontStarve.Anim;
using Darkraise.Games.DontStarve.Formats;

public class BuildEditKraneTests
{
    private sealed record Saved(BuildFile Build, IReadOnlyList<KtexFile> Files);

    private static FramePixels Solid(int w, int h, byte r, byte g, byte b)
    {
        var px = new byte[w * h * 4];
        for (int i = 0; i < px.Length; i += 4)
        {
            px[i] = r;
            px[i + 1] = g;
            px[i + 2] = b;
            px[i + 3] = 255;
        }
        return new FramePixels(w, h, px);
    }

    private static Saved Edit(string edit, RepackSource src, float scale)
    {
        var build = src.Build;
        var pages = src.Pages;
        switch (edit)
        {
            case "replace-in-place":
            {
                var old = BuildFrameImage.Extract(build, build.Symbols[0].Frames[0], pages, scale);
                var placed = BuildEditing.PlaceFrame(build, pages, 0, 0, Solid(old.Width, old.Height, 10, 200, 10), scale);
                Assert.Equal(PlaceKind.InPlace, placed?.Kind);
                break;
            }
            case "replace-larger":
            {
                var placed = BuildEditing.PlaceFrame(build, pages, 2, 0, Solid(70, 50, 10, 200, 10), scale);
                Assert.Equal(PlaceKind.FreeSpace, placed?.Kind);
                break;
            }
            case "add-symbol":
                Assert.Null(BuildEditing.AddSymbol(build, "wing", out int symbol));
                Assert.Null(BuildEditing.AddFrame(build, pages, symbol, Solid(30, 30, 200, 200, 10), scale, out _));
                break;
            case "rename":
                Assert.Null(BuildEditing.Rename(build, 0, "forearm"));
                break;
            case "remove-symbol":
                Assert.Null(BuildEditing.RemoveSymbol(build, pages, 1));
                break;
            case "remove-frame":
                Assert.Null(BuildEditing.RemoveFrame(build, pages, 0, 1));
                break;
            case "pivot-and-range":
                BuildEditing.MovePivot(build, 0, 0, 3, -2);
                Assert.Null(BuildEditing.SetFrameRange(build, 0, 1, 5, 2));
                break;
            case "repack":
            {
                var r = BuildEditing.Repack(build, pages, scale, 128, KtexPixelFormat.Dxt5, 3);
                return new Saved(r.Build, r.Pages);
            }
            case "repack-with-addition":
            {
                var r = BuildEditing.Repack(
                    build,
                    pages,
                    scale,
                    128,
                    KtexPixelFormat.Dxt5,
                    3,
                    [new RepackAddition(1, null, Solid(30, 30, 200, 10, 200))]
                );
                return new Saved(r.Build, r.Pages);
            }
            default:
                throw new ArgumentException(edit);
        }
        var files = src.Files.Select((f, i) => KtexBlockPatch.Apply(f, pages[i]!.Premultiplied)).ToList();
        return new Saved(build, files);
    }

    private static byte[] AnimFor(BuildFile build)
    {
        var anim = new AnimFile();
        var animation = new Animation
        {
            Name = "idle",
            Facing = AnimFacing.Right,
            BankHash = anim.Names.Add(build.Name),
            FrameRate = 30,
        };
        var frame = new AnimFrame
        {
            X = -50,
            Y = -50,
            Width = 100,
            Height = 100,
        };
        foreach (var s in build.Symbols)
        {
            if (build.Names.TryGetName(s.NameHash, out var name))
                anim.Names.Add(name);
            frame.Elements.Add(new AnimElement(s.NameHash, s.Frames[0].FrameNumber, s.NameHash, 1, 0, 0, 1, 0, 0, 0));
        }
        animation.Frames.Add(frame);
        anim.Animations.Add(animation);
        return AnimBinary.Write(anim);
    }

    private static void Put(ZipArchive zip, string name, byte[] data)
    {
        using var s = zip.CreateEntry(name).Open();
        s.Write(data);
    }

    [Theory]
    [InlineData("replace-in-place", 1f)]
    [InlineData("replace-in-place", 0.5f)]
    [InlineData("replace-larger", 1f)]
    [InlineData("replace-larger", 0.5f)]
    [InlineData("add-symbol", 1f)]
    [InlineData("add-symbol", 0.5f)]
    [InlineData("rename", 1f)]
    [InlineData("remove-symbol", 1f)]
    [InlineData("remove-frame", 1f)]
    [InlineData("pivot-and-range", 1f)]
    [InlineData("repack", 1f)]
    [InlineData("repack-with-addition", 1f)]
    [InlineData("repack-with-addition", 0.5f)]
    public void Krane_ReadsTheSavedBuild_AfterEachEdit(string edit, float scale)
    {
        var saved = Edit(edit, RepackFixture.Make(scale), scale);
        byte[] buildBytes = BuildBinary.Write(BuildEditing.Compact(saved.Build));
        var read = BuildBinary.Read(buildBytes);
        Assert.Equal(buildBytes, BuildBinary.Write(read));
        Assert.Empty(read.Diagnostics);
        string krane = KraneOracle.RequireKrane();

        string dir = DstCorpus.TempDir("kraneedit");
        try
        {
            string zipPath = Path.Combine(dir, "edited.zip");
            using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            {
                Put(zip, "anim.bin", AnimFor(saved.Build));
                Put(zip, "build.bin", buildBytes);
                for (int i = 0; i < saved.Files.Count; i++)
                    Put(zip, saved.Build.AtlasNames[i], saved.Files[i].ToBytes());
            }
            string outDir = Path.Combine(dir, "out");

            var (exit, log) = KraneOracle.Run(krane, zipPath, outDir);

            Assert.True(exit == 0, $"{edit}: krane exit {exit}: {log}");
            Assert.Equal(
                saved.Build.Symbols.Sum(s => s.Frames.Count),
                Directory.EnumerateFiles(outDir, "*.png", SearchOption.AllDirectories).Count()
            );
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
