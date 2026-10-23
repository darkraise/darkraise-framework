namespace Darkraise.Games.DontStarve.Lua;

internal enum ValueKind
{
    Unknown,
    Text,
    Entity,
    ComponentsTable,
    Component,
    Class,
    EngineObject,
    Table,
    Function,
    Module,
    ModuleMember,
    Global,
    Param,
}

/// <summary>What an expression evaluates to, as far as static analysis can tell. Name is the string for Text, the
/// component, engine object or global name, the module path for Module, and "path#member" for ModuleMember.</summary>
internal sealed class LuaValue
{
    private LuaValue(ValueKind kind) => Kind = kind;

    public static LuaValue Unknown { get; } = new(ValueKind.Unknown);

    public ValueKind Kind { get; }

    public string Name { get; private init; } = "";

    /// <summary>The entity for Entity; the owning entity for ComponentsTable, Component and EngineObject.</summary>
    public EntityValue? Entity { get; private init; }

    public ClassValue? Class { get; private init; }

    public TableValue? Table { get; private init; }

    /// <summary>The function for Function; the owner of the parameter for Param.</summary>
    public FunctionValue? Function { get; private init; }

    public int ParamIndex { get; private init; }

    public static LuaValue Text(string text) => new(ValueKind.Text) { Name = text };

    public static LuaValue OfEntity(EntityValue entity) => new(ValueKind.Entity) { Entity = entity };

    public static LuaValue Including(EntityEvent first)
    {
        var entity = new EntityValue();
        entity.Events.Add(first);
        return OfEntity(entity);
    }

    public static LuaValue ComponentsOf(EntityValue owner) => new(ValueKind.ComponentsTable) { Entity = owner };

    public static LuaValue OfComponent(string name, EntityValue? owner) =>
        new(ValueKind.Component) { Name = name, Entity = owner };

    public static LuaValue OfClass(ClassValue value) => new(ValueKind.Class) { Class = value };

    public static LuaValue Engine(string name, EntityValue? owner) => new(ValueKind.EngineObject) { Name = name, Entity = owner };

    public static LuaValue OfTable(TableValue table) => new(ValueKind.Table) { Table = table };

    public static LuaValue OfFunction(FunctionValue function) => new(ValueKind.Function) { Function = function };

    public static LuaValue OfModule(string path) => new(ValueKind.Module) { Name = path };

    public static LuaValue OfModuleMember(string path, string member) =>
        new(ValueKind.ModuleMember) { Name = path + "#" + member };

    public static LuaValue OfGlobal(string dottedName) => new(ValueKind.Global) { Name = dottedName };

    public static LuaValue OfParam(FunctionValue owner, int index) =>
        new(ValueKind.Param) { Function = owner, ParamIndex = index };
}

internal enum EntityEventKind
{
    Component,
    Part,
    Field,
    IncludePrefab,
    IncludePlayer,
    IncludeParamCall,
    IncludeEntity,
    ApplyLocal,
    ApplyRef,
}

/// <summary>
/// One step in an entity's construction. Component, Part and Field are facts; the rest are resolved when the entity is
/// expanded: IncludePrefab (the final entity of a prefab), IncludePlayer (the full player), IncludeParamCall (the state
/// a factory hands parameter Index when it calls it — Function is the factory when it is in this file, Name its key
/// otherwise), IncludeEntity (Count events of Source; -1 means all of them, its final state), ApplyLocal and ApplyRef
/// (what a helper does to its parameter Index).
/// </summary>
internal sealed class EntityEvent
{
    public required EntityEventKind Kind { get; init; }

    public string Name { get; init; } = "";

    /// <summary>The module path of the file that added a component.</summary>
    public string Origin { get; init; } = "";

    public bool ServerOnly { get; init; }

    public int Index { get; init; }

    public FunctionValue? Function { get; init; }

    public EntityValue? Source { get; init; }

