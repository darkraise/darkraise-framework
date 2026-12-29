using System.Text.Json;
using Darkraise.Dlender;
using Darkraise.IO;
using Darkraise.Models;
using Darkraise.Models.Gltf;
using Darkraise.Models.Polygons;
using Darkraise.Tests.Models.Rigging;

namespace Darkraise.Tests.Dlender;

/// <summary>The clips that the program brings along, played by a doll that <c>dlender build</c> made.</summary>
public sealed class TypedSetTests : IDisposable
{
    private static readonly string[] s_all = ["die", "hit", "idle", "jump", "run", "slash", "thrust", "walk"];

    // How fast a figure goes by a clip, in leg lengths a second.
    private static readonly Dictionary<string, double> s_speeds = new() { ["walk"] = 3, ["run"] = 8 };

    private readonly string _folder = Directory.CreateTempSubdirectory("dlender-set-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    // A knee that is bent a little the wrong way at rest: a leg that lands stretched jerks at the knee behind it.
    [Theory]
    [InlineData(2)]
    [InlineData(-1)]
    public void EveryClipOfTheSet_PlaysOnAFigure_AndPassesItsCheck(int ankle)
    {
        string doll = Doll(ankle);
        PolygonSkin skin = PolygonModel.Open(ReadGlb(doll)).Skin!;
        double leg = skin.Bones[skin.Number("thigh.L")].Place.Z - skin.Bones[skin.Number("foot.L")].Place.Z;
        IEnumerable<string> steps = s_all.Select(name =>
        {
            string speed = FormattableString.Invariant($"\"speed\": {s_speeds.GetValueOrDefault(name) * leg:0.####}");
            string lies = name == "die" ? "true" : "false";
            return $$"""
            { "do": "animate", "use": "{{name}}", "as": "{{name}}" },
            { "do": "ground", "clips": ["{{name}}"], "hold": ["Left", "Right"], {{speed}}, "lies": {{lies}} },
            { "do": "check", "clip": "{{name}}", {{speed}} }
            """;
        });

        (int code, JsonElement answer) = Mesh(doll, string.Join(", ", steps));

        Assert.True(code == 0, answer.ToString());
        Assert.Equal(s_all, TypedSet.Clips.Keys);
        JsonElement[] checks = [.. answer.GetProperty("checks").EnumerateArray()];
        Assert.Equal(s_all, checks.Select(check => check.GetProperty("clip").GetString()));
        Assert.All(
            checks,
            check =>
            {
                string name = check.GetProperty("clip").GetString()!;
                JsonElement[] feet = [.. check.GetProperty("feet").EnumerateArray()];
                Assert.Equal(2, feet.Length);
                Assert.InRange(check.GetProperty("ground").GetProperty("depth").GetDouble(), 0, 0.01);
                if (TypedSet.Clips[name].Loop)
                {
                    Assert.True(check.GetProperty("loop").GetProperty("closed").GetBoolean(), name);
                    Assert.InRange(check.GetProperty("loop").GetProperty("seam").GetDouble(), 0, name == "idle" ? 1.2 : 0.9);
                }

                // Where a clip goes at a speed, the slide is a share of it; else how far a foot strays, a share of the height.
                (string slide, double most) = s_speeds.ContainsKey(name) ? ("slide", 0.2) : ("strays", 0.01);
                Assert.All(feet, foot => Assert.True(foot.GetProperty(slide).GetDouble() <= most, $"{name}: {foot}"));
            }
        );
    }

    [Fact]
    public void ANameThatIsNotInTheSet_IsRefusedWithTheNamesThereAre()
    {
        (int code, JsonElement answer) = Mesh(Doll(), """{ "do": "animate", "use": "sprint", "as": "run" }""");

        Assert.Equal(1, code);
        Assert.Contains(
            $"steps[0].use: there is no 'sprint'; there are {string.Join(", ", s_all)}",
            answer.ToString(),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void TheExampleOfAMovedClip_Builds()
    {
        File.Copy(Doll(), Path.Combine(_folder, "guard.glb"));
        string jog = Path.Combine(_folder, "jog.json");
        File.WriteAllText(
            jog,
            """{ "version": 1, "model": "guard.glb", "steps": [{ "do": "animate", "use": "run", "as": "Jog" }] }"""
        );
        (int code, JsonElement answer) = Run("mesh", jog, "--glb", Path.Combine(_folder, "library.glb"));
        Assert.True(code == 0, answer.ToString());
        string moves = Path.Combine(_folder, "moves.json");
        File.WriteAllText(moves, PolygonFormat.MovedExample);

        (code, answer) = Run("mesh", moves, "--picture", Path.Combine(_folder, "new.png"));

        Assert.True(code == 0, answer.ToString());
        string[] checks =
        [
            .. answer.GetProperty("checks").EnumerateArray().Select(check => check.GetProperty("clip").GetString()!),
        ];
        Assert.Equal(["jog", "slash"], checks);
        Assert.Equal(6, Directory.GetFiles(_folder, "new-jog-*.png").Length);
    }

    /// <param name="ankle">How many hundredths of a metre the ankles lie behind the knees.</param>
    private string Doll(int ankle = 2)
    {
        string file = Path.Combine(_folder, "doll.json");
        File.WriteAllText(file, WalkingDoll.Text.Replace("[8, 2, 188]", $"[8, {ankle}, 188]", StringComparison.Ordinal));
        (int code, JsonElement answer) = Run("build", file, "--out", _folder);
        Assert.True(code == 0, answer.ToString());
        return Path.Combine(_folder, "doll.glb");
    }

    private (int Code, JsonElement Answer) Mesh(string model, string steps)
    {
        string file = Path.Combine(_folder, "set.json");
        File.WriteAllText(
            file,
            $$"""{ "version": 1, "model": {{JsonSerializer.Serialize(Path.GetFileName(model))}}, "steps": [ {{steps}} ] }"""
        );
        return Run("mesh", file);
    }

    private static Model ReadGlb(string path)
    {
        using IByteSource source = ByteSource.FromFile(path);
        return new GltfReader().Read(source, new ModelReadOptions());
    }

    private static (int Code, JsonElement Answer) Run(params string[] arguments)
    {
        using var output = new StringWriter();
        int code = DlenderProgram.Run(arguments, output, CancellationToken.None);
        return (code, JsonElement.Parse(output.ToString()));
    }
}
