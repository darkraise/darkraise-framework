using Darkraise.Imaging;
using Darkraise.Models;
using Darkraise.Models.Building;
using Darkraise.Tests.Models.Building;

namespace Darkraise.Tests.Models.Rigging;

/// <summary>What is wrong with the bones of a file, or with how a part follows them, is told at its place.</summary>
public sealed class RigFileTests
{
    private const string Hips = """ "hips": { "from": [0, 0, 120], "to": [0, 0, 100] } """;
    private const string Bones = Hips + """, "thigh.L": { "from": [9, 0, 120], "to": [9, 0, 160], "parent": "hips" } """;
    private const string Tube = """ "shape": "tube", "path": [[0, 0, 100, 8], [0, 0, 160, 8]] """;
    private const string Melt =
        """ "shape": "melt", "pieces": [{ "shape": "tube", "path": [[0, 0, 100, 8], [0, 0, 160, 8]] }] """;

    [Theory]
    [InlineData("", "rig: ", "no bone")]
    [InlineData(""" "a": 1 """, "rig.a: ", "an object")]
    [InlineData(""" "a": { "from": [0, 0, 1] } """, "rig.a: ", "'to' is missing")]
    [InlineData(""" "a": { "from": [0, 0, 1], "to": [0, 0, 1] } """, "rig.a.to: ", "the same point")]
    [InlineData(""" "a": { "from": [0, 0, 1], "to": [0, 0, 2], "hangs": 1 } """, "rig.a.hangs: ", "'hang'")]
    [InlineData(""" "a": { "from": [0, 0, 1], "to": [0, 0, 2], "hang": 2 } """, "rig.a.hang: ", "0 to 1")]
    [InlineData(""" "a": { "from": [0, 0, 1], "to": [0, 0, 2], "ring": 2 } """, "rig.a.ring: ", "3 to 32")]
    [InlineData(""" "a": { "from": [-1, 0, 1], "to": [0, 0, 2], "ring": 3 } """, "rig.a.from: ", "from the middle")]
    [InlineData(""" "a.L": { "from": [1, 0, 1], "to": [1, 0, 2], "ring": 3 } """, "rig.a.L.ring: ", "no side")]
    [InlineData(""" "a.R": { "from": [1, 0, 1], "to": [1, 0, 2] } """, "rig.a.R: ", "'a.L'")]
    [InlineData(""" "": { "from": [1, 0, 1], "to": [1, 0, 2] } """, "rig.: ", "1 to 100 letters")]
    [InlineData(Hips + """, "a": { "from": [0, 0, 1], "to": [0, 0, 2], "parent": "hip" } """, "rig.a.parent: ", "'hips'")]
    [InlineData(
        Hips
            + """, "s": { "from": [1, 0, 1], "to": [1, 0, 2], "ring": 3 }, "a": { "from": [0, 0, 1], "to": [0, 0, 2], "parent": "s" } """,
        "rig.a.parent: ",
        "'s.0'"
    )]
    [InlineData(
        """
            "a": { "from": [0, 0, 1], "to": [0, 0, 2], "parent": "c" },
            "b": { "from": [0, 0, 1], "to": [0, 0, 2], "parent": "a" },
            "c": { "from": [0, 0, 1], "to": [0, 0, 2], "parent": "b" }
            """,
        "rig.a.parent: ",
        "circle"
    )]
    [InlineData(
        """ "s.0": { "from": [0, 0, 1], "to": [0, 0, 2] }, "s": { "from": [1, 0, 1], "to": [1, 0, 2], "ring": 3 } """,
        "rig.s: ",
        "'s.0'"
    )]
    public void AWrongBone_IsNamedWithItsPlace(string rig, string place, string says) =>
        Refused(RiggedFigure.Text(rig, $$"""{ "name": "a", {{Tube}}, "bones": "hips" }"""), place, says);

