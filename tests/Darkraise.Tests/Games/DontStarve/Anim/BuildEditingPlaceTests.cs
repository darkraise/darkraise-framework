namespace Darkraise.Tests.Games.DontStarve.Anim;

using Darkraise.Games.DontStarve.Anim;

public class BuildEditingPlaceTests
{
    private static readonly byte[] Zero16x16 = new byte[16 * 16 * 4];

    [Fact]
    public void ImageEqualToTheStoredFrame_ChangesNothing()
    {
        var rig = new BuildEditKit.Rig();
        var stored = BuildFrameImage.Extract(rig.Build, rig.Arm1, rig.Pages, 1f);
        byte[] build = rig.BuildBytes(),
            page = rig.PageBytes();

        var result = BuildEditing.PlaceFrame(rig.Build, rig.Pages, 0, 1, stored, 1f);

        Assert.Equal(new PlaceResult(PlaceKind.Unchanged, 0, 16, 0), result);
        Assert.Equal(build, rig.BuildBytes());
        Assert.Equal(page, rig.PageBytes());
    }

    [Fact]
    public void SameSizeNewPixels_StayAtTheFramesOrigin_AndTouchNothingElse()
    {
        var rig = new BuildEditKit.Rig();
        byte[] armBefore = BuildEditKit.Rect(rig.Pages[0], 16, 0, 16, 16),
            headBefore = BuildEditKit.Rect(rig.Pages[0], 0, 32, 32, 16);
        int vertexCount = rig.Build.Vertices.Count;
        uint headStart = rig.Head0.VertexStart,
            armStart = rig.Arm1.VertexStart;
        var image = BuildEditKit.Image(16, 16, 99);

        var result = BuildEditing.PlaceFrame(rig.Build, rig.Pages, 0, 0, image, 1f);

        Assert.Equal(new PlaceResult(PlaceKind.InPlace, 0, 0, 0), result);
        Assert.Equal(image.Premultiplied, BuildEditKit.Rect(rig.Pages[0], 0, 0, 16, 16));
        Assert.Equal(armBefore, BuildEditKit.Rect(rig.Pages[0], 16, 0, 16, 16));
        Assert.Equal(headBefore, BuildEditKit.Rect(rig.Pages[0], 0, 32, 32, 16));
        Assert.Equal(((uint)vertexCount, 6u), (rig.Arm0.VertexStart, rig.Arm0.VertexCount));
        Assert.Equal(vertexCount + 6, rig.Build.Vertices.Count);
        Assert.Equal((headStart, armStart), (rig.Head0.VertexStart, rig.Arm1.VertexStart));
        Assert.Equal((3f, -2f), (rig.Arm0.X, rig.Arm0.Y));
        Assert.Equal((16f, 16f), (rig.Arm0.Width, rig.Arm0.Height));
        Assert.Equal((0f, 1f), (rig.Build.Vertices[vertexCount].U, rig.Build.Vertices[vertexCount].V));
        Assert.Equal(image.Premultiplied, BuildFrameImage.Extract(rig.Build, rig.Arm0, rig.Pages, 1f).Premultiplied);
    }

    [Fact]
    public void LargerImageThatFitsAroundTheOrigin_GrowsInPlace()
    {
        var rig = new BuildEditKit.Rig();
        var image = BuildEditKit.Image(24, 20, 7);

        var result = BuildEditing.PlaceFrame(rig.Build, rig.Pages, 0, 1, image, 1f);

        Assert.Equal(new PlaceResult(PlaceKind.InPlace, 0, 16, 0), result);
        Assert.Equal((24f, 20f), (rig.Arm1.Width, rig.Arm1.Height));
        Assert.Equal(image.Premultiplied, BuildEditKit.Rect(rig.Pages[0], 16, 0, 24, 20));
    }

    [Fact]
    public void SmallerImage_ClearsTheOldPixelsItNoLongerCovers()
    {
        var rig = new BuildEditKit.Rig();
        var image = BuildEditKit.Image(8, 8, 5);

        var result = BuildEditing.PlaceFrame(rig.Build, rig.Pages, 0, 1, image, 1f);

        Assert.Equal(new PlaceResult(PlaceKind.InPlace, 0, 16, 0), result);
        Assert.Equal(image.Premultiplied, BuildEditKit.Rect(rig.Pages[0], 16, 0, 8, 8));
        Assert.True(BuildEditKit.Rect(rig.Pages[0], 24, 0, 8, 16).All(b => b == 0));
        Assert.True(BuildEditKit.Rect(rig.Pages[0], 16, 8, 8, 8).All(b => b == 0));
    }