    public int Count { get; init; } = -1;

    public static EntityEvent ComponentAdded(string name, string origin, bool serverOnly) =>
        new()
        {
            Kind = EntityEventKind.Component,
            Name = name,
            Origin = origin,
            ServerOnly = serverOnly,
        };

    public static EntityEvent PartAdded(string name, bool serverOnly) =>
        new()
        {
            Kind = EntityEventKind.Part,
            Name = name,
            ServerOnly = serverOnly,
        };

    public static EntityEvent FieldSet(string name) => new() { Kind = EntityEventKind.Field, Name = name };

    public static EntityEvent Prefab(string name) => new() { Kind = EntityEventKind.IncludePrefab, Name = name };

    public static EntityEvent Player() => new() { Kind = EntityEventKind.IncludePlayer };

    public static EntityEvent ParamCall(string key, FunctionValue? local, int index) =>
        new()
        {
            Kind = EntityEventKind.IncludeParamCall,
            Name = key,
            Function = local,
            Index = index,
        };

    public static EntityEvent Including(EntityValue source, int count = -1) =>
        new()
        {
            Kind = EntityEventKind.IncludeEntity,
            Source = source,
            Count = count,
        };

    public static EntityEvent ApplyLocal(FunctionValue function, int index, bool serverOnly) =>
        new()
        {
            Kind = EntityEventKind.ApplyLocal,
            Function = function,
            Index = index,
            ServerOnly = serverOnly,
        };

    public static EntityEvent ApplyRef(string key, int index, bool serverOnly) =>
        new()
        {
            Kind = EntityEventKind.ApplyRef,
            Name = key,
            Index = index,
            ServerOnly = serverOnly,
        };
}

internal sealed class EntityValue
{
    public List<EntityEvent> Events { get; } = [];

    /// <summary>Set when this is what a function does to one of its parameters.</summary>
    public FunctionValue? ParamOwner { get; init; }

    public int ParamIndex { get; init; }
}

/// <summary>A Prefab(...) call: a literal Name, or the owner's parameter NameParameter when the name is passed in.
/// Line is the call's 0-based line.</summary>
internal sealed record PrefabRegistration(string? Name, int NameParameter, FunctionValue Constructor, int Line);

/// <summary>How strongly a rule decided a parameter's value; a lower rank wins.</summary>
internal static class BindingRank
{
    public const int Declared = 0;
    public const int Factory = 1;
    public const int Callback = 2;
    public const int Generic = 3;
}

/// <summary>A function and its summary: what it does to each parameter, which parameters it calls with an entity and
/// in what state, the prefabs it registers and what it returns — in terms of its parameters and captures.</summary>
internal sealed class FunctionValue
{
    public required string ModulePath { get; init; }

    public required List<string> Parameters { get; init; }

    public bool IsVararg { get; init; }

    /// <summary>True when Parameters[0] is the implicit or explicit self of a method or constructor.</summary>
    public bool IsMethod { get; init; }

    public required int Line { get; init; }

    public required int EndLine { get; init; }

    public required int BodyLine { get; init; }

    public required int BodyColumn { get; init; }

    public string? Name { get; set; }

    public string? Key { get; set; }

    public string? Doc { get; set; }

    public Dictionary<int, EntityValue> ParamEntities { get; } = new();

    public List<(int Parameter, List<EntityEvent> State)> ParamCalls { get; } = [];

    public List<PrefabRegistration> Prefabs { get; } = [];

    public LuaValue Returns { get; set; } = LuaValue.Unknown;

    /// <summary>The variables visible where the function is defined, for the caret pass. Null for corpus files.</summary>
    public ScopeMark? Definition { get; set; }

    public Dictionary<int, (int Rank, LuaValue Value)> Bindings { get; } = new();

    public EntityValue ParamEntity(int index)
    {
        if (!ParamEntities.TryGetValue(index, out var entity))
        {
            entity = new EntityValue { ParamOwner = this, ParamIndex = index };
            ParamEntities[index] = entity;
        }
        return entity;
    }

