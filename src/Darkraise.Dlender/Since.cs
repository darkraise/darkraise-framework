using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Darkraise.Imaging;

namespace Darkraise.Dlender;

/// <summary>What an answer was the answer to.</summary>
/// <param name="Command">The command.</param>
/// <param name="Input">What it was given, as it was typed.</param>
/// <param name="Part">The one part that was looked at, or null for all.</param>
/// <param name="Set">What was set in place of the values its file names; null or empty for nothing.</param>
/// <param name="Variants">What each variant was given beside that, by its name; null or empty for none.</param>
internal sealed record Asked(
    string Command,
    string Input,
    string? Part,
    IReadOnlyDictionary<string, string>? Set = null,
    IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>? Variants = null
);

/// <summary>
/// <c>--since</c>: a file that keeps the last answer whole, so that the next one tells only what differs from it. What is wrong is
/// told always, changed or not.
/// </summary>
internal sealed class Since
{
    internal const string Option = "--since";

    private const long MostBytes = 64 << 20;
    private const string Mark = "dlenderSince";
    private const string Steps = "steps";
    private const string FilesKey = "files";
    private const string SetKey = "set";
    private const string Variants = "variants";

    // What the short answer adds of its own. A figure whose part is called so gets the whole answer.
    private static readonly string[] s_marks = ["since", "same", "new", "gone", "still", "nth"];

    // Entries of a list go by the first of these that they have.
    private static readonly string[] s_names = ["view", "clip", "name", "bone"];

    // Sentences whose numbers move with every change: those that are gone are counted, not told.
    private static readonly string[] s_faults = ["faults", "worst", "meshFaults", "torn", "poking", "sinking"];

    // Told whole each time.
    private static readonly string[] s_always = ["dlender", "ok", "errors", "notes", "notMeasured", "round", "checks"];

    // Told each time when they are not 0 or empty.
    private static readonly string[] s_shouldBeNone =
    [
        "openEdges",
        "inward",
        "unweighted",
        "meshFaults",
        "emptyTriangles",
        "torn",
        "disagreements",
    ];

    private readonly string _path;
    private readonly string _shown;
    private readonly Asked? _before;
    private readonly JsonObject? _kept;

    private Since(string path, string shown, Asked? before, JsonObject? kept)
    {
        _path = path;
        _shown = shown;
        _before = before;
        _kept = kept;
    }

    /// <summary>Reads the file that <c>--since</c> names, before any work is done, or gives null when none is named.</summary>
    /// <exception cref="ArgumentsException">The command reads or writes the same file.</exception>
    /// <exception cref="IOException">There is something else under this name, which stays as it is.</exception>
    public static Since? Of(Arguments arguments)
    {
        if (arguments.Text(Option) is not string shown)
            return null;
        string path = Path.GetFullPath(shown);
        if (arguments.PathsBut(Option).Any(other => IsSame(other, path)))
            throw new ArgumentsException(
                $"{Option}: {shown} is named for something else too; the kept answer needs a file of its own"
            );
        if (Directory.Exists(path))
            throw new IOException($"{Option}: {shown} is a folder; name a file that is new, or one this option has written");
        // As nul and con of Windows, or a drive.
        if (Path.GetDirectoryName(path) is null)
            throw new IOException($"{Option}: {shown} is no name of a file");
        if (!File.Exists(path))
            return new Since(path, shown, null, null);
        if (ReadKept(path) is var (asked, answer))
            return new Since(path, shown, asked, answer);
        throw new IOException(
            $"{Option}: {shown} is there and is no answer that this option has kept, so it stays as it is; name a file that is new"
        );
    }

    /// <summary>Reads a kept answer and what it was of, or gives null when the file is none.</summary>
    private static (Asked Asked, JsonObject Answer)? ReadKept(string path) =>
        Parse(InputFile.ReadAll(path, MostBytes)) is JsonObject kept
        && Text(kept, "command") is string command
        && Text(kept, "input") is string input
        && kept["answer"] is JsonObject answer
        && kept[Mark] is JsonValue mark
        && mark.TryGetValue(out int version)
        && version == 1
        && SetOf(kept) is { } set
        && VariantsOf(kept) is { } variants
            ? (new Asked(command, input, Text(kept, "part"), set, variants), answer)
            : null;

    /// <summary>Keeps an answer and gives what is to be printed of it: what differs from the kept one, or all.</summary>
    public string Tell(Answer answer, Asked asked)
    {
        string whole = answer.ToJson();
        var now = (JsonObject)JsonNode.Parse(whole)!;
        string? why = WhyWhole(now, asked);
        string? told = why is null ? JsonLines.Write(Shorten(_kept!, now, Changed(_before!, asked))) : null;
        if (told?.Length >= whole.Length)
            why = $"so much differs from {_before!.Input} that it would be no shorter";
        why = Keep(asked, now) ?? why;
        if (why is null)
            return told!;
        answer.Since = new Raw(JsonLines.Scalar(JsonValue.Create("all is told: " + why)));
        return answer.ToJson();
    }