    [Fact]
    public void FrameOffTheFourPixelGrid_StaysWhereItIs()
    {
        var build = new BuildFile { Name = "off" };
        List<BuildPagePixels> pages = [BuildEditKit.BlankPage(64, 64)];
        BuildEditKit.PutFrame(build, pages, BuildEditKit.NewSymbol(build, "s"), 0, 0, 2, 6, 14, 10, 1);
        var image = BuildEditKit.Image(14, 10, 2);

        var result = BuildEditing.PlaceFrame(build, pages, 0, 0, image, 1f);

        Assert.Equal(new PlaceResult(PlaceKind.InPlace, 0, 2, 6), result);
        Assert.Equal(image.Premultiplied, BuildEditKit.Rect(pages[0], 2, 6, 14, 10));
    }

    [Fact]
    public void GrowingIntoABlockANeighbourDrawsFrom_GoesToFreeSpace()
    {
        var build = new BuildFile { Name = "grow" };
        List<BuildPagePixels> pages = [BuildEditKit.BlankPage(64, 64)];
        var symbol = BuildEditKit.NewSymbol(build, "s");
        BuildEditKit.PutFrame(build, pages, symbol, 0, 0, 0, 0, 14, 8, 1);
        BuildEditKit.PutFrame(build, pages, symbol, 1, 0, 18, 0, 8, 8, 2);
        byte[] neighbour = BuildEditKit.Rect(pages[0], 16, 0, 12, 8);

        // 17 wide reaches column 16, inside the block (16..19) that the neighbour at x 18 draws from; no pixel overlaps.
        var result = BuildEditing.PlaceFrame(build, pages, 0, 0, BuildEditKit.Image(17, 8, 3), 1f);

        Assert.Equal(PlaceKind.FreeSpace, result?.Kind);
        Assert.Equal(neighbour, BuildEditKit.Rect(pages[0], 16, 0, 12, 8));
    }

    [Fact]
    public void ImageThatWouldCoverANeighbour_GoesToFreeSpace_AndTheOldAreaIsCleared()
    {
        var rig = new BuildEditKit.Rig();
        byte[] armBefore = BuildEditKit.Rect(rig.Pages[0], 16, 0, 16, 16),
            headBefore = BuildEditKit.Rect(rig.Pages[0], 0, 32, 32, 16);
        var image = BuildEditKit.Image(24, 16, 9);

        var result = BuildEditing.PlaceFrame(rig.Build, rig.Pages, 0, 0, image, 1f);

        Assert.Equal(new PlaceResult(PlaceKind.FreeSpace, 0, 32, 0), result);
        Assert.Equal(image.Premultiplied, BuildEditKit.Rect(rig.Pages[0], 32, 0, 24, 16));
        Assert.Equal(Zero16x16, BuildEditKit.Rect(rig.Pages[0], 0, 0, 16, 16));
        Assert.Equal(armBefore, BuildEditKit.Rect(rig.Pages[0], 16, 0, 16, 16));
        Assert.Equal(headBefore, BuildEditKit.Rect(rig.Pages[0], 0, 32, 32, 16));
        Assert.Equal(0.5f, rig.Build.Vertices[(int)rig.Arm0.VertexStart].U);
        Assert.Equal((3f, -2f), (rig.Arm0.X, rig.Arm0.Y));
        Assert.Equal((24f, 16f), (rig.Arm0.Width, rig.Arm0.Height));
        Assert.Equal(image.Premultiplied, BuildFrameImage.Extract(rig.Build, rig.Arm0, rig.Pages, 1f).Premultiplied);
    }

    [Fact]
    public void FrameSharingItsQuadsWithAnotherFrame_GetsItsOwnRange_AndTheSharedPixelsStay()
    {
        var rig = new BuildEditKit.Rig();
        var alias = BuildEditKit.NewSymbol(rig.Build, "alias");
        var shared = new BuildSymbolFrame
        {
            FrameNumber = 0,
            Duration = 1,
            Width = 16,
            Height = 16,
            VertexStart = rig.Arm1.VertexStart,
            VertexCount = rig.Arm1.VertexCount,
        };
        alias.Frames.Add(shared);
        byte[] armBefore = BuildEditKit.Rect(rig.Pages[0], 16, 0, 16, 16);
        var aliasBefore = BuildFrameImage.Extract(rig.Build, shared, rig.Pages, 1f).Premultiplied;
        uint oldStart = rig.Arm1.VertexStart;
        var image = BuildEditKit.Image(16, 16, 50);

        var result = BuildEditing.PlaceFrame(rig.Build, rig.Pages, 0, 1, image, 1f);

        Assert.Equal(new PlaceResult(PlaceKind.FreeSpace, 0, 32, 0), result);
        Assert.Equal(armBefore, BuildEditKit.Rect(rig.Pages[0], 16, 0, 16, 16));
        Assert.Equal((oldStart, 6u), (shared.VertexStart, shared.VertexCount));
        Assert.NotEqual(oldStart, rig.Arm1.VertexStart);
        Assert.Equal(aliasBefore, BuildFrameImage.Extract(rig.Build, shared, rig.Pages, 1f).Premultiplied);
        Assert.Equal(image.Premultiplied, BuildFrameImage.Extract(rig.Build, rig.Arm1, rig.Pages, 1f).Premultiplied);
    }

