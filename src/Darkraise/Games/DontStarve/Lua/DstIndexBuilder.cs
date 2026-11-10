namespace Darkraise.Games.DontStarve.Lua;

/// <summary>
/// Builds a <see cref="DstApiIndex"/> in two phases. Summarise: analyse every file on its own, leaving cross-file calls
/// as unresolved references. Resolve: expand every prefab and function summary through the global, module-export and
/// prefab tables of all the files (and then the base index), with nesting capped at eight.
/// </summary>
public static class DstIndexBuilder
{
    private const string PlayerFactory = "M:prefabs/player_common";

    public static DstApiIndex Build(
        IEnumerable<DstScriptFile> files,
        DstApiIndex? baseIndex = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(files);
        var analyses = new List<LuaFileAnalysis>();
        var errorFiles = new List<string>();
        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var analysis = LuaAnalyzer.Analyze(file.Text, file.ModulePath, keepScopes: false);
            if (analysis.ErrorCount > 0)
                errorFiles.Add(file.ModulePath);
            analyses.Add(analysis);
        }
        cancellationToken.ThrowIfCancellationRequested();
        return new Resolver(analyses, baseIndex).Build(errorFiles, cancellationToken);
    }

    internal static IReadOnlyList<string> CallParameters(FunctionValue function) =>
        function.IsMethod ? [.. function.Parameters.Skip(1)] : function.Parameters;

    internal static DstMethodInfo ToMethodInfo(string name, FunctionValue function) =>
        new(name, CallParameters(function), function.ModulePath + ".lua", function.Line, function.Doc);

    internal static DstClassInfo ToClassInfo(ClassValue value, string fallbackName)
    {
        var info = new DstClassInfo
        {
            Name = value.Name ?? fallbackName,
            File = value.ModulePath + ".lua",
            Line = value.Line,
            Doc = value.Doc,
            BaseKey = value.BaseName,
        };
        info.Fields.AddRange(value.Fields);
        foreach (var (name, method) in value.Methods)
            info.Methods[name] = ToMethodInfo(name, method);
        int depth = 0;
        for (var parent = value.Base; parent is not null && depth < 8; parent = parent.Base, depth++)
        {
            foreach (var (name, method) in parent.Methods)
                info.Methods.TryAdd(name, ToMethodInfo(name, method));
            foreach (string field in parent.Fields)
            {
                if (!info.Fields.Contains(field))
                    info.Fields.Add(field);
            }
        }
        return info;
    }

    private static string LastSegment(string path) => path[(path.LastIndexOf('/') + 1)..];

    private sealed class Resolver
    {
        private readonly List<LuaFileAnalysis> _analyses;
        private readonly DstApiIndex? _base;
        private readonly Dictionary<string, FunctionValue> _functions = new(StringComparer.Ordinal);
        private readonly Dictionary<string, List<EntityEvent>> _prefabEvents = new(StringComparer.Ordinal);
        private readonly Dictionary<string, EntityShape> _prefabShapes = new(StringComparer.Ordinal);
        private readonly Dictionary<string, (string File, int Line)> _prefabLocations = new(StringComparer.Ordinal);
        private readonly EntityExpander _expander;
        private List<EntityEvent>? _playerEvents;

        public Resolver(List<LuaFileAnalysis> analyses, DstApiIndex? baseIndex)
        {
            _analyses = analyses;
            _base = baseIndex;
            RegisterFunctions();
            RegisterPrefabs();
            _expander = new EntityExpander(
                baseIndex ?? DstApiIndex.Empty,
                key => _functions.GetValueOrDefault(key),
                name => _prefabEvents.GetValueOrDefault(name),
                () => _playerEvents
            );
        }

        public DstApiIndex Build(List<string> errorFiles, CancellationToken cancellationToken)
        {
            var index = new DstApiIndex
            {
                Base = _base,
                FileCount = _analyses.Count,
                ErrorFiles = errorFiles,
            };
            foreach (var (name, events) in _prefabEvents)
            {
                cancellationToken.ThrowIfCancellationRequested();
                index.Prefabs[name] = _expander.Expand(events);
            }
            foreach (var (name, shape) in _prefabShapes)
                index.Prefabs.TryAdd(name, shape);
            foreach (var (name, location) in _prefabLocations)
                index.PrefabLocations[name] = location;
            if (_playerEvents is not null)
                index.Player = _expander.Expand(_playerEvents);
            foreach (var (key, function) in _functions)
            {
                cancellationToken.ThrowIfCancellationRequested();
                index.Functions[key] = Summarize(key, function);
            }
            foreach (var analysis in _analyses)
            {
                cancellationToken.ThrowIfCancellationRequested();
                AddFile(index, analysis);
            }
            var parts = index.AllEngineParts();
            parts.Add("entity");
            foreach (string objectName in index.EngineMethods.Keys.ToList())
            {
                if (!parts.Contains(objectName))
                    index.EngineMethods.Remove(objectName);
            }
            return index;
        }

        private void RegisterFunctions()
        {
            foreach (var analysis in _analyses)
            {
                foreach (var (name, value) in analysis.Globals)
                {
                    if (value.Kind == ValueKind.Function)
                        _functions["G:" + name] = value.Function!;
                }
                var export = analysis.Export;
                if (export.Kind == ValueKind.Function)
                {
                    _functions["M:" + analysis.ModulePath] = export.Function!;
                }
                else if (export.Kind == ValueKind.Table)
                {
                    foreach (var (member, value) in export.Table!.Fields)
                    {
                        if (value.Kind == ValueKind.Function)
                            _functions["M:" + analysis.ModulePath + "#" + member] = value.Function!;
                    }
                }
            }
        }

        private void RegisterPrefabs()
        {
            foreach (var analysis in _analyses)
            {
                string file = analysis.ModulePath + ".lua";
                foreach (var function in AllFunctions(analysis))
                {
                    foreach (var registration in function.Prefabs)
                    {
                        if (registration.Name is { } name)
                        {
                            _prefabEvents.TryAdd(name, ReturnedEvents(registration.Constructor));
                            _prefabLocations.TryAdd(name, (file, registration.Line));
                        }
                    }
                }
            }
            foreach (var analysis in _analyses)
            {
                foreach (var site in analysis.CallSites)
                    RegisterFactoryCall(site, analysis.ModulePath + ".lua");
            }
            if (
                _functions.TryGetValue(PlayerFactory, out var factory)
                && factory.Prefabs.FirstOrDefault(p => p.Name is null) is { } player
            )
                _playerEvents = ReturnedEvents(player.Constructor);
        }

        // A prefab a factory registers under a name its caller passes is located at that caller's call.
        private void RegisterFactoryCall(CallSite site, string file)
        {
            if (_functions.TryGetValue(site.CalleeKey, out var factory))
            {
                foreach (var registration in factory.Prefabs)
                {
                    if (registration.Name is null && NameAt(site, registration.NameParameter) is { } name)
                    {
                        _prefabEvents.TryAdd(name, ReturnedEvents(registration.Constructor));
                        _prefabLocations.TryAdd(name, (file, site.Line));
                    }
                }
                return;
            }
            if (_base?.FindFunction(site.CalleeKey) is not { } info)
                return;
            foreach (var template in info.Prefabs)
            {
                if (NameAt(site, template.NameParameter) is { } name)
                {
                    _prefabShapes.TryAdd(name, template.Shape);
                    _prefabLocations.TryAdd(name, (file, site.Line));
                }
            }
        }

        private static string? NameAt(CallSite site, int index) =>
            index >= 0 && index < site.Arguments.Count && site.Arguments[index].Kind == ValueKind.Text
                ? site.Arguments[index].Name
                : null;

        private static IEnumerable<FunctionValue> AllFunctions(LuaFileAnalysis analysis)
        {
            yield return analysis.Main;
            foreach (var function in analysis.Functions)
                yield return function;
        }

        private static List<EntityEvent> ReturnedEvents(FunctionValue constructor) =>
            constructor.Returns.Kind == ValueKind.Entity ? constructor.Returns.Entity!.Events : [];

        private DstFunctionInfo Summarize(string key, FunctionValue function)
        {
            var info = new DstFunctionInfo
            {
                Name = function.Name ?? key,
                Parameters = CallParameters(function),
                File = function.ModulePath + ".lua",
                Line = function.Line,
                Doc = function.Doc,
            };
            foreach (var (parameter, entity) in function.ParamEntities)
            {
                var shape = _expander.Expand(entity.Events);
                if (shape.Components.Count + shape.Parts.Count + shape.Fields.Count > 0)
                    info.ParamAdds[parameter] = shape;
            }
            foreach (var (parameter, state) in function.ParamCalls)
            {
                var shape = _expander.Expand(state);
                if (info.ParamCalls.TryGetValue(parameter, out var existing))
                    existing.UnionWith(shape, serverOnly: false);
                else
                    info.ParamCalls[parameter] = shape;
            }
            foreach (var registration in function.Prefabs)
            {
                if (registration.Name is null)
                    info.Prefabs.Add(
                        new DstPrefabTemplate(
                            registration.NameParameter,
                            _expander.Expand(ReturnedEvents(registration.Constructor))
                        )
                    );
            }
            return info;
        }

        private static void AddFile(DstApiIndex index, LuaFileAnalysis analysis)
        {
            string path = analysis.ModulePath;
            index.ModulePaths.Add(path);
            var export = analysis.Export;
            switch (export.Kind)
            {
                case ValueKind.Class:
                {
                    var info = ToClassInfo(export.Class!, LastSegment(path));
                    index.Classes["M:" + path] = info;
                    if (path.StartsWith("components/", StringComparison.Ordinal))
                        index.Components[path["components/".Length..]] = info;
                    index.ModuleExports[path] = DstTypeRef.Class("M:" + path);
                    break;
                }
                case ValueKind.Function:
                    index.ModuleExports[path] = DstTypeRef.Function("M:" + path);
                    break;
                case ValueKind.Table:
                    index.Tables["M:" + path] = TableRefs(export.Table!, "M:" + path + "#");
                    index.ModuleExports[path] = DstTypeRef.Table("M:" + path);
                    break;
                default:
                    break;
            }
            foreach (var (name, value) in analysis.Globals)
            {
                switch (value.Kind)
                {
                    case ValueKind.Class:
                        index.Classes[name] = ToClassInfo(value.Class!, name);
                        index.Globals[name] = DstTypeRef.Class(name);
                        break;
                    case ValueKind.Function:
                        index.Globals[name] = DstTypeRef.Function("G:" + name);
                        break;
                    case ValueKind.Table:
                        index.Tables["G:" + name] = TableRefs(value.Table!, null);
                        index.Globals[name] = DstTypeRef.Table("G:" + name);
                        break;
                    default:
                        index.Globals.TryAdd(name, DstTypeRef.Unknown);
                        break;
                }
            }
            var harvest = analysis.Harvest;
            index.Tags.UnionWith(harvest.Tags);
            index.Events.UnionWith(harvest.Events);
            index.ModulePaths.UnionWith(harvest.Requires);
            index.EngineParts.UnionWith(harvest.EngineParts);
            foreach (string prefab in harvest.PrefabNames)
                index.Prefabs.TryAdd(prefab, new EntityShape());
            foreach (var (objectName, methods) in harvest.EngineCalls)
            {
                if (!index.EngineMethods.TryGetValue(objectName, out var target))
                {
                    target = new Dictionary<string, DstEngineMethod>(StringComparer.Ordinal);
                    index.EngineMethods[objectName] = target;
                }
                foreach (var (method, use) in methods)
                {
                    if (!target.TryGetValue(method, out var merged))
                    {
                        merged = new DstEngineMethod();
                        target[method] = merged;
                    }
                    merged.Uses += use.Uses;
                    merged.ArgumentCounts.UnionWith(use.ArgumentCounts);
                }
            }
            index.Tuning.Merge(harvest.Tuning);
            index.Strings.Merge(harvest.Strings);
            foreach (var (name, parameters) in harvest.ModEnvironment)
                index.ModEnvironment[name] = parameters;
        }

        private static Dictionary<string, string> TableRefs(TableValue table, string? memberKeyPrefix)
        {
            var refs = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (name, value) in table.Fields)
                refs[name] =
                    value.Kind == ValueKind.Function && memberKeyPrefix is not null
                        ? DstTypeRef.Function(memberKeyPrefix + name)
                        : DstTypeRef.Unknown;
            return refs;
        }
    }
}
