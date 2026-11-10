namespace Darkraise.Tests.Games.DontStarve.Anim;

using Darkraise.Games.DontStarve.Anim;

public class BuildEditingModelTests
{
    private static BuildEditKit.Rig SortedRig()
    {
        var rig = new BuildEditKit.Rig();
        rig.Build.Symbols.Sort((a, b) => a.NameHash.CompareTo(b.NameHash));
        return rig;
    }

    private static BuildSymbolFrame AddAlias(BuildEditKit.Rig rig, BuildSymbolFrame of)
    {
        var alias = BuildEditKit.NewSymbol(rig.Build, "alias");
        var frame = new BuildSymbolFrame
        {
            FrameNumber = 0,
            Duration = 1,
            Width = of.Width,
            Height = of.Height,
            VertexStart = of.VertexStart,
            VertexCount = of.VertexCount,
        };
        alias.Frames.Add(frame);
        return frame;
    }

    // --- AddSymbol ---

    [Fact]
    public void AddSymbol_InsertsInAscendingHashOrder_AndRecordsTheName()
    {
        var rig = SortedRig();
        foreach (string name in new[] { "zeta", "alpha", "mid", "omega" })
        {
            Assert.Null(BuildEditing.AddSymbol(rig.Build, name, out int index));
            Assert.Equal(KleiHash.Of(name), rig.Build.Symbols[index].NameHash);
            Assert.Empty(rig.Build.Symbols[index].Frames);
        }
        Assert.Equal(rig.Build.Symbols.Select(s => s.NameHash).Order(), rig.Build.Symbols.Select(s => s.NameHash));
        Assert.True(rig.Build.Names.TryGetName(KleiHash.Of("zeta"), out string stored));
        Assert.Equal("zeta", stored);
    }

    [Theory]
    [InlineData("", "Enter a symbol name.")]
    [InlineData("   ", "Enter a symbol name.")]
    [InlineData("ARM", "A symbol named ARM already exists.")]
    public void AddSymbol_RefusesEmptyAndCollidingNames_AndChangesNothing(string name, string reason)
    {
        var rig = new BuildEditKit.Rig();
        byte[] before = rig.BuildBytes();

        Assert.Equal(reason, BuildEditing.AddSymbol(rig.Build, name, out int index));

        Assert.Equal(-1, index);
        Assert.Equal(before, rig.BuildBytes());
    }

    [Fact]
    public void AddSymbol_MakesAnAbsentNameTableAppear_ButRemoveSymbolDoesNot()
    {
        var build = new BuildFile { Name = "x" };
        build.Names.Present = false;
        build.Symbols.Add(new BuildSymbol { NameHash = KleiHash.Of("arm") });

        Assert.Null(BuildEditing.RemoveSymbol(build, [], 0));
        Assert.False(build.Names.Present);

        Assert.Null(BuildEditing.AddSymbol(build, "head", out _));
        Assert.True(build.Names.Present);
        Assert.Equal(new[] { "head" }, build.Names.Entries.Select(e => e.Value));
    }

    [Fact]
    public void AddSymbol_AfterRemovingTheSameName_StoresTheNewSpellingOnce()
    {
        var rig = new BuildEditKit.Rig();
        Assert.Null(BuildEditing.RemoveSymbol(rig.Build, rig.Pages, rig.IndexOf(rig.Head)));
        Assert.True(rig.Build.Names.TryGetName(KleiHash.Of("head"), out _));

        Assert.Null(BuildEditing.AddSymbol(rig.Build, "Head", out _));

        Assert.True(rig.Build.Names.TryGetName(KleiHash.Of("Head"), out string stored));
        Assert.Equal("Head", stored);
        Assert.Single(rig.Build.Names.Entries, e => e.Key == KleiHash.Of("Head"));
    }

    // --- Rename ---

