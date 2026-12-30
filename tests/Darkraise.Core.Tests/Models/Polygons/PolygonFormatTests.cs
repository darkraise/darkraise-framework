using System.Globalization;
using System.Text;
using Darkraise.Models.Polygons;

namespace Darkraise.Tests.Models.Polygons;

public sealed class PolygonFormatTests
{
    [Fact]
    public void ThePage_ExplainsEveryKeyTheReaderKnows()
    {
        (string Page, string Title, string[] Keys)[] tables =
        [
            ("file", "Keys of the file", PolygonFormat.FileKeys),
            ("file", "Keys of a material", PolygonFormat.MaterialKeys),
            ("file", "Keys of a layer", PolygonFormat.LayerKeys),
            ("file", "Keys of a mark", PolygonFormat.MarkKeys),
            ("file", "Keys of a node", PolygonFormat.NodeKeys),
            ("file", "Keys of a bone", PolygonFormat.BoneKeys),
            ("file", "Keys of weights", PolygonFormat.WeightKeys),
            ("file", "Keys of a clip", PolygonFormat.ClipKeys),
            ("file", "Keys of a bone in a clip", PolygonFormat.MotionKeys),
            ("file", "Keys of pictures", PolygonFormat.PictureKeys),
            ("views", "Keys of a view", PolygonFormat.ViewKeys),
            ("soften", "Step soften", PolygonFormat.SoftenKeys),
            ("soften", "Keys of crease", PolygonFormat.CreaseKeys),
            ("evenNormals", "Step evenNormals", PolygonFormat.EvenNormalsKeys),
            ("shade", "Step shade", PolygonFormat.ShadeKeys),
            ("reduce", "Step reduce", PolygonFormat.ReduceKeys),
            ("split", "Step split", PolygonFormat.SplitKeys),
            ("turn", "Step turn", PolygonFormat.TurnKeys),
            ("weld", "Step weld", PolygonFormat.WeldKeys),
            ("mend", "Step mend", PolygonFormat.MendKeys),
            ("turnOut", "Step turnOut", PolygonFormat.TurnOutKeys),
            ("keep", "Step keep", PolygonFormat.KeepKeys),
            ("unwrap", "Step unwrap", PolygonFormat.UnwrapKeys),
            ("bake", "Step bake", PolygonFormat.BakeKeys),
            ("place", "Step place", PolygonFormat.PlaceKeys),
            ("bones", "Step bones", PolygonFormat.BonesKeys),
            ("bones", "Keys of an added bone", PolygonFormat.NewBoneKeys),
            ("cut", "Step cut", PolygonFormat.CutKeys),
            ("pose", "Step pose", PolygonFormat.PoseKeys),
            ("pose", "Keys of an aim", PolygonFormat.AimKeys),
            ("smooth", "Step smooth", PolygonFormat.SmoothKeys),
            ("backs", "Step backs", PolygonFormat.BacksKeys),
            ("mark", "Step mark", PolygonFormat.MarkingKeys),
            ("skeleton", "Step skeleton", PolygonFormat.SkeletonKeys),
            ("weights", "Step weights", PolygonFormat.WeighingKeys),
            ("clip", "Step clip", PolygonFormat.ClipStepKeys),
            ("check", "Step check", PolygonFormat.CheckKeys),
            ("views", "Keys of a moment", PolygonFormat.MomentKeys),
            ("ground", "Step ground", PolygonFormat.GroundKeys),
            ("animate", "Step animate", PolygonFormat.AnimateKeys),
            ("animate", "A key of a pose", PolygonFormat.TypedKeys),
            ("animate", "A foot in a pose", PolygonFormat.PoseFootKeys),
        ];

        foreach ((string page, string title, string[] keys) in tables)
            Assert.Equal(keys, KeysUnder(PolygonFormat.PageOf(page), title));
    }

