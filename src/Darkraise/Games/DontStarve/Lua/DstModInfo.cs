namespace Darkraise.Games.DontStarve.Lua;

using System.Globalization;

public enum DstValueKind
{
    String,
    Number,
    Boolean,
    Table,
}

/// <summary>A key the game reads from modinfo.lua, the kind of value it expects, and one line on what it does.</summary>
public sealed record DstModInfoKey(string Name, DstValueKind Kind, string Description);

/// <summary>
/// modinfo.lua as the game loads it (ModIndex:InitializeModInfo): the keys it reads, and checks that mirror the
/// loader's branches on the API version (game API 10), its required fields, its icon path rule and the configuration
/// screen's option filter. Only literal values are judged; a call, a concatenation or a variable never is.
/// </summary>
public static class DstModInfo
{
    private const int GameApi = 10;
    private const string OldApi = "Old API: the game lists this mod as out of date (game API is 10)";
    private const string FutureApi = "api_version is in the future; the game refuses to load this mod (game API is 10)";
    private const string ApiString = "api_version must be a number; the game's version check fails on a string";
    private const string NotDstCompatible =
        "Does not say it is compatible with Don't Starve Together; the game warns that it may not work properly.";
    private const string BothClientFlags = "client_only_mod and all_clients_require_mod are mutually exclusive.";
    private const string HiddenOption =
        "The game's configuration screen hides this option: it needs name, options and default.";
    private const string UnmatchedDefault =
        "No option's data equals this default, so the configuration screen cannot select it.";
    private const string DuplicateName = "Another option already uses this name; the game matches saved values by name.";

    private static readonly string[] RequiredKeys = ["name", "description", "author", "version"];

    public static IReadOnlyList<DstModInfoKey> Keys { get; } =
    [
        new("name", DstValueKind.String, "The mod's name in the mods list."),
        new("description", DstValueKind.String, "The text shown under the mod's name in the mods list."),
        new("author", DstValueKind.String, "Who made the mod."),
        new("version", DstValueKind.String, "The mod's version; the game reloads this file when it changes."),
        new(
            "version_compatible",
            DstValueKind.String,
            "The oldest version a client may have to join a server running this mod; defaults to version."
        ),
        new("forumthread", DstValueKind.String, "The Klei forum thread for the mod."),
        new("api_version", DstValueKind.Number, "The mod API this mod is written for; the game's API is 10."),
        new("api_version_dst", DstValueKind.Number, "The mod API for Don't Starve Together; used instead of api_version when set."),
        new("priority", DstValueKind.Number, "Load order: mods with a higher priority load first."),
        new("dont_starve_compatible", DstValueKind.Boolean, "Whether the mod works in single-player Don't Starve."),
        new("reign_of_giants_compatible", DstValueKind.Boolean, "Whether the mod works with Reign of Giants."),
        new(
            "dst_compatible",
            DstValueKind.Boolean,
            "Whether the mod works in Don't Starve Together; the game warns when it is missing."
        ),
        new("client_only_mod", DstValueKind.Boolean, "The mod runs only for the player who enables it; servers never need it."),
        new("all_clients_require_mod", DstValueKind.Boolean, "Every player joining a server running this mod downloads it."),
        new("standalone", DstValueKind.Boolean, "Loading this mod loads no other mod."),
        new("restart_required", DstValueKind.Boolean, "Enabling or disabling this mod restarts the game."),
        new("icon_atlas", DstValueKind.String, "The mod icon's atlas (.xml), relative to the mod folder."),
        new("icon", DstValueKind.String, "The mod icon's texture (.tex), relative to the atlas's folder."),
        new("server_filter_tags", DstValueKind.Table, "Tags the server browser lists for servers running this mod."),
        new("game_modes", DstValueKind.Table, "Game modes the mod adds: tables with name, label, description and settings."),
        new("mod_dependencies", DstValueKind.Table, "Workshop mods this mod needs; the game offers to enable them."),
        new("configuration_options", DstValueKind.Table, "The options players set in the mod's configuration screen."),
        new("forcemanifest", DstValueKind.Boolean, "Whether the game loads the mod's file manifest; on by default for Workshop mods."),
    ];

