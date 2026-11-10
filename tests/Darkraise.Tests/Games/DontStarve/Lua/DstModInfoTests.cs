namespace Darkraise.Tests.Games.DontStarve.Lua;

using Darkraise.Games.DontStarve.Lua;

public class DstModInfoTests
{
    private const string OldApi = "Old API: the game lists this mod as out of date (game API is 10)";
    private const string NotDstCompatible =
        "Does not say it is compatible with Don't Starve Together; the game warns that it may not work properly.";

    private static readonly string[] Complete =
    [
        "name = \"Test\"",
        "description = \"A test mod.\"",
        "author = \"me\"",
        "version = \"1.0\"",
        "api_version = 10",
        "dst_compatible = true",
    ];

    // The complete file with each change replacing that key's line (a null value drops it); a key the file does not
    // have is appended.
    private static string ModInfo(params (string Key, string? Value)[] changes)
    {
        var lines = Complete.ToList();
        foreach (var (key, value) in changes)
        {
            int at = lines.FindIndex(l => l.StartsWith(key + " =", StringComparison.Ordinal));
            if (value is null)
            {
                if (at >= 0)
                    lines.RemoveAt(at);
            }
            else if (at >= 0)
            {
                lines[at] = key + " = " + value;
            }
            else
            {
                lines.Add(key + " = " + value);
            }
        }
        return string.Join("\n", lines);
    }

    private static IReadOnlyList<LuaProblem> Check(string text, Func<string, bool>? exists = null) =>
        DstModInfo.Check(LuaParsedText.Parse(text), exists ?? (_ => true));

    private static int LineOf(string text, string start) =>
        Array.FindIndex(LuaAnalyzer.SplitLines(text), l => l.StartsWith(start, StringComparison.Ordinal));

    private static readonly int FirstLineEnd = Complete[0].Length;

    [Fact]
    public void Keys_AreTheOnesTheGameReads_AndTheEnvironmentHasThree()
    {
        Assert.Equal(
            new[]
            {
                "name",
                "description",
                "author",
                "version",
                "version_compatible",
                "forumthread",
                "api_version",
                "api_version_dst",
                "priority",
                "dont_starve_compatible",
                "reign_of_giants_compatible",
                "dst_compatible",
                "client_only_mod",
                "all_clients_require_mod",
                "standalone",
                "restart_required",
                "icon_atlas",
                "icon",
                "server_filter_tags",
                "game_modes",
                "mod_dependencies",
                "configuration_options",
                "forcemanifest",
            },
            DstModInfo.Keys.Select(k => k.Name)
        );
        Assert.All(DstModInfo.Keys, k => Assert.False(string.IsNullOrWhiteSpace(k.Description)));
        Assert.Equal(DstValueKind.Number, DstModInfo.Keys.Single(k => k.Name == "api_version").Kind);
        Assert.Equal(DstValueKind.Table, DstModInfo.Keys.Single(k => k.Name == "configuration_options").Kind);
        Assert.Equal(new[] { "folder_name", "locale", "ChooseTranslationTable" }, DstModInfo.EnvironmentNames);
        Assert.Empty(Check(ModInfo()));
    }

    [Fact]
    public void A16_MissingRequiredField_IsAnErrorAtApi10_AndAWarningBelow()
    {
        Assert.Equal(
            new[]
            {
                new LuaProblem(
                    0,
                    0,
                    FirstLineEnd,
                    LuaProblemSeverity.Error,
                    "The game will not load this mod. These fields are required: author"
                ),
            },
            Check(ModInfo(("author", null)))
        );
        var below = Check(ModInfo(("author", null), ("api_version", "6")));
        Assert.Contains(
            new LuaProblem(0, 0, FirstLineEnd, LuaProblemSeverity.Warning, "These fields are required once api_version is 10: author"),
            below
        );
        Assert.DoesNotContain(below, p => p.Severity == LuaProblemSeverity.Error);
    }

    [Fact]
    public void A17_ApiVersion_FollowsTheLoadersThreeBranches()
    {
        string old = ModInfo(("api_version", "6"));
        Assert.Equal(new[] { new LuaProblem(LineOf(old, "api_version"), 14, 15, LuaProblemSeverity.Warning, OldApi) }, Check(old));
        Assert.Equal(
            new[] { new LuaProblem(0, 0, FirstLineEnd, LuaProblemSeverity.Warning, OldApi) },
            Check(ModInfo(("api_version", null)))
        );
        string future = ModInfo(("api_version", "11"));
        Assert.Equal(
            new[]
            {
                new LuaProblem(
                    LineOf(future, "api_version"),
                    14,
                    16,
                    LuaProblemSeverity.Error,
                    "api_version is in the future; the game refuses to load this mod (game API is 10)"
                ),
            },
            Check(future)
        );
        Assert.Empty(Check(ModInfo(("api_version", "6"), ("api_version_dst", "10"))));
    }

