using System.Text.Json;
using Darkraise.Dlender;
using Darkraise.Models.Polygons;

namespace Darkraise.Tests.Dlender;

/// <summary><c>--set</c>: other values for the names of a file, which stays as it is.</summary>
public sealed class DlenderProgramSetTests : IDisposable
{
    private const string Bag = """
        { "dlender": 1, "name": "bag", "views": { "metresPerDot": 0.01, "groundRow": 200 },
          "named": { "wide": 20, "half": "=wide/2", "cloth": "#5A78B8", "seed": 3, "lean": "=any(-4, 4)" },
          "parts": [
            { "name": "bag", "shape": "loft", "colour": "=cloth", "columns": 24, "rows": {
              "120": ["=lean-half", "=lean+half", -6, 6], "200": ["=-wide", "=wide", -12, 12] } }] }
        """;

    private readonly string _folder = Directory.CreateTempSubdirectory("dlender-set-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void A_value_that_is_set_takes_the_place_of_the_one_in_the_file()
    {
        string wedge = Write("wedge.json", PolygonFormat.NamedExample);

        JsonElement answer = Done("mesh", wedge, "--set", "wide=1.2", "--set=high==long/2", "--glb", In("set.glb"));

        // What hangs on a name follows it, and a sum may be set too.
        Assert.Equal([0.6, 1.8, 0.9], Numbers(answer.GetProperty("to")));
        string typed = PolygonFormat
            .NamedExample.Replace("\"wide\": 0.6", "\"wide\": 1.2", StringComparison.Ordinal)
            .Replace("=any(0.25, 0.35)", "=long/2", StringComparison.Ordinal);
        Done("mesh", Write("typed.json", typed), "--glb", In("typed.glb"));
        Assert.Equal(File.ReadAllBytes(In("typed.glb")), File.ReadAllBytes(In("set.glb")));
        Assert.Equal(PolygonFormat.NamedExample, File.ReadAllText(wedge));
    }

    [Fact]
    public void A_text_and_the_seed_can_be_set()
    {
        string bag = Write("bag.json", Bag);
        string typed = Write(
            "typed.json",
            Bag.Replace("#5A78B8", "#AA5533", StringComparison.Ordinal)
                .Replace("\"seed\": 3", "\"seed\": 8", StringComparison.Ordinal)
        );

        Done("build", bag, "--out", In("as-it-is"));
        Done("build", bag, "--set", "cloth=#AA5533", "--set", "seed=8", "--out", In("set"));
        Done("build", typed, "--out", In("typed"));

        byte[] set = File.ReadAllBytes(In("set/bag.glb"));
        Assert.Equal(File.ReadAllBytes(In("typed/bag.glb")), set);
        Assert.NotEqual(File.ReadAllBytes(In("as-it-is/bag.glb")), set);
    }

    [Fact]
    public void A_round_keeps_what_was_set_and_can_be_built_again()
    {
        string bag = Write("bag.json", Bag);

        JsonElement plain = Done("build", bag, "--out", In("out"));
        JsonElement answer = Done("build", bag, "--set", "wide=26", "--set", "seed=8", "--out", In("out"));

        string[] lines = File.ReadAllLines(In("out/rounds.jsonl"));
        Assert.Equal(2, lines.Length);
        Assert.False(JsonElement.Parse(lines[0]).TryGetProperty("set", out _));
        JsonElement set = JsonElement.Parse(lines[1]).GetProperty("set");
        Assert.Equal([("wide", "26"), ("seed", "8")], set.EnumerateObject().Select(one => (one.Name, one.Value.GetString()!)));
        Assert.Equal(Bag, File.ReadAllText(In("out/rounds/0002.json")));
        // A name hides no number from --strict, and what is set adds none.
        Assert.Equal(
            plain.GetProperty("parts").ToString().Split("numbers")[1],
            answer.GetProperty("parts").ToString().Split("numbers")[1]
        );

        byte[] first = File.ReadAllBytes(In("out/bag.glb"));
        File.Copy(In("out/rounds/0002.json"), In("again.json"));
        string[] again = [.. set.EnumerateObject().SelectMany(one => new[] { "--set", $"{one.Name}={one.Value.GetString()}" })];
        Done(["build", In("again.json"), .. again, "--out", In("again")]);
        Assert.Equal(first, File.ReadAllBytes(In("again/bag.glb")));
    }

    [Theory]
    [InlineData("--set", "wide")]
    [InlineData("--set", "=3")]
    [InlineData("--set", " =3")]
    [InlineData("--set", "wide=")]
    [InlineData("--set=wide")]
    [InlineData("--set")]
    [InlineData("--set", "wide=1", "--set", "wide=2")]
    public void What_is_no_name_with_a_value_is_refused(params string[] set)
    {
        string bag = Write("bag.json", Bag);
        string wedge = Write("wedge.json", PolygonFormat.NamedExample);

        Assert.Contains("--set", Error(2, ["build", bag, "--out", In("out"), .. set]), StringComparison.Ordinal);
        Assert.Contains("--set", Error(2, ["mesh", wedge, "--glb", In("a.glb"), .. set]), StringComparison.Ordinal);
        Assert.False(Directory.Exists(In("out")) || File.Exists(In("a.glb")));
    }

    [Fact]
    public void A_name_that_is_not_in_the_file_is_refused_with_the_nearest_but_for_the_seed()
    {
        string bag = Write("bag.json", Bag);
        string wedge = Write("wedge.json", PolygonFormat.NamedExample);
        string plain = Write("plain.json", $"{{ {DlenderMeshTests.Flag} }}");

        Assert.Contains("'wide'", Error(1, "build", bag, "--out", In("out"), "--set", "wid=3"), StringComparison.Ordinal);
        Assert.Contains("'wide'", Error(1, "mesh", wedge, "--set", "wid=3"), StringComparison.Ordinal);
        Assert.Contains("'named'", Error(1, "mesh", plain, "--set", "wide=3"), StringComparison.Ordinal);
        Assert.Contains("no number", Error(1, "mesh", wedge, "--set", "wide=broad"), StringComparison.Ordinal);
        Assert.Contains("named.seed", Error(1, "mesh", wedge, "--set", "seed=0.5"), StringComparison.Ordinal);
        Assert.False(Directory.Exists(In("out")));
        Done("mesh", plain, "--set", "seed=4");
    }

    [Theory]
    [InlineData("look", "views.json")]
    [InlineData("compare", "model.glb", "--views", "views.json")]
    public void Commands_whose_files_have_no_names_do_not_know_it(params string[] command) =>
        Assert.Contains("--set is no option here", Error(2, [.. command, "--set", "wide=3"]), StringComparison.Ordinal);

    [Fact]
    public void Since_tells_what_was_set_before_and_other_values_are_a_measure()
    {
        string flag = Write(
            "flag.json",
            $$"""{ "named": { "wide": 1 }, {{DlenderMeshTests.Flag.Replace("1, 0, 1,", "\"=wide\", 0, 1,", StringComparison.Ordinal)}} }"""
        );
        string kept = In("kept.json");

        Done("mesh", flag, "--since", kept);
        JsonElement second = Done("mesh", flag, "--set", "wide=1.2", "--since", kept).GetProperty("since");
        JsonElement third = Done("mesh", flag, "--set", "wide=1.3", "--set", "seed=2", "--since", kept);
        JsonElement fourth = Done("mesh", flag, "--since", kept).GetProperty("since");

        Assert.Equal(flag, second.GetProperty("input").GetString());
        Assert.False(second.TryGetProperty("set", out _));
        JsonElement since = third.GetProperty("since");
        Assert.Equal(flag, since.GetProperty("input").GetString());
        Assert.Equal("""{"wide":"1.2"}""", JsonSerializer.Serialize(since.GetProperty("set")));
        Assert.True(third.TryGetProperty("to", out _) && third.TryGetProperty("same", out _), third.ToString());
        Assert.Equal("""{"wide":"1.3","seed":"2"}""", JsonSerializer.Serialize(fourth.GetProperty("set")));
    }

    [Theory]
    [InlineData("3")]
    [InlineData("""{ "wide": 3 }""")]
    public void A_kept_file_whose_set_is_not_what_this_option_writes_is_refused(string set)
    {
        string wedge = Write("wedge.json", PolygonFormat.NamedExample);
        string kept = Write(
            "kept.json",
            $$"""{ "dlenderSince": 1, "command": "mesh", "input": "a", "part": null, "set": {{set}}, "answer": {} }"""
        );
        string before = File.ReadAllText(kept);

        Assert.Contains(
            "no answer that this option has kept",
            Error(1, "mesh", wedge, "--since", kept),
            StringComparison.Ordinal
        );
        Assert.Equal(before, File.ReadAllText(kept));
    }

    [Fact]
    public void The_help_and_both_pages_tell_of_it()
    {
        foreach (string command in new[] { "build", "mesh" })
            Assert.Contains("--set <name>=<value>", HelpText.Topics[command], StringComparison.Ordinal);
        foreach (string word in new[] { "rounds.jsonl", "\"set\"" })
            Assert.Contains(word, HelpText.Topics["build"].Split("--set <name>=<value>")[1], StringComparison.Ordinal);
        Assert.Contains("--set", HelpText.Format(["named"]), StringComparison.Ordinal);
        Assert.Contains("--set", HelpText.Format(["mesh", "named"]), StringComparison.Ordinal);
    }

    private static JsonElement Done(params string[] arguments)
    {
        (int code, JsonElement answer) = Run(arguments);
        Assert.True(code == 0, answer.ToString());
        return answer;
    }

    private static string Error(int expected, params string[] arguments)
    {
        (int code, JsonElement answer) = Run(arguments);
        Assert.True(expected == code, $"{code}: {answer}");
        return answer.GetProperty("errors")[0].GetString()!;
    }

    private static (int Code, JsonElement Answer) Run(string[] arguments)
    {
        using var output = new StringWriter();
        int code = DlenderProgram.Run(arguments, output, TextWriter.Null, CancellationToken.None);
        return (code, JsonElement.Parse(output.ToString()));
    }

    private static double[] Numbers(JsonElement list) => [.. list.EnumerateArray().Select(one => one.GetDouble())];

    private string In(string name) => Path.Combine(_folder, name);

    private string Write(string name, string text)
    {
        File.WriteAllText(In(name), text);
        return In(name);
    }
}