    [Fact]
    public void EveryStepTheReaderKnows_HasItsPage()
    {
        Assert.Equal(PolygonMeshFile.StepNames.Order(StringComparer.Ordinal), PolygonFormat.Steps.Order(StringComparer.Ordinal));
        foreach (string step in PolygonFormat.Steps)
            Assert.StartsWith($"Step {step}: ", PolygonFormat.PageOf(step), StringComparison.Ordinal);
    }

    [Fact]
    public void ThePageOfAll_HoldsEveryPageOnce_AndNothingElse()
    {
        string rest = PolygonFormat.Page;
        foreach (string name in PolygonFormat.Names)
        {
            string page = PolygonFormat.PageOf(name);
            int at = rest.IndexOf(page, StringComparison.Ordinal);
            Assert.True(at >= 0, name);
            rest = rest.Remove(at, page.Length);
            Assert.DoesNotContain(page, rest, StringComparison.Ordinal);
        }
        Assert.Equal("", rest.Trim());
        Assert.Equal(PolygonFormat.Names.Count, PolygonFormat.Names.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void EveryWholeExample_StandsOnThePageOfItsJob()
    {
        Assert.Contains(PolygonFormat.Example, PolygonFormat.PageOf("soften"), StringComparison.Ordinal);
        Assert.Contains(PolygonFormat.ModelExample, PolygonFormat.PageOf("heavy"), StringComparison.Ordinal);
        Assert.Contains(PolygonFormat.GuardExample, PolygonFormat.PageOf("change"), StringComparison.Ordinal);
        Assert.Contains(PolygonFormat.TypedExample, PolygonFormat.PageOf("typing"), StringComparison.Ordinal);
        Assert.Contains(PolygonFormat.MovedExample, PolygonFormat.PageOf("moving"), StringComparison.Ordinal);
        Assert.Contains(PolygonFormat.RigExample, PolygonFormat.PageOf("rig"), StringComparison.Ordinal);
    }

    [Fact]
    public void TheShortPage_HasALineForEveryPage_AndAWholeExample()
    {
        string pages = PolygonFormat.Overview[PolygonFormat.Overview.IndexOf("Pages on the file", StringComparison.Ordinal)..];
        string[] lines = pages.ReplaceLineEndings("\n").Split('\n');

        foreach (string name in PolygonFormat.Names)
        {
            string line = Assert.Single(lines, line => line.StartsWith($"  {name} ", StringComparison.Ordinal));
            Assert.True(line[(name.Length + 2)..].Trim().Length > 10, line);
        }
        Assert.Contains(PolygonFormat.ModelExample, PolygonFormat.Overview, StringComparison.Ordinal);
    }

    [Fact]
    public void NoPage_IsLongerThanItMayBe()
    {
        Assert.True(Bytes(PolygonFormat.Overview) <= 6500, $"the short page has {Bytes(PolygonFormat.Overview)} bytes");
        foreach (string name in PolygonFormat.Names)
            Assert.True(Bytes(PolygonFormat.PageOf(name)) <= 7000, $"{name} has {Bytes(PolygonFormat.PageOf(name))} bytes");

        static int Bytes(string page) => Encoding.UTF8.GetByteCount(page.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void NoPage_SendsToALineThatStandsOnAnother()
    {
        // Each page is read by itself: "above" and "below" have to be on it.
        foreach (string name in PolygonFormat.Names)
            Assert.DoesNotContain("as above", PolygonFormat.PageOf(name), StringComparison.Ordinal);
        Assert.DoesNotContain("see below", PolygonFormat.PageOf("shade"), StringComparison.Ordinal);
    }

    [Fact]
    public void ThePageOfCheck_ExplainsEveryNumberOfTheFeetAndTheGround()
    {
        foreach (
            string word in (string[])["worstSlide", "worstAt", "strays", "depth", "lift", "lowest", "highest", "stretch", "seam"]
        )
            Assert.Contains($"\"{word}\"", PolygonFormat.PageOf("check"), StringComparison.Ordinal);
    }

    [Fact]
    public void APageThatIsNotThere_IsRefusedWithTheNearest()
    {
        ArgumentException refused = Assert.Throws<ArgumentException>(() => PolygonFormat.PageOf("sofen"));

        Assert.Contains("the nearest is 'soften'", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ThePage_NamesTheLimitsThatHold()
    {
        PolygonLimits limits = PolygonLimits.Default;

        Assert.Contains($"up to {limits.MaxUvLayers} layers; two numbers", PolygonFormat.Page, StringComparison.Ordinal);
        Assert.Contains($"up to {limits.MaxColourLayers} layers; four numbers", PolygonFormat.Page, StringComparison.Ordinal);
        Assert.Contains($"up to {limits.MaxBones}: the skeleton", PolygonFormat.Page, StringComparison.Ordinal);
        Assert.Contains($"\"bones\": … }}, …]; up to {limits.MaxClips}", PolygonFormat.Page, StringComparison.Ordinal);
        Assert.Contains($"1 to {limits.MaxFrames}; the first", PolygonFormat.Page, StringComparison.Ordinal);
        string frames = limits.MaxBoneFrames.ToString("N0", CultureInfo.InvariantCulture);
        Assert.Contains($"up to {frames} bones", PolygonFormat.Page, StringComparison.Ordinal);
        Assert.Contains($"Up to {limits.MaxMoments} in a file", PolygonFormat.Page, StringComparison.Ordinal);
        Assert.Contains($"up to {limits.MaxSteps}, done", PolygonFormat.Page, StringComparison.Ordinal);
        Assert.Contains($"1 to {limits.MaxLevels}; 1 when missing", PolygonFormat.Page, StringComparison.Ordinal);
        Assert.Contains($"1 to {limits.MaxRays}, how many", PolygonFormat.Page, StringComparison.Ordinal);
        Assert.Contains($"64 to {limits.MaxTexels}, a multiple of 4", PolygonFormat.Page, StringComparison.Ordinal);
        Assert.Contains($"up to {limits.MaxViews} pictures", PolygonFormat.Page, StringComparison.Ordinal);
        Assert.Contains($"a file has up to {limits.MaxPoses} poses", PolygonFormat.Page, StringComparison.Ordinal);
        Assert.Contains($"Up to {limits.MaxKept} are kept", PolygonFormat.Page, StringComparison.Ordinal);
    }

    [Fact]
    public void ThePage_NamesEveryMark_AndEveryBoneTheyMake()
    {
        string page = PolygonFormat.Page;
        string marks = page[page.IndexOf("Marks of the body", StringComparison.Ordinal)..];
        foreach (string mark in SkeletonStep.MarkNames)
            Assert.Contains(
                mark.Replace("Right", "", StringComparison.Ordinal)
                    .Replace("Left", "", StringComparison.Ordinal)
                    .Replace("Knuckle", "", StringComparison.Ordinal)
                    .Replace("Tip", "", StringComparison.Ordinal),
                marks,
                StringComparison.Ordinal
            );
        string bones = page[page.IndexOf("The bones: Hips", StringComparison.Ordinal)..];
        foreach ((string bone, _) in JointMarks.Body)
            Assert.Contains(
                bone.Replace("Right", "", StringComparison.Ordinal).Replace("Left", "", StringComparison.Ordinal),
                bones,
                StringComparison.Ordinal
            );
    }

    /// <summary>The first words of the lines that stand two spaces in, below a title and above the next empty line.</summary>
    private static string[] KeysUnder(string page, string title)
    {
        string[] lines = page.ReplaceLineEndings("\n").Split('\n');
        int start = Array.FindIndex(lines, line => line.StartsWith(title, StringComparison.Ordinal));
        Assert.True(start >= 0, title);
        return
        [
            .. lines[start..]
                .TakeWhile(line => line.Length > 0)
                .Where(line => line.StartsWith("  ", StringComparison.Ordinal) && line[2] != ' ')
                .Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0]),
        ];
    }
}
