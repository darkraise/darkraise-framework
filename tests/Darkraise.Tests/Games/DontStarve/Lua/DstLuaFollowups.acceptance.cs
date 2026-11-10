namespace Darkraise.Tests.Games.DontStarve.Lua;

using System.IO.Compression;
using System.Text;
using Darkraise.Games.DontStarve.Lua;

/// <summary>
/// Acceptance tests for the DST Lua follow-ups spec (2026-10-23): the framework-level statements, written from the
/// spec text alone. Method names read a&lt;n&gt;_what, one per statement (the framework forbids "A1:" in a name).
/// A15 sweeps the real game scripts when DARKRAISE_DST_INSTALL names an install, and otherwise only the miniature
/// corpus.
/// </summary>
public class DstLuaFollowupsAcceptanceTests(ITestOutputHelper output)
{
    private static readonly DstApiIndex Game = DstIndexBuilder.Build(DstMiniCorpus.Files);

    private static string? Install => Environment.GetEnvironmentVariable("DARKRAISE_DST_INSTALL") is { Length: > 0 } v ? v : null;

    // ------------------------------------------------------------------------------------------------------------
    // Hover and signature helpers

    private static string[] Split(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');

    private static DstEditorRequest Request(string text, int line, int column, bool supplyLevels)
    {
        string[] lines = Split(text);
        return new DstEditorRequest
        {
            LineCount = lines.Length,
            GetLine = i => lines[i],
            Line = line,
            Column = column,
            Analysis = LuaAnalyzer.Analyze(text, "prefabs/boost"),
            OpenLongBracketLevelAbove = supplyLevels
                ? above => LuaAnalyzer.OpenLongBracketLevel(string.Join("\n", lines.Take(above)) + "\n")
                : null,
        };
    }

    // The 0-based line and column of the n-th occurrence of `needle`.
    private static (int Line, int Column) Find(string text, string needle, int occurrence = 0)
    {
        string[] lines = Split(text);
        int seen = 0;
        for (int i = 0; i < lines.Length; i++)
        {
            int at = lines[i].IndexOf(needle, StringComparison.Ordinal);
            while (at >= 0)
            {
                if (seen++ == occurrence)
                    return (i, at);
                at = lines[i].IndexOf(needle, at + 1, StringComparison.Ordinal);
            }
        }
        throw new InvalidOperationException($"'{needle}' #{occurrence} not found");
    }

    private static DstHoverResult? HoverOn(string text, string word, int occurrence, bool supplyLevels)
    {
        var (line, column) = Find(text, word, occurrence);
        return new DstCompletionEngine(Game).Hover(Request(text, line, column + 1, supplyLevels));
    }

    // The hint for typing '(' right after `callee` (the n-th occurrence), the way the editor asks for it.
    private static DstSignatureResult? HintAfter(string text, string callee, int occurrence, bool supplyLevels)
    {
        var (line, column) = Find(text, callee + "(", occurrence);
        int paren = column + callee.Length;
        return new DstCompletionEngine(Game).Signature(Request(text, line, paren + 1, supplyLevels), line, paren);
    }

    // ------------------------------------------------------------------------------------------------------------
    // Item 1: long brackets

    private const string InLongComment = """
        local function boost(inst)
            --[[ disabled:
            inst.components.health:SetMaxHealth(150)
            ]]
            inst.components.health:SetMaxHealth(2)
        end
        """;

    private const string InLongString = """
        local function boost(inst)
            local note = [[
            inst.components.health:SetMaxHealth(150)
            ]]
            inst.components.health:SetMaxHealth(2)
        end
        """;

    private const string InLeveledString = """
        local function boost(inst)
            local note = [=[
            inst.components.health:SetMaxHealth(150) ]] still inside
            inst.components.health:SetMaxHealth(3)
            ]=]
            inst.components.health:SetMaxHealth(2)
        end
        """;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void a1_hover_inside_a_long_comment_or_long_string_opened_on_an_earlier_line_shows_nothing(bool supplyLevels)
    {
        foreach (string text in new[] { InLongComment, InLongString })
        {
            Assert.Null(HoverOn(text, "SetMaxHealth", 0, supplyLevels));
            // The same word on a code line of the same text does have a hover, so the silence is the bracket's doing.
            var live = HoverOn(text, "SetMaxHealth", 1, supplyLevels);
            Assert.NotNull(live);
            Assert.Contains("SetMaxHealth", live.Title, StringComparison.Ordinal);
        }
        // A "]]" inside a level-1 string does not end it.
        Assert.Null(HoverOn(InLeveledString, "SetMaxHealth", 0, supplyLevels));
        Assert.Null(HoverOn(InLeveledString, "SetMaxHealth", 1, supplyLevels));
        Assert.NotNull(HoverOn(InLeveledString, "SetMaxHealth", 2, supplyLevels));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void a2_typing_an_open_paren_after_a_method_inside_a_long_comment_shows_no_parameter_hint(bool supplyLevels)
    {
        foreach (string text in new[] { InLongComment, InLongString })
        {
            Assert.Null(HintAfter(text, "inst.components.health:SetMaxHealth", 0, supplyLevels));
            var live = HintAfter(text, "inst.components.health:SetMaxHealth", 1, supplyLevels);
            Assert.NotNull(live);
            Assert.Equal(["amount"], live.Parameters);
        }
    }

    private const string ClosesThenCode = """
        local function boost(inst)
            --[[ disabled:
            inst.components.health:SetMaxHealth(150)
            ]] inst.components.health:DoDelta(5)
        end
        """;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void a3_code_after_the_closer_keeps_its_hover_and_parameter_hint(bool supplyLevels)
    {
        var hover = HoverOn(ClosesThenCode, "DoDelta", 0, supplyLevels);
        Assert.NotNull(hover);
        Assert.Contains("DoDelta", hover.Title, StringComparison.Ordinal);

        var hint = HintAfter(ClosesThenCode, "inst.components.health:DoDelta", 0, supplyLevels);
        Assert.NotNull(hint);
        Assert.StartsWith("DoDelta(", hint.Label, StringComparison.Ordinal);
        Assert.Equal("amount", hint.Parameters[0]);
    }

    [Fact]
    public void a4_outside_long_brackets_hover_and_parameter_hints_are_unchanged()
    {
        const string Plain = """
            local function boost(inst)
                inst.components.health:SetMaxHealth(1)
                --[[ closed on the same line ]] inst.components.health:DoDelta(5)
                inst.components.health:DoDelta(2, 3)
            end
            """;
        foreach (bool supply in new[] { false, true })
        {
            var hover = HoverOn(Plain, "SetMaxHealth", 0, supply);
            Assert.NotNull(hover);
            Assert.Equal("Health:SetMaxHealth(amount)", hover.Title);
            Assert.Contains("components/health.lua", hover.Content, StringComparison.Ordinal);

            Assert.NotNull(HoverOn(Plain, "DoDelta", 0, supply));
            Assert.Equal(["amount"], HintAfter(Plain, "inst.components.health:SetMaxHealth", 0, supply)!.Parameters);
            var second = HintAfter(Plain, "inst.components.health:DoDelta", 1, supply);
            Assert.NotNull(second);
            Assert.StartsWith("DoDelta(amount", second.Label, StringComparison.Ordinal);
        }
    }

    // ------------------------------------------------------------------------------------------------------------
    // Item 2: the outline

    private static IReadOnlyList<LuaOutlineSymbol> Outline(string text) => LuaOutline.Build(LuaParsedText.Parse(text));

    private static IEnumerable<LuaOutlineSymbol> Flatten(IEnumerable<LuaOutlineSymbol> symbols) =>
        symbols.SelectMany(s => new[] { s }.Concat(Flatten(s.Children)));

    [Fact]
    public void a5_a_class_lists_the_methods_declared_below_it()
    {
        const string Component = """
            local Charge = Class(function(self, inst)
                self.inst = inst
            end)

            function Charge:Use()
            end

            return Charge
            """;
        var outline = Outline(Component);

        var charge = Assert.Single(outline);
        Assert.Equal("Charge", charge.Name);
        Assert.Equal(LuaOutlineKind.Class, charge.Kind);
        var use = Assert.Single(charge.Children);
        Assert.Equal("Use", use.Name);
        Assert.Equal("()", use.Detail);
    }

    [Fact]
    public void a6_a_prefab_file_lists_its_function_and_the_prefab()
    {
        const string Item = """
            local assets = {}

            local function fn()
                local inst = CreateEntity()
                return inst
            end

            return Prefab("myitem", fn, assets)
            """;
        var names = Outline(Item).Select(s => s.Name).ToList();

        Assert.Contains("fn", names);
        Assert.Contains("Prefab(\"myitem\")", names);
    }

    [Theory]
    [InlineData("local common_postinit = function(inst)", "local master_postinit = function(inst)")]
    [InlineData("local function common_postinit(inst)", "local function master_postinit(inst)")]
    public void a6_a_character_prefab_lists_its_postinits_and_the_character(string common, string master)
    {
        string character = $$"""
            local MakePlayerCharacter = require "prefabs/player_common"
            local assets = {}

            {{common}}
                inst:AddTag("esctemplate")
            end

            {{master}}
                inst.soundsname = "willow"
            end

            return MakePlayerCharacter("esctemplate", {}, assets, common_postinit, master_postinit)
            """;
        var names = Flatten(Outline(character)).Select(s => s.Name).ToList();

        Assert.Contains("common_postinit", names);
        Assert.Contains("master_postinit", names);
        Assert.Contains("MakePlayerCharacter(\"esctemplate\")", names);
    }

    [Fact]
    public void a7_a_post_init_call_in_modmain_appears_named_by_callee_and_prefab_and_spans_the_call()
    {
        const string Main = """
            local x = 1

            AddPrefabPostInit("beefalo", function(inst)
                inst:AddTag("tame")
                inst:AddTag("calm")
            end)

            local y = 2
            """;
        var symbol = Assert.Single(Outline(Main), s => s.Name == "AddPrefabPostInit(\"beefalo\")");

        Assert.Equal(2, symbol.Line);
        Assert.Equal(5, symbol.EndLine);
    }

    // ------------------------------------------------------------------------------------------------------------
    // Item 3: syntax errors

    private static IReadOnlyList<LuaProblem> Syntax(string text) => LuaSyntaxCheck.Check(LuaParsedText.Parse(text));

    [Fact]
    public void a14_a_rejected_statement_is_an_error_with_the_parsers_message_and_valid_code_is_clean()
    {
        const string Broken = "local a = 1\nlocal b = = 2\nlocal c = 3\n";
        var problems = Syntax(Broken);

        var problem = Assert.Single(problems);
        Assert.Equal(1, problem.Line);
        Assert.Equal(LuaProblemSeverity.Error, problem.Severity);
        string parserMessage = LuaParsedText.Parse(Broken).Chunk.Errors[0].Message;
        Assert.False(string.IsNullOrWhiteSpace(parserMessage));
        Assert.Equal(parserMessage, problem.Message);
        Assert.InRange(problem.StartColumn, 0, "local b = = 2".Length);
        Assert.True(problem.EndColumn > problem.StartColumn);

        Assert.Empty(Syntax("local a = 1\nlocal b = 2\n"));
    }

    [Fact]
    public void a15_no_script_of_the_game_corpus_gets_a_syntax_problem()
    {
        var offenders = new List<string>();
        int checkedCount = 0;
        foreach (var file in DstMiniCorpus.Files.Concat(DstMiniCorpus.ModFiles))
        {
            checkedCount++;
            if (Syntax(file.Text).Count > 0)
                offenders.Add(file.ModulePath);
        }
        Assert.Empty(offenders);
        if (Install is not { } install)
        {
            output.WriteLine($"DARKRAISE_DST_INSTALL not set: only the miniature corpus ({checkedCount} files) was swept");
            return;
        }
        int sampled = 0;
        using var archive = ZipFile.OpenRead(Path.Combine(install, "data", "databundles", "scripts.zip"));
        foreach (var entry in archive.Entries)
        {
            string name = entry.FullName.Replace('\\', '/');
            if (
                !name.StartsWith("scripts/", StringComparison.OrdinalIgnoreCase)
                || !name.EndsWith(".lua", StringComparison.OrdinalIgnoreCase)
            )
                continue;
            using var stream = entry.Open();
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            byte[] bytes = buffer.ToArray();
            if (bytes.Length >= 4 && bytes[0] == 0x1B && bytes[1] == (byte)'L')
                continue;
            string text = new UTF8Encoding(false).GetString(bytes);
            sampled++;
            if (Syntax(text).Count > 0)
                offenders.Add(name);
        }
        output.WriteLine($"swept {sampled} game scripts from {install}");
        Assert.True(sampled > 1000, $"only {sampled} scripts were swept");
        Assert.Empty(offenders);
    }

    [Fact]
    public void a41_an_unclosed_long_comment_or_long_string_is_one_error_at_its_opener()
    {
        var comment = Syntax("local a = 1\n--[[ never closed\nlocal b = 2\n");
        var c = Assert.Single(comment);
        Assert.Equal(1, c.Line);
        Assert.Equal(0, c.StartColumn);
        Assert.Equal(LuaProblemSeverity.Error, c.Severity);
        Assert.Equal("Unfinished long comment: everything after this line is commented out", c.Message);

        var text = Syntax("local a = 1\nlocal s = [[ never closed\nlocal b = 2\n");
        var s = Assert.Single(text);
        Assert.Equal(1, s.Line);
        Assert.Equal("local s = ".Length, s.StartColumn);
        Assert.Equal(LuaProblemSeverity.Error, s.Severity);
        Assert.StartsWith("Unfinished long string", s.Message, StringComparison.Ordinal);

        Assert.Empty(Syntax("--[[ closed ]]\nlocal s = [[ closed ]]\n"));
    }

    // ------------------------------------------------------------------------------------------------------------
    // Item 3: modinfo.lua

    private static IReadOnlyList<LuaProblem> ModInfo(string text, Func<string, bool>? exists = null) =>
        DstModInfo.Check(LuaParsedText.Parse(text), exists ?? (_ => true));

    private static string Info(string api, params string[] omit)
    {
        var fields = new Dictionary<string, string>
        {
            ["name"] = "name = \"My Mod\"",
            ["description"] = "description = \"d\"",
            ["author"] = "author = \"me\"",
            ["version"] = "version = \"1.0\"",
            ["dst_compatible"] = "dst_compatible = true",
        };
        var lines = fields.Where(f => !omit.Contains(f.Key)).Select(f => f.Value).ToList();
        if (api.Length > 0)
            lines.Add(api);
        return string.Join("\n", lines) + "\n";
    }

    private const string OldApi = "Old API: the game lists this mod as out of date (game API is 10)";

    [Fact]
    public void a16_a_missing_required_field_is_an_error_at_api_10_and_a_warning_below()
    {
        var at10 = ModInfo(Info("api_version = 10", "author"));
        var error = Assert.Single(at10);
        Assert.Equal(LuaProblemSeverity.Error, error.Severity);
        Assert.Equal(0, error.Line);
        Assert.StartsWith(
            "The game will not load this mod. These fields are required: ",
            error.Message,
            StringComparison.Ordinal
        );
        Assert.Contains("author", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "name",
            error.Message["The game will not load this mod. These fields are required: ".Length..],
            StringComparison.Ordinal
        );

        var at6 = ModInfo(Info("api_version = 6", "author"));
        Assert.DoesNotContain(at6, p => p.Severity == LuaProblemSeverity.Error);
        var required = Assert.Single(at6, p => p.Message.Contains("required once api_version is 10", StringComparison.Ordinal));
        Assert.Equal(LuaProblemSeverity.Warning, required.Severity);
        Assert.Contains("author", required.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(at6, p => p.Message.StartsWith("The game will not load", StringComparison.Ordinal));
    }

    [Fact]
    public void a17_old_missing_and_future_api_versions_and_the_dst_override()
    {
        foreach (string api in new[] { "api_version = 6", "" })
        {
            var problems = ModInfo(Info(api));
            var old = Assert.Single(problems, p => p.Message == OldApi);
            Assert.Equal(LuaProblemSeverity.Warning, old.Severity);
        }

        var future = Assert.Single(ModInfo(Info("api_version = 11")));
        Assert.Equal(LuaProblemSeverity.Error, future.Severity);
        Assert.Equal("api_version is in the future; the game refuses to load this mod (game API is 10)", future.Message);

        var overridden = ModInfo(Info("api_version = 6\napi_version_dst = 10"));
        Assert.DoesNotContain(overridden, p => p.Message == OldApi);
        Assert.DoesNotContain(overridden, p => p.Message.StartsWith("api_version is in the future", StringComparison.Ordinal));
        Assert.Empty(overridden);
    }

    [Fact]
    public void a18_missing_dst_compatible_and_the_two_client_flags()
    {
        const string Text =
            "Does not say it is compatible with Don't Starve Together; the game warns that it may not work properly.";

        var at10 = ModInfo(Info("api_version = 10", "dst_compatible"));
        var warning = Assert.Single(at10);
        Assert.Equal(LuaProblemSeverity.Warning, warning.Severity);
        Assert.Equal(Text, warning.Message);

        var at6 = ModInfo(Info("api_version = 6", "dst_compatible"));
        var info = Assert.Single(at6, p => p.Message == Text);
        Assert.Equal(LuaProblemSeverity.Info, info.Severity);

        string both = Info("api_version = 10") + "client_only_mod = true\nall_clients_require_mod = true\n";
        var clash = Assert.Single(ModInfo(both));
        Assert.Equal(LuaProblemSeverity.Warning, clash.Severity);
        Assert.Equal("client_only_mod and all_clients_require_mod are mutually exclusive.", clash.Message);
        Assert.Equal(
            Split(both).ToList().FindIndex(l => l.StartsWith("all_clients_require_mod", StringComparison.Ordinal)),
            clash.Line
        );
    }

    [Fact]
    public void a19_a_missing_icon_file_is_a_warning_on_the_icon_assignment()
    {
        string text = Info("api_version = 10") + "icon_atlas = \"modicon.xml\"\nicon = \"modicon.tex\"\n";
        int iconLine = Split(text).ToList().FindIndex(l => l.StartsWith("icon = ", StringComparison.Ordinal));

        var missing = ModInfo(text, path => path == "modicon.xml");
        var warning = Assert.Single(missing);
        Assert.Equal(LuaProblemSeverity.Warning, warning.Severity);
        Assert.Equal(iconLine, warning.Line);
        Assert.Equal("The game drops this icon: modicon.tex is not in the mod folder.", warning.Message);

        Assert.Empty(ModInfo(text, path => path is "modicon.xml" or "modicon.tex"));
    }

    [Fact]
    public void a20_a_misspelled_key_is_named_and_other_unknown_names_are_ignored()
    {
        string text = Info("api_version = 10") + "athor = \"me\"\nlocal helper = 1\nmy_settings = {}\n";
        var lines = Split(text).ToList();

        var problem = Assert.Single(ModInfo(text));
        Assert.Equal(LuaProblemSeverity.Warning, problem.Severity);
        Assert.Equal("Unknown modinfo key 'athor'; did you mean 'author'?", problem.Message);
        Assert.Equal(lines.FindIndex(l => l.StartsWith("athor", StringComparison.Ordinal)), problem.Line);
    }

    [Fact]
    public void a21_configuration_option_shapes_are_checked_and_section_headers_are_exempt()
    {
        const string Options = """
            configuration_options = {
                { name = "a", label = "A", options = { { description = "x", data = 1 } }, default = 1 },
                { name = "b", label = "B", options = { { description = "x", data = 1 } } },
                { name = "c", label = "C", options = { { description = "x", data = 1 } }, default = 2 },
                { name = "a", label = "A again", options = { { description = "x", data = 1 } }, default = 1 },
                { name = "", label = "Section one", options = { { description = "", data = "" } }, default = "" },
                { name = "", label = "Section two", options = { { description = "", data = "" } }, default = "" },
            }
            """;
        string text = Info("api_version = 10") + Options + "\n";
        int first = Split(text).ToList().FindIndex(l => l.StartsWith("configuration_options", StringComparison.Ordinal));

        var problems = ModInfo(text);

        var hidden = Assert.Single(problems, p => p.Line == first + 2);
        Assert.Equal(LuaProblemSeverity.Warning, hidden.Severity);
        Assert.Equal("The game's configuration screen hides this option: it needs name, options and default.", hidden.Message);
        var badDefault = Assert.Single(problems, p => p.Line == first + 3);
        Assert.Equal(LuaProblemSeverity.Warning, badDefault.Severity);
        string[] lines = Split(text);
        int defaultAt = lines[first + 3].LastIndexOf("default = 2", StringComparison.Ordinal);
        Assert.True(badDefault.StartColumn >= defaultAt, "the warning sits on the default");
        var duplicate = Assert.Single(problems, p => p.Line == first + 4);
        Assert.Equal(LuaProblemSeverity.Warning, duplicate.Severity);
        Assert.Equal("Another option already uses this name; the game matches saved values by name.", duplicate.Message);
        Assert.DoesNotContain(problems, p => p.Line >= first + 5);
        Assert.DoesNotContain(problems, p => p.Line == first + 1);
        Assert.Equal(3, problems.Count);
    }

    [Fact]
    public void a22_a_value_that_is_not_a_literal_is_never_judged()
    {
        const string Text = """
            local n = 1
            name = "v" .. n
            description = ChooseTranslationTable({ en = "d" })
            author = who
            version = ver
            api_version = apiver
            dst_compatible = flag
            client_only_mod = a
            all_clients_require_mod = b
            icon_atlas = atlas
            icon = ico
            priority = prio
            forumthread = thread
            configuration_options = MakeOptions()
            """;
        Assert.Empty(ModInfo(Text, _ => false));

        const string Mixed = """
            name = ChooseTranslationTable({ en = "d" })
            description = "d" .. n
            author = who
            version = "1"
            api_version = apiver
            dst_compatible = flag
            """;
        Assert.Empty(ModInfo(Mixed, _ => false));
    }

    [Fact]
    public void a47_a_value_of_the_wrong_kind_is_a_warning_and_a_string_api_version_an_error()
    {
        string text = Info("api_version = \"10\"", "name") + "name = 5\n";
        var problems = ModInfo(text);

        var name = Assert.Single(problems, p => p.Message == "name should be a string");
        Assert.Equal(LuaProblemSeverity.Warning, name.Severity);
        var api = Assert.Single(
            problems,
            p => p.Message == "api_version must be a number; the game's version check fails on a string"
        );
        Assert.Equal(LuaProblemSeverity.Error, api.Severity);
    }

    // ------------------------------------------------------------------------------------------------------------
    // Item 3: modmain.lua references

    private static IReadOnlyList<LuaProblem> References(
        string text,
        Func<string, bool> prefab,
        Func<string, string, bool>? asset
    ) => DstModChecks.CheckReferences(LuaParsedText.Parse(text), checkPrefabFiles: true, prefab, asset);

    [Fact]
    public void a25_a_prefab_file_naming_no_module_is_a_warning_on_the_string()
    {
        const string Main = """
            PrefabFiles = {
                "nosuchprefab",
                "myitem",
                "beefalo",
            }
            """;
        var known = new HashSet<string> { "prefabs/myitem", "prefabs/beefalo" };
        var problems = References(Main, known.Contains, null);

        var warning = Assert.Single(problems);
        Assert.Equal(LuaProblemSeverity.Warning, warning.Severity);
        Assert.Equal(1, warning.Line);
        Assert.Equal("No prefab file prefabs/nosuchprefab.lua in this mod or the game.", warning.Message);
        string line = Split(Main)[1];
        Assert.True(warning.StartColumn <= line.IndexOf("nosuchprefab", StringComparison.Ordinal));
        Assert.True(warning.EndColumn >= line.IndexOf("nosuchprefab", StringComparison.Ordinal) + "nosuchprefab".Length);
    }

    [Fact]
    public void a26_an_asset_path_missing_everywhere_is_a_warning_and_a_present_one_is_not()
    {
        const string Main = """
            Assets = {
                Asset("ANIM", "anim/missing.zip"),
                Asset("ANIM", "anim/present.zip"),
            }
            """;
        var problems = References(Main, _ => true, (_, path) => path == "anim/present.zip");

        var warning = Assert.Single(problems);
        Assert.Equal(LuaProblemSeverity.Warning, warning.Severity);
        Assert.Equal(1, warning.Line);

        Assert.Empty(References(Main, _ => true, null));
    }

    // ------------------------------------------------------------------------------------------------------------
    // Item 4: the index cache

    [Fact]
    public void a39_a_format_1_cache_is_refused_by_the_loader_and_the_current_format_is_2()
    {
        Assert.Equal(2, DstApiIndex.FormatVersion);
        string path = Path.Combine(Path.GetTempPath(), "dst-format1-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(
                path,
                "{\"format\":1,\"files\":0,\"errorFiles\":[],\"components\":{},\"classes\":{},\"prefabs\":{},\"functions\":{}}"
            );
            Assert.ThrowsAny<Exception>(() => DstApiIndexJson.Load(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void a39_a_rebuilt_index_finds_prefab_locations_through_a_definition_query()
    {
        const string Code = "local function f(inst)\n    SpawnPrefab(\"beefalo\")\nend\n";
        string[] lines = Split(Code);
        var (line, column) = Find(Code, "beefalo");
        var request = new DstEditorRequest
        {
            LineCount = lines.Length,
            GetLine = i => lines[i],
            Line = line,
            Column = column + 2,
            Analysis = LuaAnalyzer.Analyze(Code, "prefabs/probe"),
        };

        var definition = new DstCompletionEngine(Game).Definition(request);

        Assert.NotNull(definition);
        Assert.Null(definition.Reason);
        Assert.Equal("prefabs/beefalo", definition.Path);
        string[] beefalo = Split(DstMiniCorpus.Beefalo);
        Assert.Equal(Array.FindIndex(beefalo, l => l.Contains("Prefab(\"beefalo\"", StringComparison.Ordinal)), definition.Line);
    }
}
