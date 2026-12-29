using System.Globalization;
using Darkraise.Models.Polygons;

namespace Darkraise.Tests.Models.Polygons;

public sealed class PolygonFormatTests
{
    [Fact]
    public void ThePage_ExplainsEveryKeyTheReaderKnows()
    {
        (string Title, string[] Keys)[] tables =
        [
            ("Keys of the file", PolygonFormat.FileKeys),
            ("Keys of a material", PolygonFormat.MaterialKeys),
            ("Keys of a layer", PolygonFormat.LayerKeys),
            ("Keys of a mark", PolygonFormat.MarkKeys),
            ("Keys of a node", PolygonFormat.NodeKeys),
            ("Keys of a bone", PolygonFormat.BoneKeys),
            ("Keys of weights", PolygonFormat.WeightKeys),
            ("Keys of a clip", PolygonFormat.ClipKeys),
            ("Keys of a bone in a clip", PolygonFormat.MotionKeys),
            ("Keys of pictures", PolygonFormat.PictureKeys),
            ("Keys of a view", PolygonFormat.ViewKeys),
            ("Step soften", PolygonFormat.SoftenKeys),
            ("Keys of crease", PolygonFormat.CreaseKeys),
            ("Step evenNormals", PolygonFormat.EvenNormalsKeys),
            ("Step shade", PolygonFormat.ShadeKeys),
            ("Step reduce", PolygonFormat.ReduceKeys),
            ("Step split", PolygonFormat.SplitKeys),
            ("Step turn", PolygonFormat.TurnKeys),
            ("Step weld", PolygonFormat.WeldKeys),
            ("Step mend", PolygonFormat.MendKeys),
            ("Step turnOut", PolygonFormat.TurnOutKeys),
            ("Step keep", PolygonFormat.KeepKeys),
            ("Step unwrap", PolygonFormat.UnwrapKeys),
            ("Step bake", PolygonFormat.BakeKeys),
            ("Step place", PolygonFormat.PlaceKeys),
            ("Step bones", PolygonFormat.BonesKeys),
            ("Keys of an added bone", PolygonFormat.NewBoneKeys),
            ("Step cut", PolygonFormat.CutKeys),
            ("Step pose", PolygonFormat.PoseKeys),
            ("Keys of an aim", PolygonFormat.AimKeys),
            ("Step smooth", PolygonFormat.SmoothKeys),
            ("Step backs", PolygonFormat.BacksKeys),
            ("Step mark", PolygonFormat.MarkingKeys),
            ("Step skeleton", PolygonFormat.SkeletonKeys),
            ("Step weights", PolygonFormat.WeighingKeys),
            ("Step clip", PolygonFormat.ClipStepKeys),
            ("Step check", PolygonFormat.CheckKeys),
            ("Keys of a moment", PolygonFormat.MomentKeys),
            ("Step ground", PolygonFormat.GroundKeys),
            ("Step animate", PolygonFormat.AnimateKeys),
            ("A key of a pose", PolygonFormat.TypedKeys),
            ("A foot in a pose", PolygonFormat.PoseFootKeys),
        ];

        foreach ((string title, string[] keys) in tables)
            Assert.Equal(keys, KeysUnder(title));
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
    private static string[] KeysUnder(string title)
    {
        string[] lines = PolygonFormat.Page.ReplaceLineEndings("\n").Split('\n');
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
