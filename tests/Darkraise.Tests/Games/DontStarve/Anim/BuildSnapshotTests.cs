namespace Darkraise.Tests.Games.DontStarve.Anim;

using Darkraise.Games.DontStarve.Anim;

public class BuildSnapshotTests
{
    private static int Find(BuildFile build, string name) => build.Symbols.FindIndex(s => s.NameHash == KleiHash.Of(name));

    [Fact]
    public void RestoreInto_ReturnsTheBuildToTheCapturedBytes_AndCanBeUsedAgain()
    {
        var rig = new BuildEditKit.Rig();
        byte[] before = rig.BuildBytes();
        var snapshot = BuildSnapshot.Capture(rig.Build);

        for (int round = 0; round < 2; round++)
        {
            Assert.Null(BuildEditing.AddSymbol(rig.Build, "extra" + round, out _));
            Assert.Null(
                BuildEditing.AddFrame(rig.Build, rig.Pages, Find(rig.Build, "arm"), BuildEditKit.Image(8, 8, 3), 1f, out _)
            );
            Assert.Null(BuildEditing.Rename(rig.Build, Find(rig.Build, "head"), "chin"));
            BuildEditing.MovePivot(rig.Build, Find(rig.Build, "arm"), 0, 4f, 4f);
            Assert.Null(BuildEditing.RemoveFrame(rig.Build, rig.Pages, Find(rig.Build, "arm"), 1));
            rig.Build.AtlasNames.Add("atlas-1.tex");
            Assert.NotEqual(before, rig.BuildBytes());

            snapshot.RestoreInto(rig.Build);

            Assert.Equal(before, rig.BuildBytes());
        }
    }

    [Fact]
    public void Matches_HoldsForTheCapturedBuild_AndFailsAfterEachKindOfEdit()
    {
        var rig = new BuildEditKit.Rig();
        var snapshot = BuildSnapshot.Capture(rig.Build);
        Assert.True(snapshot.Matches(rig.Build));

        BuildEditing.MovePivot(rig.Build, Find(rig.Build, "arm"), 0, 0f, 0f);
        Assert.True(snapshot.Matches(rig.Build));

        var edits = new List<Action<BuildFile>>
        {
            b => BuildEditing.MovePivot(b, Find(b, "arm"), 0, 1f, 0f),
            b => b.Symbols[Find(b, "arm")].Frames[1].Duration = 9,
            b => b.Vertices[0] = b.Vertices[0] with { U = 0.5f },
            b => b.AtlasNames.Add("atlas-1.tex"),
            b => Assert.Null(BuildEditing.Rename(b, Find(b, "head"), "HEAD")),
            b => Assert.Null(BuildEditing.AddSymbol(b, "extra", out _)),
            b => b.Names.Present = !b.Names.Present,
        };
        foreach (var edit in edits)
        {
            edit(rig.Build);
            Assert.False(snapshot.Matches(rig.Build));
            snapshot.RestoreInto(rig.Build);
            Assert.True(snapshot.Matches(rig.Build));
        }
    }

    [Fact]
    public void RestoreInto_BringsBackAnAbsentNameTable()
    {
        var build = BuildBinaryTests.Sample(names: false);
        byte[] before = BuildBinary.Write(build);
        var snapshot = BuildSnapshot.Capture(build);
        Assert.Null(BuildEditing.AddSymbol(build, "head", out _));
        Assert.True(build.Names.Present);

        snapshot.RestoreInto(build);

        Assert.False(build.Names.Present);
        Assert.Equal(before, BuildBinary.Write(build));
    }
}
