using System.Text.Json;
using System.Text.Json.Nodes;
using Darkraise.Dlender;
using Darkraise.Models.Building;
using Darkraise.Models.Gltf;
using Darkraise.Tests.Models.Comparing;

namespace Darkraise.Tests.Dlender;

/// <summary><c>--since</c>: what is told, laid over the kept answer, is the new answer, and what is wrong is never left out.</summary>
public sealed class SinceTests : IDisposable
{
    private static readonly string[] s_faults = ["faults", "worst", "meshFaults", "torn", "poking", "sinking"];
    private static readonly string[] s_names = ["view", "clip", "name", "bone"];
    private static readonly Asked s_asked = new("build", "a.json", null);

    private readonly string _folder = Directory.CreateTempSubdirectory("dlender-since-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void What_is_told_and_what_was_kept_give_the_new_answer()
    {
        for (int seed = 0; seed < 500; seed++)
        {
            var random = new Random(seed);
            JsonObject before = Reread(Made(random));
            JsonObject now = Reread(Made(random));

            JsonObject told = Reread(Since.Shorten(before, now, s_asked));

            AssertLaid(before, told, now, $"seed {seed}");
        }
    }

    [Fact]
    public void Entries_go_by_their_name_and_by_which_of_them_they_are()
    {
        JsonObject told = Told(
            """{ "clips": [{ "name": "a", "n": 1, "m": 1 }, { "name": "a", "n": 2, "m": 1 }, { "name": "b", "n": 3 }] }""",
            """{ "clips": [{ "name": "a", "n": 1, "m": 1 }, { "name": "a", "n": 5, "m": 1 }, { "name": "a", "n": 7 }] }"""
        );

        AssertJson("""[{ "name": "a", "nth": 2, "n": 5 }, { "name": "a", "nth": 3, "n": 7 }, { "gone": "b" }]""", told["clips"]);
    }

    [Fact]
    public void Lists_tell_what_came_and_what_went()
    {
        JsonObject told = Told(
            """{ "bones": ["hip", "knee"], "nodes": ["a", "b"], "views": [{ "view": "front", "faults": ["1 wide", "2 wide", "3 wide"] }], "box": [1, 2, 3], "x": 1 }""",
            """{ "bones": ["hip", "toe"], "nodes": ["b", "a"], "views": [{ "view": "front", "faults": ["2 wide", "4 wide"] }], "box": [1, 2, 4], "x": 1 }"""
        );

        AssertJson("""{ "new": ["toe"], "gone": ["knee"] }""", told["bones"]);
        AssertJson("""["b", "a"]""", told["nodes"]);
        AssertJson("""[{ "view": "front", "faults": { "new": ["4 wide"], "gone": 2, "still": 1 } }]""", told["views"]);
        AssertJson("[1, 2, 4]", told["box"]);
        AssertJson("""["x"]""", told["same"]);
    }

    [Fact]
    public void Of_files_only_names_that_came_or_went_are_told()
    {
        JsonObject told = Told(
            """{ "files": { "glb": "1.glb", "sheet": "1.png" } }""",
            """{ "files": { "glb": "2.glb", "zoom": "2.png" } }"""
        );

        AssertJson("""{ "zoom": "2.png", "gone": ["sheet"] }""", told["files"]);
        AssertJson("""["files"]""", Told("""{ "files": { "glb": "1.glb" } }""", """{ "files": { "glb": "2.glb" } }""")["same"]);
    }

    [Fact]
    public void A_model_that_has_another_name_is_told()
    {
        // Nobody typed it: build names the file after what the parts file is called.
        JsonObject told = Told(
            """{ "files": { "model": "out/stair.glb", "figure": "out/figure.png" } }""",
            """{ "files": { "model": "out/stair2.glb", "figure": "out/figure.png" } }"""
        );

        AssertJson("""{ "model": "out/stair2.glb" }""", told["files"]);
        AssertJson(
            """["files"]""",
            Told("""{ "files": { "model": "a/stair.glb" } }""", """{ "files": { "model": "b/stair.glb" } }""")["same"]
        );
        AssertJson(
            """[{ "name": "tall", "files": { "model": "out/tall/b.glb" } }]""",
            Told(
                """{ "variants": [{ "name": "tall", "files": { "model": "out/tall/a.glb" } }] }""",
                """{ "variants": [{ "name": "tall", "files": { "model": "out/tall/b.glb" } }] }"""
            )["variants"]
        );
    }

    [Fact]
    public void A_part_or_a_material_may_be_called_as_a_key_of_the_answer()
    {
        JsonObject told = Told(
            """{ "materials": { "steps": 4, "wall": 1 }, "parts": { "steps": { "numbers": 3 }, "files": { "numbers": 11 } }, "steps": { "read": 1 } }""",
            """{ "materials": { "wall": 1 }, "parts": { "files": { "numbers": 16 } } }"""
        );

        AssertJson("""{ "gone": ["steps"] }""", told["materials"]);
        AssertJson("""{ "files": { "numbers": 16 }, "gone": ["steps"] }""", told["parts"]);
        Assert.False(told.ContainsKey("gone"));
        AssertJson("[]", told["same"]);
    }

    [Theory]
    // look
    [InlineData("disagreements", """["front and back differ"]""", "[]")]
    // build and compare
    [InlineData(
        "gates",
        """{ "triangles": { "ok": false, "is": 5, "most": 4 } }""",
        """{ "triangles": { "ok": true, "is": 3, "most": 4 } }"""
    )]
    [InlineData("notMeasured", """{ "face": "no box" }""", null)]
    [InlineData("round", """{ "number": 3, "tries": 3, "verdict": "worse" }""", null)]
    [InlineData("meshFaults", """["a hole at the head"]""", "[]")]
    [InlineData("emptyTriangles", "4", "0")]
    // mesh
    [InlineData("openEdges", "4", "0")]
    [InlineData("inward", "0.5", "0")]
    [InlineData("unweighted", "1", "0")]
    [InlineData("checks", """[{ "clip": "walk", "torn": { "edges": 0 } }]""", null)]
    // all
    [InlineData("notes", """["a picture is missing"]""", null)]
    [InlineData("errors", """["wrong"]""", null)]
    [InlineData("ok", "false", null)]
    public void What_is_wrong_is_told_though_it_stayed(string key, string wrong, string? right)
    {
        string answer = $$"""{ "{{key}}": {{wrong}} }""";
        AssertJson(wrong, Told(answer, answer)[key]);
        if (right is null)
            return;
        string whole = $$"""{ "{{key}}": {{right}} }""";
        AssertJson($"""["{key}"]""", Told(whole, whole)["same"]);
    }

    [Fact]
    public void Torn_parts_are_told_though_they_stayed()
    {
        const string Answer = """{ "motion": { "longestStretch": 9, "torn": ["sleeve"], "poking": [] } }""";

        AssertJson("""{ "torn": ["sleeve"] }""", Told(Answer, Answer)["motion"]);
    }

    [Fact]
    public void Variants_tell_what_changed_and_what_is_wrong_though_it_stayed()
    {
        const string Wrong = """
            { "name": "wrong", "ok": false, "openEdges": 2, "gates": { "outlines": { "ok": false }, "ground": { "ok": true } },
              "checks": [{ "clip": "wave" }], "notes": ["reduce stopped"], "files": { "glb": "a" } }
            """;
        const string Before = $$"""
            { "variants": [{ "name": "same", "triangles": 4, "openEdges": 0, "files": { "glb": "a" } }, {{Wrong}},
                           { "name": "other", "triangles": 4, "size": [1, 0, 2] }, { "name": "old", "triangles": 1 }] }
            """;
        const string Now = $$"""
            { "variants": [{ "name": "new", "triangles": 7 }, { "name": "other", "triangles": 5, "size": [1, 0, 2] },
                           { "name": "same", "triangles": 4, "openEdges": 0, "files": { "glb": "b" } }, {{Wrong}}] }
            """;

        AssertJson(
            """
            [{ "name": "new", "triangles": 7 }, { "name": "other", "triangles": 5 },
             { "name": "wrong", "ok": false, "openEdges": 2, "gates": { "outlines": { "ok": false } },
               "checks": [{ "clip": "wave" }], "notes": ["reduce stopped"] },
             { "gone": "old" }]
            """,
            Told(Before, Now)["variants"]
        );
    }

    [Fact]
    public void Variants_and_one_alone_are_no_measure_for_each_other()
    {
        string flag = Write("flag.json", $$"""{ "named": { "it": 1 }, {{DlenderMeshTests.Flag}} }""");
        string kept = In("kept.json");
        string[] variants = ["mesh", flag, "--variant", "a:it=1", "--variant", "b:it=2", "--since", kept];

        Print(["mesh", flag, "--since", kept]);
        Assert.Contains("without variants", Json(Print(variants))["since"]!.GetValue<string>(), StringComparison.Ordinal);
        // Its open edges are told again, though nothing changed.
        JsonArray again = Json(Print(variants))["variants"]!.AsArray();
        Assert.Equal([4, 4], again.Select(one => one!["openEdges"]!.GetValue<int>()));
        Assert.DoesNotContain("triangles", again.ToJsonString(), StringComparison.Ordinal);
        Assert.Contains(
            "of variants",
            Json(Print(["mesh", flag, "--since", kept]))["since"]!.GetValue<string>(),
            StringComparison.Ordinal
        );

        // A file of a variant that takes the name while the command works: the work stands.
        JsonObject taken = Json(Print(["mesh", flag, "--glb", In("m.glb"), "--variant", "a:it=1", "--since", In("m-a.glb")]));
        Assert.Contains("not kept", taken["since"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal("glTF"u8, File.ReadAllBytes(In("m-a.glb")).AsSpan(0, 4));
    }

    [Fact]
    public void What_a_variant_was_given_before_is_told_when_it_is_given_something_else()
    {
        string flag = Write("flag.json", $$"""{ "named": { "it": 1, "at": 1 }, {{DlenderMeshTests.Flag}} }""");
        string kept = In("kept.json");

        Print(["mesh", flag, "--set", "at=2", "--variant", "a:it=1", "--variant", "b:it=2", "--since", kept]);
        JsonObject told = Json(Print(["mesh", flag, "--variant", "a:it=1", "--variant", "b:it=3", "--since", kept]));

        AssertJson(
            $$"""{ "input": {{JsonValue.Create(flag).ToJsonString()}}, "set": { "at": "2" }, "variants": { "b": { "it": "2" } } }""",
            told["since"]
        );

        // One that an older program kept says nothing of them.
        JsonObject old = Json(File.ReadAllText(kept));
        Assert.True(old.Remove("variants"));
        File.WriteAllText(kept, old.ToJsonString());
        told = Json(Print(["mesh", flag, "--variant", "a:it=1", "--variant", "b:it=4", "--since", kept]));
        AssertJson($$"""{ "input": {{JsonValue.Create(flag).ToJsonString()}} }""", told["since"]);
    }

    [Fact]
    public void What_took_the_place_of_the_kept_answer_meanwhile_stays()
    {
        string flag = Write("flag.json", $$"""{ "named": { "it": 1 }, {{DlenderMeshTests.Flag}} }""");
        string kept = In("kept.json");
        string[] call = ["mesh", flag, "--glb", In("m.glb"), "--variant", "a:it=1", "--since", kept];
        Print(call);

        using var output = new StringWriter();
        using var progress = new OnLine(() => File.WriteAllText(kept, "my notes"));
        Assert.Equal(0, DlenderProgram.Run(call, output, progress, CancellationToken.None));

        Assert.Equal("my notes", File.ReadAllText(kept));
        Assert.Contains("meanwhile", Json(output.ToString())["since"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.True(File.Exists(In("m-a.glb")));

        // One too large to be looked at is none either, and the work stands.
        File.Delete(kept);
        Print(call);
        using var large = new StringWriter();
        using var growing = new OnLine(() =>
        {
            using FileStream file = File.Create(kept);
            file.SetLength((64 << 20) + 1);
        });
        Assert.Equal(0, DlenderProgram.Run(call, large, growing, CancellationToken.None));
        Assert.Contains("not kept", Json(large.ToString())["since"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal((64 << 20) + 1, new FileInfo(kept).Length);
    }

    [Theory]
    [InlineData("build")]
    [InlineData("compare")]
    [InlineData("look")]
    [InlineData("mesh")]
    public void Each_command_tells_all_first_and_then_what_changed(string command)
    {
        string[] first = Call(command, false);
        string[] second = Call(command, true);
        string kept = In("kept.json");

        string all = Print([.. first, "--since", kept]);
        Assert.StartsWith("all is told", Json(all)["since"]!.GetValue<string>(), StringComparison.Ordinal);
        JsonObject before = Kept(kept);
        string some = Print([.. second, "--since", kept]);
        JsonObject now = Kept(kept);

        Assert.Equal(
            first.First(arg => arg.StartsWith(_folder, StringComparison.Ordinal)),
            Json(some)["since"]!["input"]!.GetValue<string>()
        );
        AssertLaid(before, Json(some), now, command);
        JsonObject again = Json(Print([.. second, "--since", kept]));
        Assert.NotEmpty(again["same"]!.AsArray());
        Assert.True(some.Length < all.Length, some);

        // The kept answer is the one a call without the option gives, but for its time and its round.
        JsonObject usual = Json(Print(second));
        JsonObject last = Kept(kept);
        foreach (string changing in new[] { "seconds", "steps", "round" })
        {
            usual.Remove(changing);
            last.Remove(changing);
        }

        Assert.False(usual.ContainsKey("since"));
        AssertJson(usual.ToJsonString(), last);
    }

    [Fact]
    public void Two_checks_of_one_clip_are_both_told()
    {
        const string Check = """{ "do": "check", "clip": "wave", "speed": """;
        string flag = Write("flag.json", $$"""{ {{DlenderMeshTests.Flag}}, "steps": [{{Check}} 0.5 }, {{Check}} 1 }] }""");
        Print(["mesh", flag, "--since", In("kept.json")]);

        JsonObject told = Json(Print(["mesh", flag, "--since", In("kept.json")]));

        Assert.Equal([0.5, 1], told["checks"]!.AsArray().Select(check => check!["speed"]!.GetValue<double>()));
    }

    [Fact]
    public void An_answer_that_is_no_measure_is_not_held_against_the_new_one()
    {
        string kept = In("kept.json");
        string doll = Write("doll.json", FigureFormat.Doll);
        string[] build = ["build", doll, "--out", In("out"), "--since", kept];

        Assert.Contains("is new", Why(build), StringComparison.Ordinal);
        Assert.Contains("that of the whole", Why([.. build, "--only", "head"]), StringComparison.Ordinal);
        Assert.Contains("the part 'head'", Why([.. build, "--only", "body"]), StringComparison.Ordinal);
        Assert.Contains("one of build", Why([.. Call("mesh", false), "--since", kept]), StringComparison.Ordinal);
        Assert.Contains("one of mesh", Why(build), StringComparison.Ordinal);

        // A part that is called as the short answer calls things of its own.
        Write("doll.json", FigureFormat.Doll.Replace("\"skirt\"", "\"gone\"", StringComparison.Ordinal));
        Assert.Contains("'gone'", Why(build), StringComparison.Ordinal);

        string Why(string[] arguments) => Json(Print(arguments))["since"]!.GetValue<string>();
    }

    [Theory]
    [InlineData("""{ "version": 1 }""")]
    [InlineData("not JSON at all")]
    [InlineData("")]
    [InlineData("""{ "dlenderSince": 2, "command": "mesh", "input": "a", "answer": {} }""")]
    public void A_file_that_is_no_kept_answer_is_refused_and_stays(string text)
    {
        string other = Write("other.json", text);

        (int code, JsonObject answer) = Run([.. Call("mesh", false), "--glb", In("a.glb"), "--since", other]);

        Assert.Equal(1, code);
        Assert.Contains("other.json", answer["errors"]![0]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal(text, File.ReadAllText(other));
        Assert.False(File.Exists(In("a.glb")));
    }

    [Fact]
    public void A_name_that_is_taken_is_refused_before_any_work()
    {
        string[] mesh = Call("mesh", false);

        Assert.Equal(2, Run([.. mesh, "--since", mesh[1]]).Code);
        Assert.Equal(2, Run([.. mesh, "--glb", In("a.glb"), "--since", In("a.glb")]).Code);
        Assert.Equal(1, Run([.. mesh, "--since", _folder]).Code);
        Assert.Equal(1, Run([.. mesh, "--glb", In("a.glb"), "--since", OperatingSystem.IsWindows() ? "nul" : "/dev/null"]).Code);
        Assert.False(File.Exists(In("a.glb")));

        // A file that the command makes by itself takes the name while it works: the work stands.
        string[] build = ["build", Write("doll.json", FigureFormat.Doll), "--out", In("out"), "--since", In("out/figure.png")];
        JsonObject built = Json(Print(build));
        Assert.Contains("not kept", built["since"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal(0x89, File.ReadAllBytes(In("out/figure.png"))[0]);
    }

    [Fact]
    public void A_refusal_leaves_the_kept_answer_and_one_that_cannot_be_replaced_leaves_the_work()
    {
        string[] mesh = Call("mesh", false);
        string kept = In("kept.json");
        Print([.. mesh, "--since", kept]);
        string before = File.ReadAllText(kept);

        Assert.Equal(1, Run(["mesh", Write("wrong.json", "{"), "--since", kept]).Code);
        Assert.Equal(before, File.ReadAllText(kept));

        // A folder that is no folder: nothing can be put into it, on any system.
        string blocked = Path.Combine(mesh[1], "kept.json");
        JsonObject told = Json(Print([.. mesh, "--glb", In("a.glb"), "--since", blocked]));
        Assert.Contains("not kept", told["since"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.True(told.ContainsKey("triangles"));
        Assert.True(File.Exists(In("a.glb")));
    }

    /// <summary>One of two calls of a command, the second with something changed in what it is given.</summary>
    private string[] Call(string command, bool changed)
    {
        string name = changed ? "2" : "1";
        switch (command)
        {
            case "build":
                string doll = changed
                    ? FigureFormat.Doll.Replace("\"skirt\"", "\"dress\"", StringComparison.Ordinal)
                    : FigureFormat.Doll;
                return ["build", Write($"doll{name}.json", doll), "--out", In("built")];
            case "mesh":
                string flag = changed
                    ? DlenderMeshTests
                        .Flag.Replace("\"frames\": 51", "\"frames\": 26", StringComparison.Ordinal)
                        .Replace("\"name\": \"cloth\", \"colour\"", "\"name\": \"linen\", \"colour\"", StringComparison.Ordinal)
                    : DlenderMeshTests.Flag;
                return ["mesh", Write($"flag{name}.json", $"{{ {flag} }}")];
            case "look":
                return ["look", Views(name, changed ? 104 : 100), "--out", In("looked")];
            default:
                MadeFigure figure = new MadeFigure(220)
                    .Box("body", -20, changed ? 26 : 20, -10, 10, 60, 220)
                    .Box("head", -12, 12, -10, 10, 20, 60);
                using (FileStream file = File.Create(In($"model{name}.glb")))
                    GlbWriter.Write(figure.Build(), file);
                return ["compare", In($"model{name}.glb"), "--views", Views("", 100), "--out", In("compared")];
        }
    }

    private string Views(string name, int right)
    {
        File.WriteAllBytes(In($"front{name}.png"), new DrawnPicture(160, 240).Box(60, 60, right, 220).Box(68, 20, 92, 60).Png());
        return Write(
            $"views{name}.json",
            $$"""
            { "metresPerDot": 0.01, "groundRow": 220, "distance": 8000, "front": { "picture": "front{{name}}.png", "centre": 80 } }
            """
        );
    }

    private static JsonObject Told(string before, string now) => Reread(Since.Shorten(Json(before), Json(now), s_asked));

    /// <summary>As it is printed and read again: what was built by hand and what was read are not the same to compare.</summary>
    private static JsonObject Reread(JsonObject told) => Json(JsonLines.Write(told));

    private static JsonObject Json(string text) => JsonNode.Parse(text)!.AsObject();

    private static JsonObject Kept(string path) => Json(File.ReadAllText(path))["answer"]!.DeepClone().AsObject();

    private static void AssertJson(string expected, JsonNode? actual) =>
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expected), actual), $"expected {expected}, got {actual?.ToJsonString()}");

    /// <summary>Lays what is told over the kept answer; what comes out has to be the new one, but for times and paths.</summary>
    private static void AssertLaid(JsonObject before, JsonObject told, JsonObject now, string because)
    {
        string[] same = [.. told["same"]!.AsArray().Select(key => key!.GetValue<string>())];
        string[] gone = [.. (told["gone"]?.AsArray() ?? []).Select(key => key!.GetValue<string>())];
        Assert.Equal(gone.Order(), before.Select(one => one.Key).Except(now.Select(one => one.Key)).Except(["steps"]).Order());
        foreach ((string key, JsonNode? value) in now)
        {
            if (key == "steps")
                continue;
            string place = $"{because}, {key}: {told.ToJsonString()}";
            Assert.True(same.Contains(key) != told.ContainsKey(key), place);
            JsonNode? laid =
                same.Contains(key) || before.ContainsKey(key)
                    ? Lay(key, before[key], told[key], value, same.Contains(key))
                    : told[key];
            if (key == "files")
                Assert.Equal(
                    value!.AsObject().Select(file => file.Key).Order(),
                    laid!.AsObject().Select(file => file.Key).Order()
                );
            else
                Assert.True(
                    JsonNode.DeepEquals(Sorted(value), Sorted(laid)),
                    $"{place}\nkept {before[key]?.ToJsonString()}\nnow {value?.ToJsonString()}\nlaid {laid?.ToJsonString()}"
                );
        }
    }

    private static JsonNode? Lay(string key, JsonNode? old, JsonNode? told, JsonNode? now, bool isSame = false)
    {
        if (isSame)
            return old;
        if (key is "notMeasured" or "round" or "checks")
            return told;
        if (old is JsonObject was && told is JsonObject some)
        {
            JsonObject laid = was.DeepClone().AsObject();
            foreach (JsonNode? gone in some["gone"]?.AsArray() ?? [])
                laid.Remove(gone!.GetValue<string>());
            foreach ((string name, JsonNode? value) in some)
                if (name != "gone")
                    laid[name] = (
                        was.ContainsKey(name) && key != "gates" ? Lay(name, was[name], value, now![name]) : value
                    )?.DeepClone();
            return laid;
        }

        if (old is JsonArray list && told is JsonObject texts)
        {
            string[] kept = Texts(list);
            string[] come = Texts(texts["new"]!.AsArray());
            if (!s_faults.Contains(key))
                return Listed(kept.Except(Texts(texts["gone"]!.AsArray())).Concat(come));
            string[] all = Texts(now!.AsArray());
            List<string> lacking = [.. all];
            int gone = kept.Count(one => !lacking.Remove(one));
            Assert.Equal(lacking.Order(), come.Order());
            Assert.Equal(gone, texts["gone"]!.GetValue<int>());
            Assert.Equal(all.Length, come.Length + texts["still"]!.GetValue<int>());
            return now;
        }

        if (
            old is JsonArray entries
            && told is JsonArray { Count: > 0 } changes
            && NameIn(entries) is string title
            && changes.All(one => IsChange(one, title))
        )
        {
            var laid = Numbered(entries, title).ToDictionary(one => one.Key, one => one.Entry.DeepClone().AsObject());
            Dictionary<(string, int), JsonObject> after = Numbered(now!.AsArray(), title)
                .ToDictionary(one => one.Key, one => one.Entry);
            foreach (JsonNode? one in changes)
            {
                JsonObject change = one!.DeepClone().AsObject();
                int nth = change["nth"]?.GetValue<int>() ?? 1;
                change.Remove("nth");
                if (!change.ContainsKey(title))
                    laid.Remove((change["gone"]!.GetValue<string>(), nth));
                else if (laid.TryGetValue((change[title]!.GetValue<string>(), nth), out JsonObject? entry))
                    laid[(change[title]!.GetValue<string>(), nth)] = Lay(
                            "",
                            entry,
                            change,
                            after[(change[title]!.GetValue<string>(), nth)]
                        )!
                        .AsObject();
                else
                    laid[(change[title]!.GetValue<string>(), nth)] = change;
            }

            return new JsonArray([
                .. laid.OrderBy(one => one.Key.Item1, StringComparer.Ordinal)
                    .ThenBy(one => one.Key.Item2)
                    .Select(one => (JsonNode)one.Value.DeepClone()),
            ]);
        }

        return told;
    }

    private static bool IsChange(JsonNode? one, string title) =>
        one is JsonObject entry && (entry.ContainsKey(title) || entry["gone"] is JsonValue);

    /// <summary>Entries by their names, and names by their letters: their order is not told.</summary>
    private static JsonNode? Sorted(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject entries:
                return new JsonObject(entries.Select(one => KeyValuePair.Create(one.Key, Sorted(one.Value))));
            case JsonArray { Count: > 0 } list when NameIn(list) is string title:
                return new JsonArray([
                    .. Numbered(list, title)
                        .OrderBy(one => one.Key.Item1, StringComparer.Ordinal)
                        .ThenBy(one => one.Key.Item2)
                        .Select(one => Sorted(one.Entry)),
                ]);
            case JsonArray { Count: > 0 } list when list.All(one => one?.GetValueKind() == JsonValueKind.String):
                return Listed(Texts(list).Order(StringComparer.Ordinal));
            default:
                return node?.DeepClone();
        }
    }

    private static string? NameIn(JsonArray list) =>
        list.Count > 0
        && list[0] is JsonObject first
        && s_names.FirstOrDefault(first.ContainsKey) is string title
        && list.All(one => one is JsonObject entry && entry.ContainsKey(title))
            ? title
            : null;

    private static IEnumerable<((string, int) Key, JsonObject Entry)> Numbered(JsonArray list, string title)
    {
        var seen = new Dictionary<string, int>();
        foreach (JsonNode? one in list)
        {
            string name = one![title]!.GetValue<string>();
            seen[name] = seen.GetValueOrDefault(name) + 1;
            yield return ((name, seen[name]), one.AsObject());
        }
    }

    private static string[] Texts(JsonArray list) => [.. list.Select(one => one!.GetValue<string>())];

    private static JsonArray Listed(IEnumerable<string> texts) => new([.. texts.Select(text => (JsonNode)text!)]);

    /// <summary>An answer with few names and values, so that two of them have much in common.</summary>
    private static JsonObject Made(Random random)
    {
        var answer = new JsonObject { ["dlender"] = "2", ["ok"] = random.Next(2) == 0 };
        Add("triangles", () => random.Next(2));
        Add("openEdges", () => random.Next(2));
        Add("ground", () => random.Next(2) == 0 ? null : 1);
        Add("notes", () => Words());
        Add("bones", () => Words());
        Add("meshFaults", () => Words());
        Add("from", () => new JsonArray(random.Next(2), random.Next(2)));
        Add("gates", () => Entries(() => new JsonObject { ["ok"] = random.Next(2) == 0, ["is"] = random.Next(2) }));
        Add(
            "motion",
            () =>
                new JsonObject
                {
                    ["torn"] = Words(),
                    ["poking"] = Words(),
                    ["stretch"] = random.Next(2),
                }
        );
        Add("files", () => Entries(() => random.Next(9)));
        Add("parts", () => Entries(() => Entries(() => random.Next(2))));
        Add("views", () => Named("view"));
        Add("clips", () => random.Next(4) == 0 ? new JsonArray(1, "a") : Named("name"));
        Add("checks", () => Named("clip"));
        Add("seconds", () => random.Next(9));
        Add("steps", () => Entries(() => random.Next(9)));
        return answer;

        void Add(string key, Func<JsonNode?> value)
        {
            if (random.Next(5) > 0)
                answer[key] = value();
        }

        string Word() => ((char)('a' + random.Next(3))).ToString();

        JsonArray Words() => new([.. Enumerable.Range(0, random.Next(4)).Select(_ => (JsonNode)Word()!)]);

        JsonObject Entries(Func<JsonNode?> value)
        {
            var entries = new JsonObject();
            for (int i = random.Next(4); i > 0; i--)
                entries[Word()] = value();
            return entries;
        }

        JsonArray Named(string title) =>
            new([
                .. Enumerable
                    .Range(0, random.Next(5))
                    .Select(_ =>
                    {
                        var entry = new JsonObject
                        {
                            [title] = Word(),
                            ["n"] = random.Next(2),
                            ["faults"] = Words(),
                            ["spans"] = Words(),
                        };
                        if (random.Next(2) == 0)
                            entry["more"] = random.Next(2);
                        return (JsonNode)entry;
                    }),
            ]);
    }

    private static string Print(string[] arguments)
    {
        using var output = new StringWriter();
        int code = DlenderProgram.Run(arguments, output, TextWriter.Null, CancellationToken.None);
        Assert.True(code == 0, output.ToString());
        return output.ToString();
    }

    private static (int Code, JsonObject Answer) Run(string[] arguments)
    {
        using var output = new StringWriter();
        int code = DlenderProgram.Run(arguments, output, TextWriter.Null, CancellationToken.None);
        return (code, Json(output.ToString()));
    }

    private string In(string name) => Path.Combine(_folder, name);

    private string Write(string name, string text)
    {
        File.WriteAllText(In(name), text);
        return In(name);
    }
}
