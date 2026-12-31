using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Web.Bindings;

namespace Darkraise.Web;

/// <summary>
/// The import maps of a page, joined into one, and by them the address that the name in an import stands for (HTML
/// §8.1.5.2 and §8.1.6). A name that was looked up keeps its meaning: a later map has no say in it.
/// </summary>
internal sealed class ImportMaps
{
    // Characters of all maps together.
    internal const int MaxText = 1024 * 1024;

    // Names looked up, and their characters, that a later map is compared with; past them no map is taken any more.
    internal const int MaxNames = 50_000;
    internal const int MaxNameText = 4 * 1024 * 1024;

    // Comparisons of one map's rules with the names looked up.
    private const int MaxComparisons = 1_000_000;

    private const string Failed = "Failed to parse import map: ";

    private readonly PrefixTable<string?> _imports = new();
    private readonly PrefixTable<PrefixTable<string?>> _scopes = new();

    // The hashes that the file at an address has to have.
    private readonly Dictionary<string, string> _integrity = new(StringComparer.Ordinal);

    // By the address of the module that imports.
    private readonly Dictionary<string, HashSet<string>> _known = new(StringComparer.Ordinal);
    private int _knownNames;
    private long _knownText;
    private int _text;

    /// <summary>Gets the address a name stands for in a module or a script.</summary>
    /// <param name="specifier">The name as written.</param>
    /// <param name="from">The address that relative names start from.</param>
    /// <param name="isCall">Whether it stands in an <c>import()</c>.</param>
    /// <param name="isHidden">Whether that is in a script whose address the page is not to know.</param>
    public ModuleAddress Resolve(string specifier, string from, bool isCall = false, bool isHidden = false)
    {
        Heap.StepText(specifier.Length);
        bool isRelative = IsRelative(specifier);
        WebAddress? address = AddressOf(specifier, isRelative ? WebAddress.Parse(from, null) : null);
        string name = address?.ToString() ?? specifier;
        // A rule for all below a name does not hold for an address without a path, such as a data: one.
        bool hasPath = address is not { IsOpaque: true };
        ModuleAddress? mapped = null;
        foreach (PrefixTable<string?> scope in _scopes.Matching(from))
            if ((mapped = Mapped(scope, name, hasPath)) is not null)
                break;
        mapped ??= Mapped(_imports, name, hasPath);
        if (mapped is null && address is not null)
            mapped = ModuleAddress.At(name);
        if (mapped is { Address: not null } found)
        {
            Keep(from, name);
            return found;
        }
        // One that stands for nothing may get a meaning yet. These are Chrome's words, but for what a map refuses.
        string shown = RuntimeIssues.Cut(specifier);
        if (isCall)
            return ModuleAddress.Refused(
                $"Failed to resolve module specifier '{shown}'"
                    + (
                        isRelative && isHidden
                            ? ". The base URL is about:blank because import() is called from a CORS-cross-origin script."
                            : ""
                    )
            );
        return mapped
            ?? ModuleAddress.Refused(
                $"Failed to resolve module specifier \"{shown}\". "
                    + (
                        isRelative
                            ? "Invalid relative url or base scheme isn't hierarchical."
                            : "Relative references must start with either \"/\", \"./\", or \"../\"."
                    )
            );
    }

    /// <summary>Gets the hashes that the maps give for the module at an address, or null.</summary>
    public string? IntegrityOf(string address) => _integrity.GetValueOrDefault(address);