    public static IReadOnlyList<string> EnvironmentNames { get; } = ["folder_name", "locale", "ChooseTranslationTable"];

    private static readonly Dictionary<string, DstModInfoKey> KeysByName = Keys.ToDictionary(
        k => k.Name,
        StringComparer.Ordinal
    );

    private enum Api
    {
        Missing,
        Below,
        Exact,
        Above,
        Unknown,
    }

    private sealed record Assignment(string Name, NameExpression Target, LuaExpression Value, bool TopLevel);

    /// <summary>The problems in a modinfo.lua. <paramref name="modFileExists"/> takes a path relative to the mod
    /// folder with '/' separators.</summary>
    public static IReadOnlyList<LuaProblem> Check(LuaParsedText parsed, Func<string, bool> modFileExists)
    {
        ArgumentNullException.ThrowIfNull(parsed);
        ArgumentNullException.ThrowIfNull(modFileExists);
        var assignments = new List<Assignment>();
        Collect(parsed.Chunk.Body, assignments, topLevel: true);
        string[] lines = parsed.Lines;
        var problems = new List<LuaProblem>();
        var api = CheckApi(assignments, lines, problems);
        CheckRequired(assignments, api, lines, problems);
        CheckClients(assignments, api, lines, problems);
        CheckIcon(assignments, lines, modFileExists, problems);
        CheckEachAssignment(assignments, lines, problems);
        CheckOptions(assignments, lines, problems);
        return [.. problems.OrderBy(p => p.Line).ThenBy(p => p.StartColumn)];
    }

    private static void Collect(LuaBlock block, List<Assignment> into, bool topLevel)
    {
        foreach (var statement in block.Statements)
        {
            switch (statement)
            {
                case AssignStatement assign:
                    for (int i = 0; i < assign.Targets.Count && i < assign.Values.Count; i++)
                    {
                        if (assign.Targets[i] is NameExpression target)
                            into.Add(new Assignment(target.Name, target, assign.Values[i], topLevel));
                    }
                    break;
                case IfStatement ifStatement:
                    foreach (var clause in ifStatement.Clauses)
                        Collect(clause.Body, into, topLevel: false);
                    if (ifStatement.Else is { } elseBlock)
                        Collect(elseBlock, into, topLevel: false);
                    break;
                case DoStatement doStatement:
                    Collect(doStatement.Body, into, topLevel);
                    break;
                default:
                    break;
            }
        }
    }

    private static bool Present(List<Assignment> assignments, string name) => assignments.Exists(a => a.Name == name);

    // The assignment a cross-key check may read: the file's only one for the key, made outside any branch.
    private static Assignment? Single(List<Assignment> assignments, string name)
    {
        Assignment? found = null;
        foreach (var assignment in assignments)
        {
            if (assignment.Name != name)
                continue;
            if (found is not null)
                return null;
            found = assignment;
        }
        return found is { TopLevel: true } ? found : null;
    }

    private static Api CheckApi(List<Assignment> assignments, string[] lines, List<LuaProblem> problems)
    {
        string key = Present(assignments, "api_version_dst") ? "api_version_dst" : "api_version";
        if (!Present(assignments, key))
        {
            problems.Add(LuaProblems.OnLine(0, lines, LuaProblemSeverity.Warning, OldApi));
            return Api.Missing;
        }
        if (Single(assignments, key) is not { } assignment || Number(assignment.Value) is not { } version)
            return Api.Unknown;
        if (version < GameApi)
        {
            problems.Add(LuaProblems.On(assignment.Value, lines, LuaProblemSeverity.Warning, OldApi));
            return Api.Below;
        }
        if (version > GameApi)
        {
            problems.Add(LuaProblems.On(assignment.Value, lines, LuaProblemSeverity.Error, FutureApi));
            return Api.Above;
        }
        return Api.Exact;
    }