    /// <summary>What differs, with all that is wrong.</summary>
    internal static JsonObject Shorten(JsonObject before, JsonObject now, Asked asked)
    {
        var told = new JsonObject();
        var same = new JsonArray();
        foreach ((string key, JsonNode? value) in now)
        {
            if (key == Steps)
                continue;
            if (IsTold(before, key, value, out JsonNode? part))
                told[key] = part;
            else
                same.Add((JsonNode)key);
            if (key == "ok")
                told["since"] = WithSet(new JsonObject { ["input"] = asked.Input }, asked);
        }

        Gone(before, now, told, but: Steps);
        told["same"] = same;
        return told;
    }

    /// <summary>Whether a key of an answer, or of one of its variants, is to be told, and what of it.</summary>
    private static bool IsTold(JsonObject before, string key, JsonNode? value, out JsonNode? part)
    {
        if (key != "seconds" && !s_always.Contains(key) && before.TryGetPropertyValue(key, out JsonNode? old))
            return key switch
            {
                "gates" => Gates(old, value, out part),
                FilesKey => Files(old, value, out part),
                _ => Differs(key, old, value, out part),
            };
        part = value?.DeepClone();
        return true;
    }

    /// <summary>What is told of a variant that was there before: what differs, and all that is wrong; null for nothing.</summary>
    private static JsonObject? Variant(JsonObject before, JsonObject now)
    {
        var told = new JsonObject();
        foreach ((string key, JsonNode? value) in now)
            if (IsTold(before, key, value, out JsonNode? part))
                told[key] = part;
        Gone(before, now, told);
        return told.Count == 0 ? null : told;
    }

    /// <summary>Why the kept answer is no measure for this one, or null when it is.</summary>
    private string? WhyWhole(JsonObject now, Asked asked)
    {
        if (_before is null || _kept is null)
            return $"{_shown} is new, and the next call that names it tells what differs";
        if (_before.Command != asked.Command)
            return $"the kept answer is one of {_before.Command}";
        if (_before.Part != asked.Part)
            return $"the kept answer is that of {(_before.Part is null ? "the whole" : $"the part '{_before.Part}'")}";
        if (_kept.ContainsKey(Variants) != now.ContainsKey(Variants))
            return $"the kept answer is one {(_kept.ContainsKey(Variants) ? "of" : "without")} variants";
        return (MarkIn(_kept) ?? MarkIn(now)) is string mark
            ? $"something in it is called '{mark}', as the short answer calls things itself"
            : null;
    }

    /// <summary>Puts the answer into the file whole; gives why not when that fails.</summary>
    private string? Keep(Asked asked, JsonObject now)
    {
        JsonNode?[] made = [now, .. now[Variants] as JsonArray ?? []];
        if (
            made.Any(one =>
                one?[FilesKey] is JsonObject written && written.Any(file => IsSame(Text(written, file.Key) ?? "", _path))
            )
        )
            return $"{_shown} is one of the files written, so the answer was not kept";
        var kept = new JsonObject
        {
            [Mark] = 1,
            ["command"] = asked.Command,
            ["input"] = asked.Input,
            ["part"] = asked.Part,
        };
        WithSet(kept, asked)["answer"] = now.DeepClone();
        try
        {
            // A call may take minutes, and what was put there meanwhile is not this program's to replace.
            if (Path.Exists(_path) && (_before is null || ReadKept(_path) is null))
                return $"{_shown} was put there by something else meanwhile, so the answer was not kept";
            using var files = new OutputFiles(null);
            files.Write(Option, _path, stream => stream.Write(Encoding.UTF8.GetBytes(JsonLines.Write(kept))));
            files.Commit(CancellationToken.None);
            files.Keep();
            return null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or FileFormatException)
        {
            return $"the answer was not kept: {error.Message}";
        }
    }

    /// <summary>Of the variants only those that are given something else now: what the others were given is what was typed.</summary>
    private static Asked Changed(Asked before, Asked now)
    {
        return before with { Variants = before.Variants?.Where(IsOther).ToDictionary() };

        bool IsOther(KeyValuePair<string, IReadOnlyDictionary<string, string>> one) =>
            now.Variants?.GetValueOrDefault(one.Key) is { } given
            && (given.Count != one.Value.Count || given.Except(one.Value).Any());
    }