    [Theory]
    [InlineData(Tube, "\"hip\"", "", "'hips'")]
    [InlineData(Tube, "1", "", "a list")]
    [InlineData(Tube, "[]", "", "1 to 33")]
    [InlineData(Tube, """[{ "to": "hips" }]""", "[0]", "begins with the name")]
    [InlineData(Tube, """["hips", {}]""", "[1]", "'to' is missing")]
    [InlineData(Tube, """["hips", { "to": "thigh" }]""", "[1].to", "'thigh.L'")]
    [InlineData(Tube, """["hips", { "to": "thigh.L", "row": {} }]""", "[1].row", "'rows'")]
    [InlineData(Tube, """["hips", { "to": "thigh.L", "rows": { "1": 2 } }]""", "[1].rows.1", "0 to 1")]
    [InlineData(Tube, """["hips", { "to": "thigh.L", "table": { "0": [2] } }]""", "[1].table.0[0]", "0 to 1")]
    [InlineData(Melt, """["hips", { "to": "thigh.L", "across": { "0": 1 } }]""", "[1].across", "'between'")]
    [InlineData(Melt, """["hips", { "to": "thigh.L", "along": { "0": 1 } }]""", "[1].along", "'between'")]
    [InlineData(Melt, """["hips", { "to": "thigh.L", "table": { "0": [1] } }]""", "[1].table", "'between'")]
    public void AWrongBlend_IsNamedWithItsPlace(string part, string bones, string place, string says) =>
        Refused(
            RiggedFigure.Text(Bones, $$"""{ "name": "a", {{part}}, "bones": {{bones}} }"""),
            $"parts[0].bones{place}: ",
            says
        );

    [Fact]
    public void APartWithoutBones_IsNamed_AndAGuideNeedsNone()
    {
        string guide = $$"""{ "name": "g", "guide": true, {{Tube}} }""";
        string part = $$"""{ "name": "a", {{Tube}}, "bones": "hips" }""";

        Refused(RiggedFigure.Text(Hips, part, $$"""{ "name": "left out", {{Tube}} }"""), "parts[1]: ", "'left out'");
        Assert.Equal(["a"], RiggedFigure.Of(Hips, guide, part).Figure.Parts.Select(one => one.Name));
    }

    [Fact]
    public void BonesInAFileWithoutARig_AreRefusedWithTheWayOut() =>
        Refused(Figures.File($$"""{ "name": "a", {{Tube}}, "bones": "hips" }"""), "parts[0].bones: ", "\"rig\"");

    [Fact]
    public void TooManyBones_AreRefused()
    {
        string rings = string.Join(
            ", ",
            Enumerable.Range(0, 9).Select(i => $$""" "r{{i}}": { "from": [9, 0, 1], "to": [9, 0, 2], "ring": 32 } """)
        );

        var error = Assert.Throws<ModelLimitExceededException>(() =>
            Figures.Read(RiggedFigure.Text(rings, $$"""{ "name": "a", {{Tube}}, "bones": "r0" }"""))
        );

        Assert.StartsWith("rig.r8: ", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{ "steps": 1 }""", "walk.steps: ", "'step'")]
    [InlineData("""{ "step": 2 }""", "walk.step: ", "0 to 1.5")]
    [InlineData("""{ "arms": "far" }""", "walk.arms: ", "a number")]
    [InlineData("1", "walk: ", "an object")]
    public void AWrongWalk_IsNamedWithItsPlace(string walk, string place, string says) =>
        Refused(WalkingDoll.With(WalkingDoll.Bones, "\"walk\": " + walk), place, says);

    [Theory]
    [InlineData("shin.L", "\"shin.L\"", "\"calf.L\"", "no bone 'shin.L'")]
    [InlineData("chest", "\"parent\": \"spine\"", "\"hang\": 0", "'chest' has no parent")]
    [InlineData("hips", "\"to\": [0, 0, 98] }", "\"to\": [0, 0, 98], \"parent\": \"root\" }", "'hips' has a parent")]
    public void AWalk_NeedsItsBonesInOneTree(string bone, string from, string to, string says)
    {
        string bones = bone switch
        {
            "hips" => """ "root": { "from": [0, 0, 200], "to": [0, 0, 190] }, """ + WalkingDoll.Bones,
            "shin.L" => WalkingDoll.Bones.Replace("\"parent\": \"shin.L\"", "\"parent\": \"calf.L\"", StringComparison.Ordinal),
            _ => WalkingDoll.Bones,
        };

        Refused(WalkingDoll.With(bones.Replace(from, to, StringComparison.Ordinal), WalkingDoll.Walk), "walk: ", says);
    }

    [Fact]
    public void AWalkWithoutARig_IsRefusedWithTheWayOut() =>
        Refused(
            Figures
                .File($$"""{ "name": "a", {{Tube}} }""")
                .Replace("\"dlender\": 1,", "\"dlender\": 1, \"walk\": {},", StringComparison.Ordinal),
            "walk: ",
            "\"rig\""
        );

    private static void Refused(string text, string place, string says)
    {
        var error = Assert.Throws<MalformedFileException>(() => Figures.Read(text));

        Assert.StartsWith(place, error.Message, StringComparison.Ordinal);
        Assert.Contains(says, error.Message, StringComparison.Ordinal);
    }
}
