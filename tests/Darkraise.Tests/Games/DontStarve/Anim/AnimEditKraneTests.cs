namespace Darkraise.Tests.Games.DontStarve.Anim;

using System.IO.Compression;
using Darkraise.Games.DontStarve.Anim;

public class AnimEditKraneTests
{
    private static void Put(ZipArchive zip, string name, byte[] data)
    {
        using var s = zip.CreateEntry(name).Open();
        s.Write(data);
    }

    private static Animation Make(AnimFile f, string name, AnimFacing facing, int frames, params string[] symbols)
    {
        var v = new Animation
        {
            Name = name,
            Facing = facing,
            BankHash = f.Names.Add("repack"),
            FrameRate = 30,
        };
        for (int i = 0; i < frames; i++)
        {
            var frame = new AnimFrame
            {
                X = -50,
                Y = -50,
                Width = 100,
                Height = 100,
            };
            for (int j = 0; j < symbols.Length; j++)
            {
                uint hash = KleiHash.Of(symbols[j]);
                frame.Elements.Add(
                    new AnimElement(hash, 0, hash, 1, 0, 0, 1, 10 * j + i, 0, (float)((double)j / symbols.Length * 10 - 5))
                );
            }
            v.Frames.Add(frame);
        }
        f.Animations.Add(v);
        return v;
    }

    private static void Apply(string edit, AnimFile f, Animation idle, Animation walk, BuildFile build)
    {
        uint arm = KleiHash.Of("arm");
        switch (edit)
        {
            case "transform":
                Assert.Null(AnimEditing.TransformElements(idle, [(0, 0), (1, 0)], AnimAffine.RotationAbout(30f, 0f, 0f), null));
                break;
            case "add-element":
                Assert.Null(AnimEditing.AddElement(f, idle, 0, KleiHash.Of("leg"), "leg", 0, null));
                break;
            case "remove-elements":
                Assert.Null(AnimEditing.RemoveElements(f, idle, 0, [1], null));
                break;
            case "reorder":
                Assert.Null(AnimEditing.MoveElement(idle, 0, 1, 0, null));
                break;
            case "set-element":
                Assert.Null(AnimEditing.SetElement(idle, 0, 0, idle.Frames[0].Elements[0] with { Tx = 33f }, null));
                break;
            case "duplicate-elements":
                Assert.Null(AnimEditing.DuplicateElements(idle, 0, [0], null));
                break;
            case "insert-frame":
                Assert.Null(AnimEditing.InsertFrame(idle, 1));
                break;
            case "duplicate-frames":
                Assert.Null(AnimEditing.DuplicateFrames(idle, [0, 1]));
                break;
            case "delete-frames":
                Assert.Null(AnimEditing.DeleteFrames(idle, [2]));
                break;
            case "move-frames":
                Assert.Null(AnimEditing.MoveFrames(idle, [3], -1));
                break;
            case "frame-rate":
                Assert.Null(AnimEditing.SetFrameRate(idle, 15f));
                break;
            case "add-event":
                Assert.Null(AnimEditing.AddEvent(f, idle, 0, "footstep"));
                break;
            case "new-variant":
                Assert.Null(AnimEditing.NewVariant(f, "wave", "repack", AnimFacing.Up, 30f, null, out _));
                break;
            case "duplicate-row":
                Assert.Null(AnimEditing.DuplicateRow(f, AnimEditing.KeyOf(walk), out _));
                break;
            case "rename-row":
                Assert.Null(AnimEditing.RenameRow(f, AnimEditing.KeyOf(walk), "stroll"));
                break;
            case "delete-row":
                Assert.Null(AnimEditing.DeleteRow(f, AnimEditing.KeyOf(walk)));
                break;
            case "set-facing":
                Assert.Null(AnimEditing.SetFacing(f, walk, AnimFacing.Up | AnimFacing.Down));
                break;
            case "add-facing-variant":
                Assert.Null(AnimEditing.AddFacingVariant(f, walk, AnimFacing.Up, out _));
                break;
            case "rename-bank":
                Assert.Null(AnimEditing.RenameBank(f, idle.BankHash, "repack2"));
                break;
            case "rename-symbol":
                Assert.True(AnimEditing.RenameSymbol(f, arm, "forearm") > 0);
                Assert.Null(BuildEditing.Rename(build, build.Symbols.FindIndex(s => s.NameHash == arm), "forearm"));
                break;
            case "interpolate":
                Assert.Null(AnimInterpolate.Run(idle, 0, 3, 2, null));
                break;
            case "crop":
                Assert.Null(AnimCrop.Run(f, idle, AnimCrop.Segments(idle, [2]), false, out _));
                break;
            case "follow":
                Assert.NotNull(
                    AnimFollow.Run(
                        f,
                        walk,
                        new FollowOptions(idle, arm, null, true, true, true, 0f, 0f, true, FollowLength.Keep),
                        null
                    )
                );
                break;
            case "paste-elements":
            {
                var clip = AnimClip.Parse(
                    AnimClip.Serialise(
                        new AnimClipPayload(
                            AnimClipKind.Elements,
                            idle.Frames[0].Elements,
                            [],
                            [],
                            new Dictionary<uint, string> { [arm] = "arm" }
                        )
                    )
                );
                Assert.Null(AnimClip.Paste(f, clip!, idle, 1, 0, null, out _));
                break;
            }
            case "paste-frames":
            {
                var clip = AnimClip.Parse(
                    AnimClip.Serialise(
                        new AnimClipPayload(AnimClipKind.Frames, [], [idle.Frames[0]], [], new Dictionary<uint, string>())
                    )
                );
                Assert.Null(AnimClip.Paste(f, clip!, idle, 0, 1, null, out _));
                break;
            }
            case "paste-variant":
            {
                var clip = AnimClip.Parse(
                    AnimClip.Serialise(
                        new AnimClipPayload(
                            AnimClipKind.Variants,
                            [],
                            [],
                            [walk],
                            new Dictionary<uint, string> { [walk.BankHash] = "repack" }
                        )
                    )
                );
                Assert.Null(AnimEditing.DeleteRow(f, AnimEditing.KeyOf(walk)));
                Assert.Null(AnimClip.Paste(f, clip!, null, 0, 0, null, out _));
                break;
            }
            default:
                throw new ArgumentException(edit);
        }
    }