    private static void CheckRequired(List<Assignment> assignments, Api api, string[] lines, List<LuaProblem> problems)
    {
        var missing = RequiredKeys.Where(key => !Present(assignments, key)).ToList();
        if (missing.Count == 0)
            return;
        string fields = string.Join(", ", missing);
        problems.Add(
            api == Api.Exact
                ? LuaProblems.OnLine(
                    0,
                    lines,
                    LuaProblemSeverity.Error,
                    "The game will not load this mod. These fields are required: " + fields
                )
                : LuaProblems.OnLine(0, lines, LuaProblemSeverity.Warning, "These fields are required once api_version is 10: " + fields)
        );
    }

    private static void CheckClients(List<Assignment> assignments, Api api, string[] lines, List<LuaProblem> problems)
    {
        if (!Present(assignments, "dst_compatible") && api is Api.Exact or Api.Below or Api.Missing)
            problems.Add(
                LuaProblems.OnLine(0, lines, api == Api.Exact ? LuaProblemSeverity.Warning : LuaProblemSeverity.Info, NotDstCompatible)
            );
        if (
            Single(assignments, "client_only_mod") is { Value: TrueExpression } clientOnly
            && Single(assignments, "all_clients_require_mod") is { Value: TrueExpression } allClients
        )
        {
            var second =
                (allClients.Target.Line, allClients.Target.Column).CompareTo((clientOnly.Target.Line, clientOnly.Target.Column)) > 0
                    ? allClients
                    : clientOnly;
            problems.Add(LuaProblems.On(second.Target, lines, LuaProblemSeverity.Warning, BothClientFlags));
        }
    }

    private static void CheckIcon(
        List<Assignment> assignments,
        string[] lines,
        Func<string, bool> modFileExists,
        List<LuaProblem> problems
    )
    {
        if (
            Single(assignments, "icon_atlas") is not { Value: StringExpression { Value.Length: > 0 } atlas }
            || Single(assignments, "icon") is not { Value: StringExpression { Value.Length: > 0 } icon }
        )
            return;
        string atlasPath = atlas.Value.Replace('\\', '/');
        string iconPath = atlasPath[..(atlasPath.LastIndexOf('/') + 1)] + icon.Value.Replace('\\', '/');
        if (!modFileExists(atlasPath))
            problems.Add(LuaProblems.On(atlas, lines, LuaProblemSeverity.Warning, DroppedIcon(atlasPath)));
        if (!modFileExists(iconPath))
            problems.Add(LuaProblems.On(icon, lines, LuaProblemSeverity.Warning, DroppedIcon(iconPath)));
    }

    private static string DroppedIcon(string path) => "The game drops this icon: " + path + " is not in the mod folder.";

    private static void CheckEachAssignment(List<Assignment> assignments, string[] lines, List<LuaProblem> problems)
    {
        foreach (var assignment in assignments)
        {
            if (KeysByName.TryGetValue(assignment.Name, out var key))
            {
                if (key.Name is "api_version" or "api_version_dst" && assignment.Value is StringExpression)
                    problems.Add(LuaProblems.On(assignment.Value, lines, LuaProblemSeverity.Error, ApiString));
                else if (LiteralKind(assignment.Value) is { } kind && kind != key.Kind)
                    problems.Add(
                        LuaProblems.On(assignment.Value, lines, LuaProblemSeverity.Warning, key.Name + " should be a " + KindName(key.Kind))
                    );
            }
            else if (
                assignment.Name.Length >= 4
                && !EnvironmentNames.Contains(assignment.Name)
                && Closest(assignment.Name) is { } suggestion
            )
            {
                problems.Add(
                    LuaProblems.On(
                        assignment.Target,
                        lines,
                        LuaProblemSeverity.Warning,
                        "Unknown modinfo key '" + assignment.Name + "'; did you mean '" + suggestion + "'?"
                    )
                );
            }
        }
    }