    [Fact]
    public void Rename_ReplacesTheNameEntry_ReSortsTheSymbols_AndKeepsTheFrames()
    {
        var rig = SortedRig();
        uint oldHash = rig.Arm.NameHash;

        Assert.Null(BuildEditing.Rename(rig.Build, rig.IndexOf(rig.Arm), "zzz_arm"));

        Assert.Equal(KleiHash.Of("zzz_arm"), rig.Arm.NameHash);
        Assert.Contains(rig.Arm, rig.Build.Symbols);
        Assert.Equal(2, rig.Arm.Frames.Count);
        Assert.Equal(rig.Build.Symbols.Select(s => s.NameHash).Order(), rig.Build.Symbols.Select(s => s.NameHash));
        Assert.False(rig.Build.Names.TryGetName(oldHash, out _));
        Assert.Equal(new[] { "head", "zzz_arm" }, rig.Build.Names.Entries.Select(e => e.Value));
    }

    [Fact]
    public void Rename_ToACaseVariantOfItself_ChangesTheStoredNameOnly()
    {
        var rig = SortedRig();
        int index = rig.IndexOf(rig.Arm);
        uint hash = rig.Arm.NameHash;

        Assert.Null(BuildEditing.Rename(rig.Build, index, "ARM"));

        Assert.Equal((hash, index), (rig.Arm.NameHash, rig.IndexOf(rig.Arm)));
        Assert.True(rig.Build.Names.TryGetName(hash, out string stored));
        Assert.Equal("ARM", stored);
    }

    [Fact]
    public void Rename_ToTheCurrentName_ChangesNothing()
    {
        var rig = SortedRig();
        byte[] before = rig.BuildBytes();
        Assert.Null(BuildEditing.Rename(rig.Build, rig.IndexOf(rig.Arm), "arm"));
        Assert.Equal(before, rig.BuildBytes());
    }

    [Fact]
    public void Rename_RefusesEmptyAndCollidingNames_AndChangesNothing()
    {
        var rig = SortedRig();
        byte[] before = rig.BuildBytes();
        int head = rig.IndexOf(rig.Head);

        Assert.Equal("Enter a symbol name.", BuildEditing.Rename(rig.Build, head, " "));
        Assert.Equal("A symbol named ARM already exists.", BuildEditing.Rename(rig.Build, head, "ARM"));

        Assert.Equal(before, rig.BuildBytes());
    }

    [Fact]
    public void Rename_OnABuildWithoutANameTable_MakesTheTableHoldTheNewNameOnly()
    {
        var build = new BuildFile { Name = "x" };
        build.Names.Present = false;
        build.Symbols.Add(new BuildSymbol { NameHash = KleiHash.Of("arm") });

        Assert.Null(BuildEditing.Rename(build, 0, "leg"));

        Assert.True(build.Names.Present);
        Assert.Equal(new[] { "leg" }, build.Names.Entries.Select(e => e.Value));
    }

    [Fact]
    public void Rename_KeepsTheOldEntryWhileAnotherSymbolStillHasThatHash()
    {
        var build = new BuildFile { Name = "x" };
        uint hash = KleiHash.Of("arm");
        build.Symbols.Add(new BuildSymbol { NameHash = hash });
        build.Symbols.Add(new BuildSymbol { NameHash = hash });
        build.Names.AddRaw(hash, "arm");

        Assert.Null(BuildEditing.Rename(build, 0, "other"));

        Assert.True(build.Names.TryGetName(hash, out _));
        Assert.True(build.Names.TryGetName(KleiHash.Of("other"), out _));
    }

    // --- RemoveSymbol / RemoveFrame ---

    [Fact]
    public void RemoveSymbol_ClearsItsPixelsExceptThoseAnotherFrameCovers_AndLeavesNamesAndVertices()
    {
        var rig = new BuildEditKit.Rig();
        var dee = BuildEditKit.NewSymbol(rig.Build, "dee");
        BuildEditKit.AddFrame(rig.Build, dee, 0, 1, 0, 0, 16, 16, 1f, new KitQuad(0, 64, 64, 8, 0, 16, 16));
        byte[] covered = BuildEditKit.Rect(rig.Pages[0], 8, 0, 16, 16),
            headBefore = BuildEditKit.Rect(rig.Pages[0], 0, 32, 32, 16);
        int vertices = rig.Build.Vertices.Count,
            names = rig.Build.Names.Entries.Count;

        Assert.Null(BuildEditing.RemoveSymbol(rig.Build, rig.Pages, rig.IndexOf(rig.Arm)));

        Assert.DoesNotContain(rig.Arm, rig.Build.Symbols);
        Assert.Equal(covered, BuildEditKit.Rect(rig.Pages[0], 8, 0, 16, 16));
        Assert.True(BuildEditKit.Rect(rig.Pages[0], 0, 0, 8, 16).All(b => b == 0));
        Assert.True(BuildEditKit.Rect(rig.Pages[0], 24, 0, 8, 16).All(b => b == 0));
        Assert.Equal(headBefore, BuildEditKit.Rect(rig.Pages[0], 0, 32, 32, 16));
        Assert.Equal(vertices, rig.Build.Vertices.Count);
        Assert.Equal(names, rig.Build.Names.Entries.Count);
    }