    [Fact]
    public void NoRoom_ReturnsNull_AndChangesNeitherTheBuildNorThePages()
    {
        var (build, pages) = BuildEditKit.FullPage();
        byte[] buildBefore = BuildBinary.Write(build),
            pageBefore = (byte[])pages[0].Premultiplied.Clone();

        var result = BuildEditing.PlaceFrame(build, pages, 0, 0, BuildEditKit.Image(24, 24, 8), 1f);

        Assert.Null(result);
        Assert.Equal(buildBefore, BuildBinary.Write(build));
        Assert.Equal(pageBefore, pages[0].Premultiplied);
    }

    [Fact]
    public void FrameWithoutQuads_IsPlacedInFreeSpace()
    {
        var rig = new BuildEditKit.Rig();
        var fresh = new BuildSymbolFrame { FrameNumber = 5, Duration = 1 };
        rig.Arm.Frames.Add(fresh);
        var image = BuildEditKit.Image(12, 10, 21);

        var result = BuildEditing.PlaceFrame(rig.Build, rig.Pages, 0, 2, image, 1f);

        Assert.Equal(new PlaceResult(PlaceKind.FreeSpace, 0, 32, 0), result);
        Assert.Equal((12f, 10f), (fresh.Width, fresh.Height));
        Assert.Equal(image.Premultiplied, BuildFrameImage.Extract(rig.Build, fresh, rig.Pages, 1f).Premultiplied);
    }

    [Fact]
    public void AtHalfScale_StoredWidthAndHeightAreOnScreenUnits_AndTheQuadsSpanThem()
    {
        var build = new BuildFile { Name = "half" };
        List<BuildPagePixels> pages = [BuildEditKit.BlankPage(64, 64)];
        var frame = BuildEditKit.PutFrame(build, pages, BuildEditKit.NewSymbol(build, "s"), 0, 0, 0, 0, 20, 10, 1, 0.5f);
        Assert.Equal((40f, 20f), (frame.Width, frame.Height));
        var image = BuildEditKit.Image(12, 10, 4);

        var result = BuildEditing.PlaceFrame(build, pages, 0, 0, image, 0.5f);

        Assert.Equal(new PlaceResult(PlaceKind.InPlace, 0, 0, 0), result);
        Assert.Equal((24f, 20f), (frame.Width, frame.Height));
        var verts = build.Vertices.Skip((int)frame.VertexStart).Take((int)frame.VertexCount).ToList();
        Assert.Equal(24f, verts.Max(v => v.X) - verts.Min(v => v.X));
        Assert.Equal(20f, verts.Max(v => v.Y) - verts.Min(v => v.Y));
        Assert.Equal(image.Premultiplied, BuildFrameImage.Extract(build, frame, pages, 0.5f).Premultiplied);
    }

    [Fact]
    public void BadArguments_Throw()
    {
        var rig = new BuildEditKit.Rig();
        var image = BuildEditKit.Image(4, 4, 1);
        Assert.Throws<ArgumentOutOfRangeException>(() => BuildEditing.PlaceFrame(rig.Build, rig.Pages, 5, 0, image, 1f));
        Assert.Throws<ArgumentOutOfRangeException>(() => BuildEditing.PlaceFrame(rig.Build, rig.Pages, 0, 9, image, 1f));
        Assert.Throws<ArgumentOutOfRangeException>(() => BuildEditing.PlaceFrame(rig.Build, rig.Pages, 0, 0, image, 0f));
        Assert.Throws<ArgumentException>(() =>
            BuildEditing.PlaceFrame(rig.Build, rig.Pages, 0, 0, new FramePixels(4, 4, new byte[8]), 1f)
        );
        Assert.Throws<InvalidOperationException>(() =>
            BuildEditing.PlaceFrame(rig.Build, new BuildPagePixels?[] { null }, 0, 0, image, 1f)
        );
    }
}