    private static void CheckOptions(List<Assignment> assignments, string[] lines, List<LuaProblem> problems)
    {
        foreach (var assignment in assignments)
        {
            if (assignment.Name != "configuration_options" || assignment.Value is not TableExpression list)
                continue;
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in list.Fields)
            {
                if (entry.Name is not null || entry.Key is not null || entry.Value is not TableExpression option)
                    continue;
                var fields = NamedFields(option);
                var name = Field(fields, "name");
                if (name is StringExpression { Value.Length: 0 })
                    continue;
                var choices = Field(fields, "options");
                var defaultValue = Field(fields, "default");
                if (name is null || choices is null || defaultValue is null)
                    problems.Add(LuaProblems.On(option, lines, LuaProblemSeverity.Warning, HiddenOption));
                if (defaultValue is not null && choices is not null && !MatchesAnOption(defaultValue, choices))
                    problems.Add(LuaProblems.On(defaultValue, lines, LuaProblemSeverity.Warning, UnmatchedDefault));
                if (name is StringExpression nameText && !names.Add(nameText.Value))
                    problems.Add(LuaProblems.On(nameText, lines, LuaProblemSeverity.Warning, DuplicateName));
            }
        }
    }

    // A later field with the same name replaces an earlier one, as in Lua.
    private static Dictionary<string, LuaExpression> NamedFields(TableExpression table)
    {
        var fields = new Dictionary<string, LuaExpression>(StringComparer.Ordinal);
        foreach (var field in table.Fields)
        {
            if ((field.Name ?? (field.Key as StringExpression)?.Value) is { } name)
                fields[name] = field.Value;
        }
        return fields;
    }

    private static LuaExpression? Field(Dictionary<string, LuaExpression> fields, string name) =>
        fields.TryGetValue(name, out var value) && value is not NilExpression ? value : null;

    // True unless the default and every option's data are literals and none of the data equals the default.
    private static bool MatchesAnOption(LuaExpression defaultValue, LuaExpression choices)
    {
        if (LiteralKey(defaultValue) is not { } wanted || choices is not TableExpression table)
            return true;
        foreach (var field in table.Fields)
        {
            if (
                field.Value is not TableExpression choice
                || Field(NamedFields(choice), "data") is not { } data
                || LiteralKey(data) is not { } key
            )
                return true;
            if (key == wanted)
                return true;
        }
        return false;
    }

    private static string? LiteralKey(LuaExpression value) =>
        value switch
        {
            StringExpression text => "s:" + text.Value,
            TrueExpression => "b:true",
            FalseExpression => "b:false",
            _ => Number(value) is { } number ? "n:" + number.ToString("R", CultureInfo.InvariantCulture) : null,
        };

    private static double? Number(LuaExpression value) =>
        value switch
        {
            NumberExpression number => ParseNumber(number.Text),
            UnaryExpression { Operator: LuaTokenKind.Minus, Operand: NumberExpression number } => -ParseNumber(number.Text),
            _ => null,
        };

    private static double? ParseNumber(string text)
    {
        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            return long.TryParse(text.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out long hex)
                ? hex
                : null;
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) ? parsed : null;
    }

    private static DstValueKind? LiteralKind(LuaExpression value) =>
        value switch
        {
            StringExpression => DstValueKind.String,
            NumberExpression or UnaryExpression { Operator: LuaTokenKind.Minus, Operand: NumberExpression } => DstValueKind.Number,
            TrueExpression or FalseExpression => DstValueKind.Boolean,
            TableExpression => DstValueKind.Table,
            _ => null,
        };

    private static string KindName(DstValueKind kind) =>
        kind switch
        {
            DstValueKind.String => "string",
            DstValueKind.Number => "number",
            DstValueKind.Boolean => "boolean",
            _ => "table",
        };

    private static string? Closest(string name)
    {
        string? best = null;
        int bestDistance = 3;
        foreach (var key in Keys)
        {
            int distance = EditDistance(name, key.Name);
            if (distance < bestDistance)
            {
                best = key.Name;
                bestDistance = distance;
            }
        }
        return best;
    }

    private static int EditDistance(string a, string b)
    {
        var previous = new int[b.Length + 1];
        var current = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++)
            previous[j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            for (int j = 1; j <= b.Length; j++)
            {
                int substitute = previous[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1);
                current[j] = Math.Min(substitute, Math.Min(previous[j] + 1, current[j - 1] + 1));
            }
            (previous, current) = (current, previous);
        }
        return previous[b.Length];
    }
}