    /// <summary>Joins a map to those before it, in a task of the engine.</summary>
    /// <param name="realm">Where its text is read.</param>
    /// <param name="text">The map.</param>
    /// <param name="from">The address that its own addresses start from.</param>
    /// <param name="warn">Told of each rule that is left out.</param>
    /// <exception cref="JsException">It is no import map: nothing of it counts.</exception>
    public void Add(Realm realm, string text, string from, Action<string> warn)
    {
        if (text.Length > MaxText - _text)
            throw JsException.Range($"{Failed}the page's import maps are longer than {MaxText} characters");
        if (_knownNames >= MaxNames || _knownText >= MaxNameText)
            throw JsException.Range($"{Failed}it comes after too many imports");
        _text += text.Length;
        WebAddress? basis = WebAddress.Parse(from, null);
        JsObject map = Parsed(realm, text).ObjectOrNull is { } given and not JsArray
            ? given
            : throw JsException.Type(Failed + "not an object");
        JsObject? imports = Part(map, "imports");
        JsObject? scopes = Part(map, "scopes");
        JsObject? integrity = Part(map, "integrity");
        // All of it is looked at before any of it counts.
        List<(string Name, string? Address)> rules = RulesOf(imports, basis, warn);
        var scoped = new List<(string Prefix, List<(string Name, string? Address)> Rules)>();
        foreach ((string prefix, JsValue value) in Members(scopes))
        {
            if (value.ObjectOrNull is not { } inner || inner is JsArray)
                throw JsException.Type($"{Failed}the value of the \"{Shown(prefix)}\" scope prefix must be a JSON object");
            if (WebAddress.Parse(prefix, basis) is { } scope)
                scoped.Add((scope.ToString(), RulesOf(inner, basis, warn)));
            else
                warn($"Import map: the scope \"{Shown(prefix)}\" is no address, so its rules are left out.");
        }

        List<(string Address, string Hashes)> hashes = HashesOf(integrity, basis, warn);

        long comparisons = 0;
        foreach ((string prefix, List<(string Name, string? Address)> own) in scoped)
        {
            if (own.Count == 0)
                continue;
            List<HashSet<string>> known = [];
            comparisons += _known.Count;
            // Past them no rule counts, whoever has imported what.
            if (comparisons <= MaxComparisons)
                foreach ((string asker, HashSet<string> names) in _known)
                {
                    Heap.Step(1 + (prefix.Length >> 8));
                    if (asker == prefix || prefix.EndsWith('/') && asker.StartsWith(prefix, StringComparison.Ordinal))
                        known.Add(names);
                }
            if (_scopes.Find(prefix) is not { } scope)
                _scopes.Add(prefix, scope = new PrefixTable<string?>());
            Join(scope, own, known, ref comparisons, warn);
        }
        Join(_imports, rules, [.. _known.Values], ref comparisons, warn);
        foreach ((string address, string value) in hashes)
            if (!_integrity.TryAdd(address, value))
                warn($"Import map: \"{Shown(address)}\" has an integrity in an earlier map, which stands.");
    }

    private static List<(string Address, string Hashes)> HashesOf(JsObject? given, WebAddress? basis, Action<string> warn)
    {
        var hashes = new List<(string Address, string Hashes)>();
        foreach ((string key, JsValue value) in Members(given))
        {
            if (AddressOf(key, basis)?.ToString() is not { } address)
                warn($"Import map: the integrity for \"{Shown(key)}\" is left out, since that is no address.");
            else if (!value.IsString)
                warn($"Import map: the integrity for \"{Shown(key)}\" is left out, since it is no text.");
            else
            {
                string text = value.AsStringUnchecked;
                Heap.Allocate(Heap.ObjectBytes + Heap.StringBytes(address.Length) + Heap.StringBytes(text.Length));
                hashes.Add((address, text));
            }
        }
        return hashes;
    }

    private static void Join(
        PrefixTable<string?> table,
        List<(string Name, string? Address)> rules,
        List<HashSet<string>> known,
        ref long comparisons,
        Action<string> warn
    )
    {
        foreach ((string name, string? address) in rules)
        {
            if (IsKnown(known, name, ref comparisons))
                warn($"Import map: \"{Shown(name)}\" was imported before, so its rule is left out.");
            else if (!table.Add(name, address))
                warn($"Import map: \"{Shown(name)}\" has a rule in an earlier map, which stands.");
        }
    }

    // Whether a rule would change what a name meant when it was looked up. A page that asks for too much of this work
    // keeps what its names meant.
    private static bool IsKnown(List<HashSet<string>> known, string name, ref long comparisons)
    {
        if (comparisons > MaxComparisons)
            return true;
        bool isPrefix = name.EndsWith('/');
        foreach (HashSet<string> names in known)
        {
            comparisons += isPrefix ? names.Count + 1 : 1;
            Heap.Step(isPrefix ? names.Count + 1 : 1);
            if (comparisons > MaxComparisons || names.Contains(name))
                return true;
            if (isPrefix && names.Any(other => other.StartsWith(name, StringComparison.Ordinal)))
                return true;
        }
        return false;
    }

    private void Keep(string from, string name)
    {
        if (_knownNames >= MaxNames || _knownText >= MaxNameText)
            return;
        if (!_known.TryGetValue(from, out HashSet<string>? names))
        {
            _known[from] = names = new HashSet<string>(StringComparer.Ordinal);
            _knownText += from.Length;
        }
        if (!names.Add(name))
            return;
        _knownNames++;
        _knownText += name.Length;
        Heap.Allocate(Heap.ObjectBytes + Heap.StringBytes(name.Length));
    }

    // Null when no rule is for the name.
    private static ModuleAddress? Mapped(PrefixTable<string?> table, string name, bool hasPath)
    {
        if (!table.TryMatch(name, hasPath, out string key, out string? to))
            return null;
        if (to is null)
            return ModuleAddress.Refused(
                $"Failed to resolve module specifier \"{Shown(name)}\": the import map names no address for it."
            );
        if (key.Length == name.Length)
            return ModuleAddress.At(to);
        // What follows the prefix must not lead out of the address it stands for.
        string? address = WebAddress.Parse(name[key.Length..], WebAddress.Parse(to, null))?.ToString();
        return address is not null && address.StartsWith(to, StringComparison.Ordinal)
            ? ModuleAddress.At(address)
            : ModuleAddress.Refused(
                $"Failed to resolve module specifier \"{Shown(name)}\": it leads out of what the import map names for \"{Shown(key)}\"."
            );
    }

