namespace Darkraise.Tests.Games.DontStarve.Anim.Scml;

internal static partial class ScmlBakeKit
{
    public static readonly string[] ExtraNames =
    [
        "bones_flatten",
        "bones_sampling",
        "bones_only",
        "bounds_offset",
        "bounds_union",
    ];

    /// <summary>A bone or bounds animation; its SCML id follows the <see cref="RuleNames"/> ids so both lists fit one project.</summary>
    public static string Extra(string name)
    {
        int id = RuleNames.Length + Array.IndexOf(ExtraNames, name);
        switch (name)
        {
            case "bones_flatten":
                // root bone at (10, 0), 90 degrees, scale 2; child bone at (5, 0) in the root's space; the object at (1, 0) in the child's space.
                return AnimationXml(
                    id,
                    name,
                    100,
                    [
                        new("o", [(0, Obj(1, 0))], Parent: 2),
                        new("root", [(0, BoneKey(10, 0, 90, 2, 2))], Bone: true),
                        new("child", [(0, BoneKey(5, 0, 0, 1, 1))], Bone: true, BoneParent: 1),
                    ],
                    " looping=\"false\""
                );
            case "bones_sampling":
                // The bone moves from x=0 at t=0 to x=100 at t=50 and is never cut; the object lives until t=200.
                return AnimationXml(
                    id,
                    name,
                    200,
                    [
                        new("o", [(0, Obj()), (200, Obj())], Parent: 1),
                        new("root", [(0, BoneKey(0, 0, 0, 1, 1)), (50, BoneKey(100, 0, 0, 1, 1))], Bone: true),
                    ],
                    " looping=\"false\""
                );
            case "bones_only":
                return AnimationXml(id, name, 100, [new("root", [(0, BoneKey())], Bone: true)]);
            case "bounds_offset":
                return AnimationXml(id, name, 50, [new("p", [(0, Obj(30, 40))])]);
            case "bounds_union":
                return AnimationXml(id, name, 50, [new("p", [(0, Obj(0, 0))]), new("q", [(0, Obj(100, 0))])]);
            default:
                throw new ArgumentException($"no extra rule named {name}");
        }
    }

    /// <summary>The SCML of any named animation, from <see cref="Rule"/> or <see cref="Extra"/>.</summary>
    public static string Xml(string name) => RuleNames.Contains(name) ? Rule(name) : Extra(name);

    // Frame numbers 1, 2 and 3: Klei indexes a symbol's frame list with the frame number, so number 3 is past the end of a 3-frame list.
    public const string NonContiguousFolders = """
	<folder id="0" name="mix">
		<file id="1" name="mix/mix-1.png" width="10" height="20" pivot_x="0.5" pivot_y="0.5" />
		<file id="2" name="mix/mix-2.png" width="30" height="40" pivot_x="0" pivot_y="1" />
		<file id="3" name="mix/mix-3.png" width="6" height="8" pivot_x="0.5" pivot_y="0.5" />
	</folder>
""";

    public static readonly (string RelativePath, int Width, int Height)[] NonContiguousImages =
    [
        ("mix/mix-1.png", 10, 20),
        ("mix/mix-2.png", 30, 40),
        ("mix/mix-3.png", 6, 8),
    ];

    public const string MixPivot = " pivot_x=\"0.5\" pivot_y=\"0.5\"";
}
