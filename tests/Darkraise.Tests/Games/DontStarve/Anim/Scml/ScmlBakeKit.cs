namespace Darkraise.Tests.Games.DontStarve.Anim.Scml;

using System.Globalization;
using System.IO.Compression;
using System.Text;
using Darkraise.Games.DontStarve.Anim;
using Darkraise.Games.DontStarve.Anim.Scml;

internal static partial class ScmlBakeKit
{
    public const string Folders = """
	<folder id="0" name="box">
		<file id="0" name="box/box-0.png" width="10" height="20" pivot_x="0.5" pivot_y="0.5" />
		<file id="1" name="box/box-1.png" width="30" height="40" pivot_x="0" pivot_y="1" />
	</folder>
""";

    public static readonly (string RelativePath, int Width, int Height)[] Images =
    [
        ("box/box-0.png", 10, 20),
        ("box/box-1.png", 30, 40),
    ];

    /// <summary>One timeline: its keys (time and the key's object or bone XML), the z_index and parent of its mainline ref, and its SCML id (-1 = its index).</summary>
    public sealed record Tl(
        string Name,
        (int Time, string Xml)[] Keys,
        int Z = 0,
        int Parent = -1,
        bool Bone = false,
        int BoneParent = -1,
        int Id = -1
    );

    private static string F(float v) => v.ToString("R", CultureInfo.InvariantCulture);

    /// <summary>An object key; the pivot attributes default to the pivot of file 0 (0.5, 0.5) or file 1 (0, 1) so the adjusted pivot is 0.</summary>
    public static string Obj(
        float x = 0,
        float y = 0,
        float angle = 0,
        float sx = 1,
        float sy = 1,
        float a = 1,
        int file = 0,
        int folder = 0,
        string? pivotAttributes = null
    )
    {
        string pivots = pivotAttributes ?? (file == 0 ? " pivot_x=\"0.5\" pivot_y=\"0.5\"" : " pivot_x=\"0\" pivot_y=\"1\"");
        return $"<object folder=\"{folder}\" file=\"{file}\" x=\"{F(x)}\" y=\"{F(y)}\"{pivots} angle=\"{F(angle)}\" scale_x=\"{F(sx)}\" scale_y=\"{F(sy)}\" a=\"{F(a)}\" />";
    }

    public static string BoneKey(float x = 0, float y = 0, float angle = 0, float sx = 1, float sy = 1) =>
        $"<bone x=\"{F(x)}\" y=\"{F(y)}\" angle=\"{F(angle)}\" scale_x=\"{F(sx)}\" scale_y=\"{F(sy)}\" />";