    [Fact]
    public void A18_MissingDstCompatible_WarnsAt10_HintsBelow_AndBothClientFlagsWarn()
    {
        Assert.Equal(
            new[] { new LuaProblem(0, 0, FirstLineEnd, LuaProblemSeverity.Warning, NotDstCompatible) },
            Check(ModInfo(("dst_compatible", null)))
        );
        var below = Check(ModInfo(("dst_compatible", null), ("api_version", "6")));
        Assert.Contains(new LuaProblem(0, 0, FirstLineEnd, LuaProblemSeverity.Info, NotDstCompatible), below);
        Assert.Equal(2, below.Count);
        string both = ModInfo(("client_only_mod", "true"), ("all_clients_require_mod", "true"));
        Assert.Equal(
            new[]
            {
                new LuaProblem(
                    LineOf(both, "all_clients_require_mod"),
                    0,
                    "all_clients_require_mod".Length,
                    LuaProblemSeverity.Warning,
                    "client_only_mod and all_clients_require_mod are mutually exclusive."
                ),
            },
            Check(both)
        );
    }

    [Fact]
    public void A19_IconFileMissing_WarnsOnItsAssignment_AndPathsFollowTheAtlasFolder()
    {
        string text = ModInfo(("icon_atlas", "\"modicon.xml\""), ("icon", "\"modicon.tex\""));
        Assert.Equal(
            new[]
            {
                new LuaProblem(
                    LineOf(text, "icon ="),
                    7,
                    20,
                    LuaProblemSeverity.Warning,
                    "The game drops this icon: modicon.tex is not in the mod folder."
                ),
            },
            Check(text, p => p == "modicon.xml")
        );
        Assert.Empty(Check(text, _ => true));
        var asked = new List<string>();
        Check(
            ModInfo(("icon_atlas", "\"images/modicon.xml\""), ("icon", "\"modicon.tex\"")),
            p =>
            {
                asked.Add(p);
                return true;
            }
        );
        Assert.Equal(new[] { "images/modicon.xml", "images/modicon.tex" }, asked);
    }

    [Fact]
    public void A20_MisspelledKey_SuggestsTheKnownOne_OtherNamesGetNothing()
    {
        string text = ModInfo(("athor", "\"me\""), ("my_settings", "{}")) + "\nlocal helper = 1";
        Assert.Equal(
            new[]
            {
                new LuaProblem(
                    LineOf(text, "athor"),
                    0,
                    5,
                    LuaProblemSeverity.Warning,
                    "Unknown modinfo key 'athor'; did you mean 'author'?"
                ),
            },
            Check(text)
        );
    }

    [Fact]
    public void A21_ConfigurationOptions_HiddenOption_UnmatchedDefault_AndDuplicateName()
    {
        string text =
            ModInfo()
            + "\n"
            + string.Join(
                "\n",
                "configuration_options =",
                "{",
                "    { name = \"speed\", label = \"Speed\", options = { { description = \"Slow\", data = 1 }, { description = \"Fast\", data = 2 } } },",
                "    { name = \"size\", options = { { description = \"Small\", data = \"s\" } }, default = \"m\" },",
                "    { name = \"speed\", options = { { description = \"On\", data = true } }, default = true },",
                "    { name = \"\", label = \"Section\", options = { { description = \"\", data = 0 } }, default = 0 },",
                "    { name = \"\", label = \"Section 2\" },",
                "}"
            );
        string[] lines = LuaAnalyzer.SplitLines(text);
        int hidden = LineOf(text, "    { name = \"speed\", label");
        int size = LineOf(text, "    { name = \"size\"");
        int second = LineOf(text, "    { name = \"speed\", options");
        int defaultColumn = lines[size].IndexOf("\"m\"", StringComparison.Ordinal);
        int nameColumn = lines[second].IndexOf("\"speed\"", StringComparison.Ordinal);
        Assert.Equal(
            new[]
            {
                new LuaProblem(
                    hidden,
                    4,
                    lines[hidden].LastIndexOf('}') + 1,
                    LuaProblemSeverity.Warning,
                    "The game's configuration screen hides this option: it needs name, options and default."
                ),
                new LuaProblem(
                    size,
                    defaultColumn,
                    defaultColumn + 3,
                    LuaProblemSeverity.Warning,
                    "No option's data equals this default, so the configuration screen cannot select it."
                ),
                new LuaProblem(
                    second,
                    nameColumn,
                    nameColumn + 7,
                    LuaProblemSeverity.Warning,
                    "Another option already uses this name; the game matches saved values by name."
                ),
            },
            Check(text)
        );
    }

    [Fact]
    public void A22_NonLiteralValues_AreNeverJudged()
    {
        string text = string.Join(
            "\n",
            "name = ChooseTranslationTable({ \"Test\", zh = \"x\" })",
            "description = \"v\" .. n",
            "author = someone",
            "version = \"1.0\"",
            "api_version = api",
            "dst_compatible = true",
            "icon_atlas = atlas",
            "icon = \"modicon.tex\"",
            "client_only_mod = flag",
            "all_clients_require_mod = true",
            "configuration_options = MakeOptions()"
        );
        Assert.Empty(Check(text, _ => false));
    }

    [Fact]
    public void A47_WrongKindOfLiteral_Warns_AndAStringApiVersionIsAnError()
    {
        Assert.Equal(
            new[] { new LuaProblem(0, 7, 8, LuaProblemSeverity.Warning, "name should be a string") },
            Check(ModInfo(("name", "5")))
        );
        string text = ModInfo(("api_version", "\"10\""));
        Assert.Equal(
            new[]
            {
                new LuaProblem(
                    LineOf(text, "api_version"),
                    14,
                    18,
                    LuaProblemSeverity.Error,
                    "api_version must be a number; the game's version check fails on a string"
                ),
            },
            Check(text)
        );
    }
}