    private static List<(string Name, string? Address)> RulesOf(JsObject? given, WebAddress? basis, Action<string> warn)
    {
        var rules = new List<(string Name, string? Address)>();
        foreach ((string key, JsValue value) in Members(given))
        {
            if (key.Length == 0)
            {
                warn("Import map: a rule for an empty name is left out.");
                continue;
            }
            string name = AddressOf(key, basis)?.ToString() ?? key;
            string? address = value.IsString ? AddressOf(value.AsStringUnchecked, basis)?.ToString() : null;
            if (address is null)
                warn($"Import map: the rule for \"{Shown(key)}\" names no address, so importing it fails.");
            else if (key.EndsWith('/') && !address.EndsWith('/'))
            {
                warn($"Import map: the address for \"{Shown(key)}\" does not end with \"/\", so importing from it fails.");
                address = null;
            }
            Heap.Allocate(Heap.ObjectBytes + Heap.StringBytes(name.Length) + Heap.StringBytes(address?.Length ?? 0));
            rules.Add((name, address));
        }
        return rules;
    }

    private static JsValue Parsed(Realm realm, string text)
    {
        try
        {
            return new JsonParser(realm, text).Parse();
        }
        catch (JsException)
        {
            throw JsException.Syntax(Failed + "invalid JSON");
        }
    }

    private static JsObject? Part(JsObject map, string name)
    {
        JsValue part = map.Get(name);
        if (part.IsUndefined)
            return null;
        return part.ObjectOrNull is { } given and not JsArray
            ? given
            : throw JsException.Type($"{Failed}\"{name}\" top-level key must be a JSON object");
    }

    private static IEnumerable<(string Name, JsValue Value)> Members(JsObject? given)
    {
        if (given is null)
            yield break;
        List<PropertyKey> keys = [];
        given.CollectOwnKeys(keys);
        foreach (PropertyKey key in keys)
        {
            Heap.Step();
            yield return (key.Name, given.Get(key));
        }
    }

    private static bool IsRelative(string specifier) =>
        specifier.StartsWith('/')
        || specifier.StartsWith("./", StringComparison.Ordinal)
        || specifier.StartsWith("../", StringComparison.Ordinal);

    private static WebAddress? AddressOf(string specifier, WebAddress? basis) =>
        !IsRelative(specifier) ? WebAddress.Parse(specifier, null)
        : basis is null ? null
        : WebAddress.Parse(specifier, basis);

    private static string Shown(string text) => WebReference.Shown(text);
}

/// <summary>Values by names, of which one that ends with a slash stands for all names below it too.</summary>
internal sealed class PrefixTable<T>
{
    private readonly Dictionary<string, T> _values = new(StringComparer.Ordinal);

    // The lengths of the names with a slash at their end, the longest first.
    private readonly SortedSet<int> _lengths = new(Comparer<int>.Create((a, b) => b.CompareTo(a)));

    /// <summary>Adds a value; false when its name has one.</summary>
    public bool Add(string name, T value)
    {
        if (!_values.TryAdd(name, value))
            return false;
        if (name.EndsWith('/'))
            _lengths.Add(name.Length);
        return true;
    }

    public T? Find(string name) => _values.GetValueOrDefault(name);

    /// <summary>Finds the value for a name: its own, or that of the longest name above it.</summary>
    public bool TryMatch(string name, bool withPrefixes, out string key, out T? value)
    {
        key = name;
        if (_values.TryGetValue(name, out value))
            return true;
        if (!withPrefixes)
            return false;
        foreach (string prefix in Above(name))
        {
            value = _values[prefix];
            key = prefix;
            return true;
        }
        return false;
    }

    /// <summary>Gets the values of all names that a name is or is below of, the nearest first.</summary>
    public IEnumerable<T> Matching(string name)
    {
        if (_values.TryGetValue(name, out T? own))
            yield return own;
        foreach (string prefix in Above(name))
            yield return _values[prefix];
    }

    // The names have different lengths, so that all looked at here are no longer than the text of the map.
    private IEnumerable<string> Above(string name)
    {
        Dictionary<string, T>.AlternateLookup<ReadOnlySpan<char>> values = _values.GetAlternateLookup<ReadOnlySpan<char>>();
        foreach (int length in _lengths)
            if (
                length < name.Length
                && name[length - 1] == '/'
                && values.TryGetValue(name.AsSpan(0, length), out string? prefix, out _)
            )
                yield return prefix;
    }
}