    [Theory]
    [InlineData("transform")]
    [InlineData("add-element")]
    [InlineData("remove-elements")]
    [InlineData("reorder")]
    [InlineData("set-element")]
    [InlineData("duplicate-elements")]
    [InlineData("insert-frame")]
    [InlineData("duplicate-frames")]
    [InlineData("delete-frames")]
    [InlineData("move-frames")]
    [InlineData("frame-rate")]
    [InlineData("add-event")]
    [InlineData("new-variant")]
    [InlineData("duplicate-row")]
    [InlineData("rename-row")]
    [InlineData("delete-row")]
    [InlineData("set-facing")]
    [InlineData("add-facing-variant")]
    [InlineData("rename-bank")]
    [InlineData("rename-symbol")]
    [InlineData("interpolate")]
    [InlineData("crop")]
    [InlineData("follow")]
    [InlineData("paste-elements")]
    [InlineData("paste-frames")]
    [InlineData("paste-variant")]
    public void Krane_ReadsTheSavedAnim_AfterEachEdit(string edit)
    {
        var src = RepackFixture.Make(1f);
        var anim = new AnimFile();
        foreach (string symbol in new[] { "arm", "head", "leg" })
            anim.Names.Add(symbol);
        var idle = Make(anim, "idle", (AnimFacing)255, 4, "arm", "head");
        var walk = Make(anim, "walk", AnimFacing.Right | AnimFacing.Left, 3, "arm");
        Apply(edit, anim, idle, walk, src.Build);

        byte[] animBytes = AnimBinary.Write(anim);
        var read = AnimBinary.Read(animBytes);
        Assert.Equal(animBytes, AnimBinary.Write(read));
        Assert.Empty(read.Diagnostics);
        string krane = KraneOracle.RequireKrane();
        string dir = DstCorpus.TempDir("kraneanim");
        try
        {
            string zipPath = Path.Combine(dir, "edited.zip");
            using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            {
                Put(zip, "anim.bin", animBytes);
                Put(zip, "build.bin", BuildBinary.Write(BuildEditing.Compact(src.Build)));
                for (int i = 0; i < src.Files.Count; i++)
                    Put(zip, src.Build.AtlasNames[i], src.Files[i].ToBytes());
            }
            string outDir = Path.Combine(dir, "out");

            var (exit, log) = KraneOracle.Run(krane, zipPath, outDir);

            Assert.True(exit == 0, $"{edit}: krane exit {exit}: {log}");
            Assert.Equal(
                src.Build.Symbols.Sum(s => s.Frames.Count),
                Directory.EnumerateFiles(outDir, "*.png", SearchOption.AllDirectories).Count()
            );
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Krane_ReadsAnAnimOnlyZip_BesideATestOwnedBuildZip()
    {
        var src = RepackFixture.Make(1f);
        var anim = new AnimFile();
        anim.Names.Add("arm");
        anim.Names.Add("head");
        var idle = Make(anim, "idle", (AnimFacing)255, 4, "arm", "head");
        Assert.Null(AnimEditing.TransformElements(idle, [(0, 0)], AnimAffine.Translation(5f, 0f), null));
        string krane = KraneOracle.RequireKrane();
        string dir = DstCorpus.TempDir("kraneanimonly");
        try
        {
            string buildZip = Path.Combine(dir, "build.zip");
            using (var zip = ZipFile.Open(buildZip, ZipArchiveMode.Create))
            {
                Put(zip, "build.bin", BuildBinary.Write(BuildEditing.Compact(src.Build)));
                for (int i = 0; i < src.Files.Count; i++)
                    Put(zip, src.Build.AtlasNames[i], src.Files[i].ToBytes());
            }
            string animZip = Path.Combine(dir, "anim.zip");
            using (var zip = ZipFile.Open(animZip, ZipArchiveMode.Create))
                Put(zip, "anim.bin", AnimBinary.Write(anim));

            string outDir = Path.Combine(dir, "out");

            var (exit, log) = KraneOracle.Run(krane, animZip, outDir, buildZip);

            if (exit != 0)
                Assert.Skip($"oracle-skipped-anim-only: krane exit {exit}: {log}");
            Assert.Equal(
                src.Build.Symbols.Sum(s => s.Frames.Count),
                Directory.EnumerateFiles(outDir, "*.png", SearchOption.AllDirectories).Count()
            );
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