    [Fact]
    public void RemoveFrame_ClearsItsPixels_AndKeepsTheSymbol()
    {
        var rig = new BuildEditKit.Rig();
        byte[] arm1 = BuildEditKit.Rect(rig.Pages[0], 16, 0, 16, 16);

        Assert.Null(BuildEditing.RemoveFrame(rig.Build, rig.Pages, rig.IndexOf(rig.Arm), 0));

        Assert.Equal(new[] { rig.Arm1 }, rig.Arm.Frames);
        Assert.True(BuildEditKit.Rect(rig.Pages[0], 0, 0, 16, 16).All(b => b == 0));
        Assert.Equal(arm1, BuildEditKit.Rect(rig.Pages[0], 16, 0, 16, 16));
    }

    [Fact]
    public void RemoveFrame_KeepsPixelsThatASharedVertexRangeStillDraws()
    {
        var rig = new BuildEditKit.Rig();
        var alias = AddAlias(rig, rig.Arm0);
        var aliasBefore = BuildFrameImage.Extract(rig.Build, alias, rig.Pages, 1f).Premultiplied;

        Assert.Null(BuildEditing.RemoveFrame(rig.Build, rig.Pages, rig.IndexOf(rig.Arm), 0));

        Assert.Equal(aliasBefore, BuildFrameImage.Extract(rig.Build, alias, rig.Pages, 1f).Premultiplied);
    }

    // --- AddFrame ---

    [Theory]
    [InlineData(1u, 1u, 1u, 2u)]
    [InlineData(3u, 1u, 3u, 4u)]
    [InlineData(3u, 5u, 0u, 6u)]
    public void AddFrame_NumbersAfterTheEndOfTheFarthestRange_AndUsesTheDefaults(
        uint duration0,
        uint number1,
        uint duration1,
        uint expected
    )
    {
        var rig = new BuildEditKit.Rig();
        rig.Arm0.Duration = duration0;
        rig.Arm1.FrameNumber = number1;
        rig.Arm1.Duration = duration1;
        var image = BuildEditKit.Image(12, 8, 30);

        Assert.Null(BuildEditing.AddFrame(rig.Build, rig.Pages, rig.IndexOf(rig.Arm), image, 1f, out int frameIndex));

        var frame = rig.Arm.Frames[frameIndex];
        Assert.Equal(2, frameIndex);
        Assert.Equal(
            (expected, 1u, 0f, 0f, 12f, 8f),
            (frame.FrameNumber, frame.Duration, frame.X, frame.Y, frame.Width, frame.Height)
        );
        Assert.True(frame.VertexCount > 0);
        Assert.Equal(image.Premultiplied, BuildFrameImage.Extract(rig.Build, frame, rig.Pages, 1f).Premultiplied);
    }

    [Fact]
    public void AddFrame_OnAScaledBuild_StoresOnScreenSizes()
    {
        var build = new BuildFile { Name = "half" };
        List<BuildPagePixels> pages = [BuildEditKit.BlankPage(64, 64)];
        BuildEditKit.PutFrame(build, pages, BuildEditKit.NewSymbol(build, "s"), 0, 0, 0, 0, 20, 10, 1, 0.5f);
        var image = BuildEditKit.Image(12, 10, 4);

        Assert.Null(BuildEditing.AddFrame(build, pages, 0, image, 0.5f, out int frameIndex));

        var frame = build.Symbols[0].Frames[frameIndex];
        Assert.Equal((1u, 24f, 20f), (frame.FrameNumber, frame.Width, frame.Height));
        Assert.Equal(image.Premultiplied, BuildFrameImage.Extract(build, frame, pages, 0.5f).Premultiplied);
    }

