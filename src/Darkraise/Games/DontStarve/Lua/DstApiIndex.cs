namespace Darkraise.Games.DontStarve.Lua;

/// <summary>A method or constructor-less function as the editor shows it: Parameters exclude self; File is the
/// script's path ("components/health.lua"); Line is 0-based.</summary>
internal sealed record DstMethodInfo(string Name, IReadOnlyList<string> Parameters, string File, int Line, string? Doc);

internal sealed class DstClassInfo
{
    public required string Name { get; init; }

    public required string File { get; init; }

    public int Line { get; init; }

    public string? Doc { get; init; }

    /// <summary>The base class's key in Classes (a global name or "M:path"), when it was named.</summary>
    public string? BaseKey { get; init; }

    public List<string> Fields { get; } = [];

    public Dictionary<string, DstMethodInfo> Methods { get; } = new(StringComparer.Ordinal);
}

/// <summary>A prefab a factory registers under the name its caller passes as parameter NameParameter.</summary>
internal sealed record DstPrefabTemplate(int NameParameter, EntityShape Shape);

/// <summary>A resolved function summary. ParamAdds and ParamCalls are keyed by raw parameter index.</summary>
internal sealed class DstFunctionInfo
{
    public required string Name { get; init; }

    public required IReadOnlyList<string> Parameters { get; init; }

    public required string File { get; init; }

    public int Line { get; init; }

    public string? Doc { get; init; }

    public Dictionary<int, EntityShape> ParamAdds { get; } = new();

    public Dictionary<int, EntityShape> ParamCalls { get; } = new();

    public List<DstPrefabTemplate> Prefabs { get; } = [];
}

/// <summary>Type references stored in the index as "kind:key" strings: class, component, function, table, module, or
/// "unknown".</summary>
internal static class DstTypeRef
{
    public const string Unknown = "unknown";

    public static string Class(string key) => "class:" + key;

    public static string Component(string name) => "component:" + name;

    public static string Function(string key) => "function:" + key;

    public static string Table(string key) => "table:" + key;

    public static string Module(string path) => "module:" + path;

    public static (string Kind, string Key) Split(string reference)
    {
        int colon = reference.IndexOf(':', StringComparison.Ordinal);
        return colon < 0 ? (reference, "") : (reference[..colon], reference[(colon + 1)..]);
    }
}

/// <summary>
/// What the game's scripts (or one mod's, with the game's index as <see cref="Base"/>) define: components and classes,
/// prefabs resolved to their final entities, function summaries, module exports, globals, the TUNING and STRINGS key
/// trees, engine methods seen at call sites, and the tag, event, module path and mod-environment vocabularies. Every
/// lookup falls through to <see cref="Base"/>, so a mod's own entries shadow the game's.
/// </summary>
public sealed class DstApiIndex
{
    /// <summary>Bumped with any parser, analyzer or schema change; part of the cache name.</summary>
    public const int FormatVersion = 2;

    public static DstApiIndex Empty { get; } = new();

    public DstApiIndex? Base { get; init; }

    public int FileCount { get; init; }

    /// <summary>Module paths of the scripts that parsed with an ErrorStatement.</summary>
    public IReadOnlyList<string> ErrorFiles { get; init; } = [];

    public int ErrorFileCount => ErrorFiles.Count;

    /// <summary>Whether this index or its base defines component <paramref name="name"/>.</summary>
    public bool HasComponent(string name) => FindComponent(name) is not null;

    /// <summary>Whether the player's shape was derived (from prefabs/player_common's factory), here or in a base.</summary>
    public bool HasPlayer => FindPlayer() is not null;

    internal bool HasPrefab(string name) => FindPrefab(name) is not null;

    internal Dictionary<string, DstClassInfo> Components { get; } = new(StringComparer.Ordinal);

    /// <summary>Global class names, and "M:path" for a module that exports a class.</summary>
    internal Dictionary<string, DstClassInfo> Classes { get; } = new(StringComparer.Ordinal);

    internal Dictionary<string, EntityShape> Prefabs { get; } = new(StringComparer.Ordinal);

    /// <summary>Prefab name to the script that registers it ("prefabs/beefalo.lua") and the 0-based line of its
    /// Prefab("name" call, or of the call that passes the name to a prefab factory.</summary>
    internal Dictionary<string, (string File, int Line)> PrefabLocations { get; } = new(StringComparer.Ordinal);