    public void Bind(int index, int rank, LuaValue value)
    {
        if (!Bindings.TryGetValue(index, out var current) || rank < current.Rank)
            Bindings[index] = (rank, value);
    }
}

internal sealed class ClassValue
{
    public required string ModulePath { get; init; }

    public required int Line { get; init; }

    public string? Name { get; set; }

    public string? Doc { get; set; }

    public FunctionValue? Constructor { get; set; }

    public Dictionary<string, FunctionValue> Methods { get; } = new(StringComparer.Ordinal);

    public List<string> Fields { get; } = [];

    public ClassValue? Base { get; set; }

    /// <summary>A base known only by name: a global class name, or "M:path" for a required module.</summary>
    public string? BaseName { get; set; }

    public void AddField(string name)
    {
        if (!Fields.Contains(name))
            Fields.Add(name);
    }
}

internal sealed class TableValue
{
    public Dictionary<string, LuaValue> Fields { get; } = new(StringComparer.Ordinal);
}

internal sealed class Scope(Scope? parent)
{
    public Scope? Parent { get; } = parent;

    public List<(string Name, LuaValue Value)> Bindings { get; } = [];

    public void Declare(string name, LuaValue value) => Bindings.Add((name, value));

    public bool TryFind(string name, out LuaValue value)
    {
        for (var scope = this; scope is not null; scope = scope.Parent)
        {
            for (int i = scope.Bindings.Count - 1; i >= 0; i--)
            {
                if (scope.Bindings[i].Name == name)
                {
                    value = scope.Bindings[i].Value;
                    return true;
                }
            }
        }
        value = LuaValue.Unknown;
        return false;
    }

    public bool TrySet(string name, LuaValue value)
    {
        for (var scope = this; scope is not null; scope = scope.Parent)
        {
            for (int i = scope.Bindings.Count - 1; i >= 0; i--)
            {
                if (scope.Bindings[i].Name == name)
                {
                    scope.Bindings[i] = (name, value);
                    return true;
                }
            }
        }
        return false;
    }

    public ScopeMark Mark()
    {
        var levels = new List<(Scope Scope, int Count)>();
        for (var scope = this; scope is not null; scope = scope.Parent)
            levels.Add((scope, scope.Bindings.Count));
        return new ScopeMark(levels);
    }
}

/// <summary>The variables visible at one point: each scope level up to the binding count it had then.</summary>
internal sealed class ScopeMark(List<(Scope Scope, int Count)> levels)
{
    /// <summary>Each visible name once, innermost first, with the value its binding holds now.</summary>
    public List<(string Name, LuaValue Value)> Visible()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var visible = new List<(string Name, LuaValue Value)>();
        foreach (var (scope, count) in levels)
        {
            for (int i = Math.Min(count, scope.Bindings.Count) - 1; i >= 0; i--)
            {
                if (seen.Add(scope.Bindings[i].Name))
                    visible.Add(scope.Bindings[i]);
            }
        }
        return visible;
    }
}

/// <summary>
/// The chunk's own scope just after one top-level statement (the first mark: before any), where a caret pass in
/// top-level code starts instead of at line 0. Line and Column are where the statement ended. An entity is kept at the
/// event count it had then, so code below the point does not leak into it; other values read as they are now, as
/// a function's <see cref="FunctionValue.Definition"/> does.
/// </summary>
internal sealed class TopLevelMark
{
    private readonly Scope _scope;
    private readonly int _count;
    private readonly List<(int Index, EntityValue Entity, int Events)>? _entities;

    private TopLevelMark(
        int line,
        int column,
        Scope scope,
        int count,
        List<(int Index, EntityValue Entity, int Events)>? entities
    )
    {
        Line = line;
        Column = column;
        _scope = scope;
        _count = count;
        _entities = entities;
    }