    [Fact]
    public void AddFrame_WithNoRoom_RefusesWithTheNoRoomText_AndChangesNothing()
    {
        var (build, pages) = BuildEditKit.FullPage();
        byte[] buildBefore = BuildBinary.Write(build),
            pageBefore = (byte[])pages[0].Premultiplied.Clone();

        string? reason = BuildEditing.AddFrame(build, pages, 0, BuildEditKit.Image(24, 24, 1), 1f, out int frameIndex);

        Assert.Equal("No room for a 24 × 24 image on this build's pages.", reason);
        Assert.Equal(-1, frameIndex);
        Assert.Equal(buildBefore, BuildBinary.Write(build));
        Assert.Equal(pageBefore, pages[0].Premultiplied);
    }

    // --- SetFrameRange ---

    [Fact]
    public void SetFrameRange_RefusesAnOverlap_NamingBothFrames_AndChangesNothing()
    {
        var rig = new BuildEditKit.Rig();
        rig.Arm1.FrameNumber = 3;
        rig.Arm1.Duration = 2;
        byte[] before = rig.BuildBytes();
        int arm = rig.IndexOf(rig.Arm);

        Assert.Equal("Frame 2 would overlap frame 3 of this symbol.", BuildEditing.SetFrameRange(rig.Build, arm, 0, 2, 2));
        Assert.Equal("Frame 0 would overlap frame 3 of this symbol.", BuildEditing.SetFrameRange(rig.Build, arm, 0, 0, 4));

        Assert.Equal(before, rig.BuildBytes());
    }

    [Fact]
    public void SetFrameRange_RefusesAZeroDuration_ButKeepsAStoredZero()
    {
        var rig = new BuildEditKit.Rig();
        rig.Arm1.Duration = 0;
        int arm = rig.IndexOf(rig.Arm);

        Assert.Equal("Duration must be 1 or more.", BuildEditing.SetFrameRange(rig.Build, arm, 0, 0, 0));
        Assert.Equal(1u, rig.Arm0.Duration);

        Assert.Null(BuildEditing.SetFrameRange(rig.Build, arm, 1, 7, 0));
        Assert.Equal((7u, 0u), (rig.Arm1.FrameNumber, rig.Arm1.Duration));
    }

    [Fact]
    public void SetFrameRange_KeepsFramesInAscendingNumberOrder_AndAllowsAdjacentRanges()
    {
        var rig = new BuildEditKit.Rig();
        int arm = rig.IndexOf(rig.Arm);

        Assert.Null(BuildEditing.SetFrameRange(rig.Build, arm, 0, 5, 1));
        Assert.Equal(new uint[] { 1, 5 }, rig.Arm.Frames.Select(f => f.FrameNumber));
        Assert.Same(rig.Arm0, rig.Arm.Frames[1]);

        Assert.Null(BuildEditing.SetFrameRange(rig.Build, arm, 1, 2, 1));
        Assert.Equal(new uint[] { 1, 2 }, rig.Arm.Frames.Select(f => f.FrameNumber));
    }

    [Fact]
    public void SetFrameRange_WithTheCurrentValues_ChangesNothing()
    {
        var rig = new BuildEditKit.Rig();
        byte[] before = rig.BuildBytes();
        Assert.Null(BuildEditing.SetFrameRange(rig.Build, rig.IndexOf(rig.Arm), 0, 0, 1));
        Assert.Equal(before, rig.BuildBytes());
    }

    // --- MovePivot ---

    [Fact]
    public void MovePivot_SubtractsTheDeltaFromTheStoredPivotAndEveryVertexOfTheFrame()
    {
        var rig = new BuildEditKit.Rig();
        var before = rig.Build.Vertices.ToList();
        int start = (int)rig.Arm0.VertexStart,
            count = (int)rig.Arm0.VertexCount;

        BuildEditing.MovePivot(rig.Build, rig.IndexOf(rig.Arm), 0, 2.5f, -1f);

        Assert.Equal((0.5f, -1f), (rig.Arm0.X, rig.Arm0.Y));
        Assert.Equal((16f, 16f), (rig.Arm0.Width, rig.Arm0.Height));
        Assert.Equal(before.Count, rig.Build.Vertices.Count);
        for (int i = 0; i < before.Count; i++)
        {
            var expected =
                i >= start && i < start + count ? before[i] with { X = before[i].X - 2.5f, Y = before[i].Y + 1f } : before[i];
            Assert.Equal(expected, rig.Build.Vertices[i]);
        }
    }