    /// <summary>An animation whose mainline has one key per distinct time, referencing every timeline key at that time.</summary>
    public static string AnimationXml(int id, string name, int length, Tl[] timelines, string attributes = "")
    {
        int[] ids = timelines.Select((t, i) => t.Id >= 0 ? t.Id : i).ToArray();
        var main = new StringBuilder();
        var times = timelines.SelectMany(t => t.Keys.Select(k => k.Time)).Distinct().Order().ToList();
        for (int m = 0; m < times.Count; m++)
        {
            main.Append(CultureInfo.InvariantCulture, $"<key id=\"{m}\" time=\"{times[m]}\">");
            for (int t = 0; t < timelines.Length; t++)
            {
                var tl = timelines[t];
                int parentId = tl.Bone ? tl.BoneParent : tl.Parent;
                string parent = parentId >= 0 ? $" parent=\"{parentId}\"" : "";
                for (int k = 0; k < tl.Keys.Length; k++)
                {
                    if (tl.Keys[k].Time != times[m])
                        continue;
                    main.Append(
                        tl.Bone
                            ? $"<bone_ref id=\"{ids[t]}\"{parent} timeline=\"{ids[t]}\" key=\"{k}\" />"
                            : $"<object_ref id=\"{ids[t]}\"{parent} timeline=\"{ids[t]}\" key=\"{k}\" z_index=\"{tl.Z}\" />"
                    );
                }
            }
            main.Append("</key>");
        }
        var lines = new StringBuilder();
        foreach (int t in Enumerable.Range(0, timelines.Length).OrderBy(i => ids[i]))
        {
            var tl = timelines[t];
            lines.Append(
                CultureInfo.InvariantCulture,
                $"<timeline id=\"{ids[t]}\" name=\"{tl.Name}\"{(tl.Bone ? " object_type=\"bone\"" : "")}>"
            );
            for (int k = 0; k < tl.Keys.Length; k++)
                lines.Append(
                    CultureInfo.InvariantCulture,
                    $"<key id=\"{k}\" time=\"{tl.Keys[k].Time}\" spin=\"1\">{tl.Keys[k].Xml}</key>"
                );
            lines.Append("</timeline>");
        }
        return $"<animation id=\"{id}\" name=\"{name}\" length=\"{length}\"{attributes}><mainline>{main}</mainline>{lines}</animation>";
    }

    public static string Project(string animations, string folders = Folders, string entity = "ent") =>
        $"<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<spriter_data scml_version=\"1.0\" generator=\"BrashMonkey Spriter\" generator_version=\"b5\">\n{folders}\n<entity id=\"0\" name=\"{entity}\">{animations}</entity>\n</spriter_data>\n";

    public static ScmlProject Parse(string scml) =>
        ScmlReader.Read(new MemoryStream(new UTF8Encoding(false).GetBytes(scml)), "t.scml");

    public static ScmlBakeResult Bake(string scml, string buildName = "t") =>
        ScmlBaker.Bake(Parse(scml), buildName, null, CancellationToken.None);

    /// <summary>Per frame, the layer names of its elements in order, joined; frames joined by commas. Layer names in the kit are single letters.</summary>
    public static string Presence(Animation animation, AnimFile file) =>
        string.Join(
            ",",
            animation.Frames.Select(f =>
                string.Concat(f.Elements.Select(e => file.Names.TryGetName(e.LayerHash, out string n) ? n : "?"))
            )
        );

    public static void AssertMatrix(AnimElement e, float a, float b, float c, float d, float tx, float ty)
    {
        Assert.Equal(a, e.A, 1e-4f);
        Assert.Equal(b, e.B, 1e-4f);
        Assert.Equal(c, e.C, 1e-4f);
        Assert.Equal(d, e.D, 1e-4f);
        Assert.Equal(tx, e.Tx, 1e-3f);
        Assert.Equal(ty, e.Ty, 1e-3f);
    }

    public static readonly string[] RuleNames =
    [
        "gap_noloop",
        "gap_loop",
        "zero_only",
        "mixed_ids",
        "first_forced",
        "tween",
        "loop_blend",
        "loop_off",
        "alpha",
        "arc",
        "rot",
        "matrix",
        "switch",
        "order",
        "frames110",
        "face_up",
        "face_down",
        "face_side",
        "face_left",
        "face_right",
        "face_upside",
        "face_downside",
        "face_upleft",
        "face_upright",
        "face_downleft",
        "face_downright",
        "face_45s",
        "face_90s",
        "face_plain",
        "face_up_side",
    ];

    /// <summary>One synthetic animation per rule of spec R1; its SCML id is its index in <see cref="RuleNames"/>.</summary>
    public static string Rule(string name)
    {
        int id = Array.IndexOf(RuleNames, name);
        Tl[] one = [new("t", [(0, Obj())])];
        string noLoop = " looping=\"false\"";
        switch (name)
        {
            case "gap_noloop":
            case "gap_loop":
                return AnimationXml(
                    id,
                    name,
                    200,
                    [new("a", [(0, Obj()), (50, Obj())]), new("b", [(0, Obj()), (200, Obj())])],
                    name == "gap_noloop" ? noLoop : ""
                );
            case "zero_only":
                return AnimationXml(id, name, 100, [new("c", [(0, Obj())])], noLoop);
            case "mixed_ids":
                // The last mainline key (t=100) references only timeline id 1 key 1; Klei compares that pair with (timeline index, key position).
                return $"<animation id=\"{id}\" name=\"{name}\" length=\"150\" looping=\"false\"><mainline>"
                    + "<key id=\"0\" time=\"0\"><object_ref id=\"0\" timeline=\"1\" key=\"0\" z_index=\"0\" /><object_ref id=\"1\" timeline=\"2\" key=\"0\" z_index=\"0\" /></key>"
                    + "<key id=\"1\" time=\"100\"><object_ref id=\"0\" timeline=\"1\" key=\"1\" z_index=\"0\" /></key></mainline>"
                    + $"<timeline id=\"1\" name=\"a\"><key id=\"0\" time=\"0\" spin=\"1\">{Obj()}</key><key id=\"1\" time=\"50\" spin=\"1\">{Obj()}</key></timeline>"
                    + $"<timeline id=\"2\" name=\"b\"><key id=\"0\" time=\"0\" spin=\"1\">{Obj()}</key><key id=\"1\" time=\"50\" spin=\"1\">{Obj()}</key></timeline></animation>";
            case "first_forced":
                // The only mainline key is at t=100 and references the timeline's only key, which forces it as key 0 as well.
                return $"<animation id=\"{id}\" name=\"{name}\" length=\"130\" looping=\"false\"><mainline><key id=\"0\" time=\"100\"><object_ref id=\"0\" timeline=\"0\" key=\"0\" z_index=\"0\" /></key></mainline>"
                    + $"<timeline id=\"0\" name=\"d\"><key id=\"0\" time=\"100\" spin=\"1\">{Obj()}</key></timeline></animation>";
            case "tween":
                return AnimationXml(
                    id,
                    name,
                    100,
                    [new("k", [(0, Obj(0, 0, 0, 1, 1, 1)), (100, Obj(100, -40, 0, 3, 1, 1))])],
                    noLoop
                );
            case "loop_blend":
            case "loop_off":
                return AnimationXml(id, name, 100, [new("k", [(0, Obj(0)), (50, Obj(100))])], name == "loop_off" ? noLoop : "");
            case "alpha":
                return AnimationXml(
                    id,
                    name,
                    100,
                    [
                        new("l", [(0, Obj(a: 0.49f)), (100, Obj(a: 0.49f))]),
                        new("h", [(0, Obj(a: 0.5f)), (100, Obj(a: 0.5f))]),
                        new("r", [(0, Obj(a: 0f)), (100, Obj(a: 1f))]),
                    ],
                    noLoop
                );
            case "arc":
                return AnimationXml(id, name, 100, [new("s", [(0, Obj(angle: 350)), (100, Obj(angle: 10))])], noLoop);
            case "rot":
                return AnimationXml(id, name, 100, [new("s", [(0, Obj(angle: 0)), (100, Obj(angle: 90))])], noLoop);
            case "matrix":
                return AnimationXml(
                    id,
                    name,
                    100,
                    [
                        new(
                            "m",
                            [
                                (
                                    0,
                                    "<object folder=\"0\" file=\"0\" x=\"10\" y=\"20\" pivot_x=\"0\" pivot_y=\"1\" angle=\"90\" scale_x=\"2\" scale_y=\"3\" />"
                                ),
                            ]
                        ),
                    ],
                    noLoop
                );
            case "switch":
                return AnimationXml(
                    id,
                    name,
                    125,
                    [new("f", [(0, Obj(file: 0, pivotAttributes: "")), (100, Obj(file: 1, pivotAttributes: ""))])],
                    noLoop
                );
            case "order":
                return AnimationXml(
                    id,
                    name,
                    100,
                    [
                        new("leg_0", [(0, Obj())], Z: 1),
                        new("hat1", [(0, Obj())], Z: 5),
                        new("0leg", [(0, Obj())], Z: 5),
                        new("a0", [(0, Obj())], Z: 2),
                        new("x/y_1", [(0, Obj())], Z: -3),
                        new("plain", [(0, Obj())], Z: 2),
                    ]
                );
            case "frames110":
                return AnimationXml(id, name, 110, one);
            default:
                if (name.StartsWith("face_", StringComparison.Ordinal))
                    return AnimationXml(id, name, 100, one);
                throw new ArgumentException($"no rule named {name}");
        }
    }

    public static ScmlOracleRun KleiRun(string scml, string label, (string RelativePath, int Width, int Height)[]? images = null)
    {
        string compiler = ScmlOracle.CopyCompiler(Path.Combine(Path.GetTempPath(), "dst-formats-tests"));
        string dir = DstCorpus.TempDir("scml-" + label);
        string path = ScmlFixtures.Write(dir, scml, images ?? Images);
        return ScmlOracle.Compile(compiler, path, Path.Combine(dir, "mod"), force: true, ignoreSelfDate: false);
    }

    public static AnimFile Klei(string scml, string label, (string RelativePath, int Width, int Height)[]? images = null)
    {
        var run = KleiRun(scml, label, images);
        Assert.True(run.ExitCode == 0 && run.ZipPath is not null, run.Output);
        using var zip = ZipFile.OpenRead(run.ZipPath!);
        return AnimBinary.Read(DstCorpus.ReadAll(zip.GetEntry("anim.bin")!));
    }

    private static void Near(float expected, float actual, float tolerance, string what) =>
        Assert.True(Math.Abs(expected - actual) <= tolerance, $"{what}: Klei {expected}, ours {actual}");

    /// <summary>Spec A1/A3: same animations, same elements in the same order, matrices within 1e-4 (tx, ty within 1e-3), and when asked the frame bounds within 1e-2 for frames where Klei draws something.</summary>
    public static void AssertSameAnim(AnimFile ours, AnimFile klei, bool bounds)
    {
        Assert.Equal(klei.Animations.Select(a => a.Name), ours.Animations.Select(a => a.Name));
        for (int i = 0; i < klei.Animations.Count; i++)
        {
            var k = klei.Animations[i];
            var o = ours.Animations[i];
            string where = $"animation '{k.Name}'";
            Assert.True(
                (k.Facing, k.BankHash, k.FrameRate, k.Frames.Count) == (o.Facing, o.BankHash, o.FrameRate, o.Frames.Count),
                $"{where}: Klei {k.Facing}/{k.BankHash}/{k.FrameRate}/{k.Frames.Count}, ours {o.Facing}/{o.BankHash}/{o.FrameRate}/{o.Frames.Count}"
            );
            for (int f = 0; f < k.Frames.Count; f++)
            {
                var kf = k.Frames[f];
                var of = o.Frames[f];
                string at = $"{where} frame {f}";
                Assert.True(
                    kf.Elements.Count == of.Elements.Count,
                    $"{at}: Klei draws {kf.Elements.Count} elements, ours {of.Elements.Count}"
                );
                for (int e = 0; e < kf.Elements.Count; e++)
                {
                    var ke = kf.Elements[e];
                    var oe = of.Elements[e];
                    string el = $"{at} element {e}";
                    Assert.True(
                        (ke.SymbolHash, ke.SymbolFrame, ke.LayerHash) == (oe.SymbolHash, oe.SymbolFrame, oe.LayerHash),
                        $"{el}: symbol, frame or layer differs"
                    );
                    Near(ke.A, oe.A, 1e-4f, el + " a");
                    Near(ke.B, oe.B, 1e-4f, el + " b");
                    Near(ke.C, oe.C, 1e-4f, el + " c");
                    Near(ke.D, oe.D, 1e-4f, el + " d");
                    Near(ke.Tx, oe.Tx, 1e-3f, el + " tx");
                    Near(ke.Ty, oe.Ty, 1e-3f, el + " ty");
                    Near(ke.Z, oe.Z, 1e-4f, el + " z");
                }
                if (bounds && kf.Elements.Count > 0)
                {
                    Near(kf.X, of.X, 1e-2f, at + " box x");
                    Near(kf.Y, of.Y, 1e-2f, at + " box y");
                    Near(kf.Width, of.Width, 1e-2f, at + " box w");
                    Near(kf.Height, of.Height, 1e-2f, at + " box h");
                }
            }
        }
    }
}