    /// <summary>Adds what was set, for all and for each variant, when there was something.</summary>
    private static JsonObject WithSet(JsonObject told, Asked asked)
    {
        if (asked.Set is { Count: > 0 } set)
            told[SetKey] = Entries(set);
        if (asked.Variants is { Count: > 0 } variants)
            told[Variants] = new JsonObject(variants.Select(one => KeyValuePair.Create(one.Key, (JsonNode?)Entries(one.Value))));
        return told;

        static JsonObject Entries(IReadOnlyDictionary<string, string> set) =>
            new(set.Select(one => KeyValuePair.Create(one.Key, (JsonNode?)one.Value)));
    }

    /// <summary>What each variant of a kept answer was given; empty when it does not say, or null when this is no such list.</summary>
    private static Dictionary<string, IReadOnlyDictionary<string, string>>? VariantsOf(JsonObject kept)
    {
        var variants = new Dictionary<string, IReadOnlyDictionary<string, string>>();
        if (!kept.TryGetPropertyValue(Variants, out JsonNode? node))
            return variants;
        if (node is not JsonObject entries)
            return null;
        foreach ((string name, JsonNode? given) in entries)
        {
            if (given is not JsonObject || SetOf(new JsonObject { [SetKey] = given.DeepClone() }) is not { } set)
                return null;
            variants.Add(name, set);
        }

        return variants;
    }

    /// <summary>What was set for a kept answer, empty for nothing, or null when this is no such list.</summary>
    private static OrderedDictionary<string, string>? SetOf(JsonObject kept)
    {
        var set = new OrderedDictionary<string, string>();
        if (!kept.TryGetPropertyValue(SetKey, out JsonNode? node))
            return set;
        if (node is not JsonObject entries)
            return null;
        foreach (string name in entries.Select(one => one.Key))
        {
            if (Text(entries, name) is not string value)
                return null;
            set.Add(name, value);
        }

        return set;
    }

    /// <summary>Whether something of a value is to be told: what differs, and what is wrong in it.</summary>
    private static bool Differs(string key, JsonNode? old, JsonNode? now, out JsonNode? told)
    {
        told = null;
        if (s_shouldBeNone.Contains(key) && !IsNone(now))
            told = now!.DeepClone();
        else if (old is JsonObject was && now is JsonObject has)
            told = Entries(was, has, Differs);
        else if (old is JsonArray wasList && now is JsonArray hasList && Lists(key, wasList, hasList, out told))
            return told is not null;
        else if (!JsonNode.DeepEquals(old, now))
        {
            told = now?.DeepClone();
            return true;
        }

        return told is not null;
    }

    private delegate bool Difference(string key, JsonNode? old, JsonNode? now, out JsonNode? told);

    /// <summary>
    /// Of files only the names count, for the paths are those that were asked for. A model that <c>build</c> makes is called as its
    /// parts file says, which nobody typed: one that has another name is told.
    /// </summary>
    private static bool Files(JsonNode? old, JsonNode? now, out JsonNode? told)
    {
        told = old is JsonObject was && now is JsonObject has ? Entries(was, has, Model) : now?.DeepClone();
        return told is not null;

        static bool Model(string name, JsonNode? before, JsonNode? file, out JsonNode? told)
        {
            told = file?.DeepClone();
            return name == "model" && NameIn(before) != NameIn(file);
        }

        static string? NameIn(JsonNode? path) => Path.GetFileName(path?.ToString());
    }

    private static JsonObject? Entries(JsonObject old, JsonObject now, Difference differs)
    {
        var told = new JsonObject();
        foreach ((string key, JsonNode? value) in now)
        {
            if (!old.TryGetPropertyValue(key, out JsonNode? was))
                told[key] = value?.DeepClone();
            else if (differs(key, was, value, out JsonNode? part))
                told[key] = part;
        }

        Gone(old, now, told);
        return told.Count == 0 ? null : told;
    }

    /// <summary>A gate that is missed is told each time.</summary>
    private static bool Gates(JsonNode? old, JsonNode? now, out JsonNode? told)
    {
        told = old is JsonObject was && now is JsonObject has ? Entries(was, has, Gate) : now?.DeepClone();
        return told is not null;

        static bool Gate(string name, JsonNode? before, JsonNode? gate, out JsonNode? told)
        {
            told = gate?.DeepClone();
            return gate?["ok"]?.GetValueKind() != JsonValueKind.True || !JsonNode.DeepEquals(before, gate);
        }
    }