    [Fact]
    public void MovePivot_OnAFrameWithSharedQuads_MovesACopyAndLeavesTheOtherFrameAlone()
    {
        var rig = new BuildEditKit.Rig();
        var alias = AddAlias(rig, rig.Arm1);
        var original = rig.Build.Vertices.Skip((int)rig.Arm1.VertexStart).Take((int)rig.Arm1.VertexCount).ToList();
        uint oldStart = rig.Arm1.VertexStart;
        int count = rig.Build.Vertices.Count;

        BuildEditing.MovePivot(rig.Build, rig.IndexOf(rig.Arm), 1, 2f, 0f);

        Assert.Equal((oldStart, 6u), (alias.VertexStart, alias.VertexCount));
        Assert.Equal(original, rig.Build.Vertices.Skip((int)oldStart).Take(6));
        Assert.Equal((uint)count, rig.Arm1.VertexStart);
        Assert.Equal(count + 6, rig.Build.Vertices.Count);
        Assert.Equal(original.Select(v => v with { X = v.X - 2f }), rig.Build.Vertices.Skip(count));
    }

    [Fact]
    public void MovePivot_OnAFrameWithItsOwnQuads_AppendsNothing()
    {
        var rig = new BuildEditKit.Rig();
        int count = rig.Build.Vertices.Count;
        uint start = rig.Head0.VertexStart;

        BuildEditing.MovePivot(rig.Build, rig.IndexOf(rig.Head), 0, 1f, 1f);

        Assert.Equal(count, rig.Build.Vertices.Count);
        Assert.Equal(start, rig.Head0.VertexStart);
    }

    [Fact]
    public void MovePivot_PutsTheNewPivotPointOfTheImageOnTheSymbolsOrigin()
    {
        var build = new BuildFile { Name = "p" };
        List<BuildPagePixels> pages = [BuildEditKit.BlankPage(16, 16)];
        BuildEditKit.PutFrame(build, pages, BuildEditKit.NewSymbol(build, "mark"), 0, 0, 4, 4, 8, 8, 1);
        BuildEditKit.Fill(pages[0], 4, 4, 8, 8, 10, 20, 30, 255);
        BuildEditKit.Fill(pages[0], 4 + 5, 4 + 4, 1, 1, 255, 0, 255, 255);

        // The pivot starts at the image centre (4, 4); one unit right puts it on the marker pixel (5, 4).
        BuildEditing.MovePivot(build, 0, 0, 1f, 0f);

        var render = BuildEditKit.RenderFrame(build, pages, "mark");
        int at = -1;
        for (int i = 0; i < render.Width * render.Height && at < 0; i++)
            if (
                render.Bgra[i * 4] == 255
                && render.Bgra[i * 4 + 1] == 0
                && render.Bgra[i * 4 + 2] == 255
                && render.Bgra[i * 4 + 3] == 255
            )
                at = i;
        Assert.True(at >= 0, "the marker pixel was not drawn");
        Assert.Equal((render.OriginX, render.OriginY), (at % render.Width, at / render.Width));
    }

    [Fact]
    public void FrameAndSymbolIndexesOutOfRange_Throw()
    {
        var rig = new BuildEditKit.Rig();
        Assert.Throws<ArgumentOutOfRangeException>(() => BuildEditing.MovePivot(rig.Build, 9, 0, 1f, 1f));
        Assert.Throws<ArgumentOutOfRangeException>(() => BuildEditing.MovePivot(rig.Build, 0, 9, 1f, 1f));
        Assert.Throws<ArgumentOutOfRangeException>(() => BuildEditing.SetFrameRange(rig.Build, 0, 9, 1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => BuildEditing.RemoveFrame(rig.Build, rig.Pages, 0, 9));
        Assert.Throws<ArgumentOutOfRangeException>(() => BuildEditing.RemoveSymbol(rig.Build, rig.Pages, 9));
        Assert.Throws<ArgumentOutOfRangeException>(() => BuildEditing.Rename(rig.Build, 9, "x"));
    }
}