    public int Line { get; }

    public int Column { get; }

    public static TopLevelMark Take(int line, int column, Scope scope)
    {
        List<(int Index, EntityValue Entity, int Events)>? entities = null;
        for (int i = 0; i < scope.Bindings.Count; i++)
        {
            if (scope.Bindings[i].Value is { Kind: ValueKind.Entity, Entity: { } entity })
                (entities ??= []).Add((i, entity, entity.Events.Count));
        }
        return new TopLevelMark(line, column, scope, scope.Bindings.Count, entities);
    }

    /// <summary>A new scope holding what the chunk's scope held at this point.</summary>
    public Scope Restore()
    {
        var restored = new Scope(null);
        int next = 0;
        for (int i = 0; i < _count; i++)
        {
            var (name, value) = _scope.Bindings[i];
            if (_entities is not null && next < _entities.Count && _entities[next].Index == i)
            {
                var (_, entity, events) = _entities[next++];
                value = LuaValue.Including(EntityEvent.Including(entity, events));
            }
            else if (value.Kind == ValueKind.Entity)
            {
                // Bound to an entity only later.
                value = LuaValue.Unknown;
            }
            restored.Declare(name, value);
        }
        return restored;
    }
}

/// <summary>A call whose callee is a module, a module member, or a global called with a function argument: what the
/// index's second phase needs to register prefabs made through factories. Line is the call's 0-based line.</summary>
internal sealed record CallSite(string CalleeKey, List<LuaValue> Arguments, int Line);

internal sealed class DstEngineMethod
{
    public int Uses { get; set; }

    public SortedSet<int> ArgumentCounts { get; } = [];
}

internal sealed class DstKeyTree
{
    public SortedDictionary<string, DstKeyTree> Children { get; } = new(StringComparer.Ordinal);

    public DstKeyTree Child(string key)
    {
        if (!Children.TryGetValue(key, out var child))
        {
            child = new DstKeyTree();
            Children[key] = child;
        }
        return child;
    }

    public void AddPath(IEnumerable<string> keys)
    {
        var node = this;
        foreach (string key in keys)
            node = node.Child(key);
    }

    public void Merge(DstKeyTree other)
    {
        foreach (var (key, child) in other.Children)
            Child(key).Merge(child);
    }
}

/// <summary>The vocabularies one file contributes to the index.</summary>
internal sealed class LuaHarvest
{
    public SortedSet<string> Tags { get; } = new(StringComparer.Ordinal);

    public SortedSet<string> Events { get; } = new(StringComparer.Ordinal);

    public SortedSet<string> Requires { get; } = new(StringComparer.Ordinal);

    public SortedSet<string> PrefabNames { get; } = new(StringComparer.Ordinal);

    public SortedSet<string> EngineParts { get; } = new(StringComparer.Ordinal);

    /// <summary>Engine object name (the field before ':', e.g. "AnimState") to method to use.</summary>
    public Dictionary<string, Dictionary<string, DstEngineMethod>> EngineCalls { get; } = new(StringComparer.Ordinal);

    public DstKeyTree Tuning { get; } = new();

    public DstKeyTree Strings { get; } = new();

    /// <summary>Mod environment name to its parameters when it is a function, or null.</summary>
    public Dictionary<string, List<string>?> ModEnvironment { get; } = new(StringComparer.Ordinal);

    public void AddEngineCall(string objectName, string method, int argumentCount)
    {
        if (!EngineCalls.TryGetValue(objectName, out var methods))
        {
            methods = new Dictionary<string, DstEngineMethod>(StringComparer.Ordinal);
            EngineCalls[objectName] = methods;
        }
        if (!methods.TryGetValue(method, out var use))
        {
            use = new DstEngineMethod();
            methods[method] = use;
        }
        use.Uses++;
        use.ArgumentCounts.Add(argumentCount);
    }
}