    /// <summary>
    /// Two lists of sentences or names, or of entries that have names, whose order says nothing; false for all others, which are
    /// told whole.
    /// </summary>
    private static bool Lists(string key, JsonArray old, JsonArray now, out JsonNode? told)
    {
        told = null;
        if (TextsOf(old) is string[] was && TextsOf(now) is string[] has)
        {
            string[] come = Less(has, was);
            string[] gone = Less(was, has);
            bool isFaults = s_faults.Contains(key);
            if (!isFaults && (was.Distinct().Count() < was.Length || has.Distinct().Count() < has.Length))
                return false;
            // Of names that stayed the order counts too, and is not told by what came and went.
            if (!isFaults && !was.Except(gone).SequenceEqual(has.Except(come)))
                return false;
            if (come.Length + gone.Length == 0)
                return true;
            told = new JsonObject { ["new"] = ListOf(come) };
            told["gone"] = isFaults ? gone.Length : ListOf(gone);
            if (isFaults)
                told["still"] = has.Length - come.Length;
            return true;
        }

        if (NamesOf(old) is not (string name, var before) || NamesOf(now) is not (string same, var after) || name != same)
            return false;
        var list = new JsonArray();
        foreach (((string Name, int Nth) one, JsonObject entry) in after)
        {
            if (!before.TryGetValue(one, out JsonObject? older))
                list.Add((JsonNode)Titled(name, one, entry));
            else if ((key == Variants ? Variant(older, entry) : Entries(older, entry, Differs)) is JsonObject part)
                list.Add((JsonNode)Titled(name, one, part));
        }

        foreach ((string Name, int Nth) one in before.Keys.Where(one => !after.ContainsKey(one)))
            list.Add((JsonNode)Titled("gone", one, []));
        told = list.Count == 0 ? null : list;
        return true;
    }

    /// <summary>What is told of an entry, behind its name and, where several have it, which of them it is.</summary>
    private static JsonObject Titled(string key, (string Name, int Nth) one, JsonObject told)
    {
        var titled = new JsonObject { [key] = one.Name };
        if (one.Nth > 1)
            titled["nth"] = one.Nth;
        foreach ((string part, JsonNode? value) in told)
            titled[part] = value?.DeepClone();
        return titled;
    }

    private static void Gone(JsonObject old, JsonObject now, JsonObject told, string? but = null)
    {
        string[] gone = [.. old.Select(one => one.Key).Where(key => key != but && !now.ContainsKey(key))];
        if (gone.Length > 0)
            told["gone"] = ListOf(gone);
    }

    private static (string Key, OrderedDictionary<(string Name, int Nth), JsonObject> Entries)? NamesOf(JsonArray list)
    {
        if (list.Count == 0 || list[0] is not JsonObject first)
            return null;
        if (s_names.FirstOrDefault(first.ContainsKey) is not string key)
            return null;
        var entries = new OrderedDictionary<(string, int), JsonObject>();
        foreach (JsonNode? one in list)
        {
            if (one is not JsonObject entry || Text(entry, key) is not string name)
                return null;
            int nth = 1;
            while (!entries.TryAdd((name, nth), entry))
                nth++;
        }

        return (key, entries);
    }

    private static string[]? TextsOf(JsonArray list)
    {
        var texts = new string[list.Count];
        for (int i = 0; i < texts.Length; i++)
        {
            if (list[i] is not JsonValue one || !one.TryGetValue(out string? text))
                return null;
            texts[i] = text;
        }

        return texts;
    }

    /// <summary>What is left of a list when each text of another takes one like it away.</summary>
    private static string[] Less(string[] texts, string[] others)
    {
        var left = others.CountBy(text => text).ToDictionary();
        return [.. texts.Where(text => left.GetValueOrDefault(text) == 0 || left[text]-- == 0)];
    }

    private static JsonArray ListOf(IEnumerable<string> texts)
    {
        var list = new JsonArray();
        foreach (string text in texts)
            list.Add((JsonNode)text);
        return list;
    }

    private static bool IsNone(JsonNode? node) =>
        node switch
        {
            null => true,
            JsonArray list => list.Count == 0,
            JsonObject entries => entries.Count == 0,
            JsonValue value => value.TryGetValue(out double number) && number == 0,
            _ => false,
        };

    /// <summary>One of the short answer's own words that something in an answer is called by, or null.</summary>
    private static string? MarkIn(JsonNode? node) =>
        node switch
        {
            JsonObject entries => s_marks.FirstOrDefault(entries.ContainsKey)
                ?? entries.Select(one => MarkIn(one.Value)).FirstOrDefault(mark => mark is not null),
            JsonArray list => list.Select(MarkIn).FirstOrDefault(mark => mark is not null),
            _ => null,
        };

    private static JsonNode? Parse(byte[] file)
    {
        try
        {
            return JsonNode.Parse(file, documentOptions: new JsonDocumentOptions { AllowDuplicateProperties = false });
        }
        catch (JsonException)
        {
            // Not one of ours, whatever it is.
            return null;
        }
    }

    private static string? Text(JsonObject entries, string key) =>
        entries[key] is JsonValue value && value.TryGetValue(out string? text) ? text : null;

    private static bool IsSame(string one, string other) =>
        one.Length > 0 && Path.GetFullPath(one).Equals(other, StringComparison.OrdinalIgnoreCase);
}