    /// <summary>"G:name" for globals, "M:path" for a module exporting a function, "M:path#member" for a member of an
    /// exported table.</summary>
    internal Dictionary<string, DstFunctionInfo> Functions { get; } = new(StringComparer.Ordinal);

    internal Dictionary<string, string> ModuleExports { get; } = new(StringComparer.Ordinal);

    internal Dictionary<string, Dictionary<string, string>> Tables { get; } = new(StringComparer.Ordinal);

    internal Dictionary<string, string> Globals { get; } = new(StringComparer.Ordinal);

    internal DstKeyTree Tuning { get; } = new();

    internal DstKeyTree Strings { get; } = new();

    internal Dictionary<string, Dictionary<string, DstEngineMethod>> EngineMethods { get; } = new(StringComparer.Ordinal);

    internal SortedSet<string> EngineParts { get; } = new(StringComparer.Ordinal);

    internal SortedSet<string> Tags { get; } = new(StringComparer.Ordinal);

    internal SortedSet<string> Events { get; } = new(StringComparer.Ordinal);

    internal SortedSet<string> ModulePaths { get; } = new(StringComparer.Ordinal);

    internal Dictionary<string, List<string>?> ModEnvironment { get; } = new(StringComparer.Ordinal);

    /// <summary>The full player entity: what MakePlayerCharacter's prefab constructor returns.</summary>
    internal EntityShape? Player { get; set; }

    internal DstClassInfo? FindComponent(string name) =>
        Components.TryGetValue(name, out var found) ? found : Base?.FindComponent(name);

    internal DstClassInfo? FindClass(string key) => Classes.TryGetValue(key, out var found) ? found : Base?.FindClass(key);

    internal EntityShape? FindPrefab(string name) => Prefabs.TryGetValue(name, out var found) ? found : Base?.FindPrefab(name);

    internal (string File, int Line)? FindPrefabLocation(string name) =>
        PrefabLocations.TryGetValue(name, out var found) ? found : Base?.FindPrefabLocation(name);

    internal DstFunctionInfo? FindFunction(string key) =>
        Functions.TryGetValue(key, out var found) ? found : Base?.FindFunction(key);

    internal string? FindModuleExport(string path) =>
        ModuleExports.TryGetValue(path, out var found) ? found : Base?.FindModuleExport(path);

    internal Dictionary<string, string>? FindTable(string key) =>
        Tables.TryGetValue(key, out var found) ? found : Base?.FindTable(key);

    internal string? FindGlobal(string name) => Globals.TryGetValue(name, out var found) ? found : Base?.FindGlobal(name);

    internal EntityShape? FindPlayer() => Player ?? Base?.FindPlayer();

    internal DstKeyTree? FindTuning() => Tuning.Children.Count > 0 ? Tuning : Base?.FindTuning();

    internal DstKeyTree? FindStrings() => Strings.Children.Count > 0 ? Strings : Base?.FindStrings();

    internal Dictionary<string, DstEngineMethod> EngineMethodsOf(string objectName)
    {
        var merged = new Dictionary<string, DstEngineMethod>(StringComparer.Ordinal);
        for (var index = this; index is not null; index = index.Base)
        {
            if (!index.EngineMethods.TryGetValue(objectName, out var methods))
                continue;
            foreach (var (name, use) in methods)
                merged.TryAdd(name, use);
        }
        return merged;
    }

    internal Dictionary<string, List<string>?> AllModEnvironment()
    {
        var merged = new Dictionary<string, List<string>?>(StringComparer.Ordinal);
        for (var index = this; index is not null; index = index.Base)
        {
            foreach (var (name, parameters) in index.ModEnvironment)
                merged.TryAdd(name, parameters);
        }
        return merged;
    }

    internal SortedSet<string> AllComponentNames() => Union(static index => index.Components.Keys);

    internal SortedSet<string> AllPrefabNames() => Union(static index => index.Prefabs.Keys);

    internal SortedSet<string> AllGlobalNames() => Union(static index => index.Globals.Keys);

    internal SortedSet<string> AllEngineParts() => Union(static index => index.EngineParts);

    internal SortedSet<string> AllTags() => Union(static index => index.Tags);

    internal SortedSet<string> AllEvents() => Union(static index => index.Events);

    internal SortedSet<string> AllModulePaths() => Union(static index => index.ModulePaths);

    private SortedSet<string> Union(Func<DstApiIndex, IEnumerable<string>> pick)
    {
        var all = new SortedSet<string>(StringComparer.Ordinal);
        for (var index = this; index is not null; index = index.Base)
            all.UnionWith(pick(index));
        return all;
    }
}
