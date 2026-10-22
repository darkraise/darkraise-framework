namespace Darkraise.Games.DontStarve.Lua;

/// <summary>
/// Resolves an entity's events to an <see cref="EntityShape"/>. A reference is looked up first in the symbolic tables
/// (the files being indexed, during a build) and then in the index, so the same code serves the index's second phase
/// and the editor. Nesting is capped at eight levels, and a reference already being expanded is skipped, so cycles
/// and unresolved chains end instead of recursing.
/// </summary>
internal sealed class EntityExpander
{
    private const int MaxDepth = 8;

    private readonly DstApiIndex _index;
    private readonly Func<string, FunctionValue?>? _symbolicFunction;
    private readonly Func<string, List<EntityEvent>?>? _symbolicPrefab;
    private readonly Func<List<EntityEvent>?>? _symbolicPlayer;
    private readonly HashSet<object> _active = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<string> _activePrefabs = new(StringComparer.Ordinal);

    public EntityExpander(
        DstApiIndex index,
        Func<string, FunctionValue?>? symbolicFunction = null,
        Func<string, List<EntityEvent>?>? symbolicPrefab = null,
        Func<List<EntityEvent>?>? symbolicPlayer = null
    )
    {
        _index = index;
        _symbolicFunction = symbolicFunction;
        _symbolicPrefab = symbolicPrefab;
        _symbolicPlayer = symbolicPlayer;
    }

    public EntityShape Expand(IReadOnlyList<EntityEvent> events, int count = -1)
    {
        var shape = new EntityShape();
        Into(shape, events, count, serverOnly: false, depth: 0);
        return shape;
    }

    private void Into(EntityShape shape, IReadOnlyList<EntityEvent> events, int count, bool serverOnly, int depth)
    {
        if (depth > MaxDepth)
            return;
        int limit = count < 0 ? events.Count : Math.Min(count, events.Count);
        for (int i = 0; i < limit; i++)
        {
            var e = events[i];
            bool server = serverOnly || e.ServerOnly;
            switch (e.Kind)
            {
                case EntityEventKind.Component:
                    shape.AddComponent(e.Name, e.Origin, server);
                    break;
                case EntityEventKind.Part:
                    shape.AddPart(e.Name);
                    break;
                case EntityEventKind.Field:
                    shape.AddField(e.Name);
                    break;
                case EntityEventKind.IncludeEntity when e.Source is not null:
                    Nested(shape, e.Source, e.Source.Events, e.Count, server, depth);
                    break;
                case EntityEventKind.IncludePrefab:
                    IncludePrefab(shape, e.Name, server, depth);
                    break;
                case EntityEventKind.IncludePlayer:
                    IncludePlayer(shape, server, depth);
                    break;
                case EntityEventKind.IncludeParamCall:
                    IncludeParamCall(shape, e, server, depth);
                    break;
                case EntityEventKind.ApplyLocal when e.Function is not null:
                    ApplyFunction(shape, e.Function, e.Index, server, depth);
                    break;
                case EntityEventKind.ApplyRef:
                    ApplyRef(shape, e.Name, e.Index, server, depth);
                    break;
                default:
                    break;
            }
        }
    }

    private void Nested(EntityShape shape, object guard, IReadOnlyList<EntityEvent> events, int count, bool serverOnly, int depth)
    {
        if (!_active.Add(guard))
            return;
        Into(shape, events, count, serverOnly, depth + 1);
        _active.Remove(guard);
    }

    private void IncludePrefab(EntityShape shape, string name, bool serverOnly, int depth)
    {
        if (_symbolicPrefab?.Invoke(name) is { } events)
        {
            if (!_activePrefabs.Add(name))
                return;
            Into(shape, events, -1, serverOnly, depth + 1);
            _activePrefabs.Remove(name);
            return;
        }
        if (_index.FindPrefab(name) is { } expanded)
            shape.UnionWith(expanded, serverOnly);
    }

    private void IncludePlayer(EntityShape shape, bool serverOnly, int depth)
    {
        if (_symbolicPlayer?.Invoke() is { } events)
            Nested(shape, events, events, -1, serverOnly, depth);
        else if (_index.FindPlayer() is { } player)
            shape.UnionWith(player, serverOnly);
    }

    private void IncludeParamCall(EntityShape shape, EntityEvent include, bool serverOnly, int depth)
    {
        var function = include.Function ?? _symbolicFunction?.Invoke(include.Name);
        if (function is not null)
        {
            foreach (var (parameter, state) in function.ParamCalls)
            {
                if (parameter == include.Index)
                    Nested(shape, state, state, -1, serverOnly, depth);
            }
            return;
        }
        if (_index.FindFunction(include.Name) is { } info && info.ParamCalls.TryGetValue(include.Index, out var called))
            shape.UnionWith(called, serverOnly);
    }

    private void ApplyFunction(EntityShape shape, FunctionValue function, int index, bool serverOnly, int depth)
    {
        if (function.ParamEntities.TryGetValue(index, out var entity))
            Nested(shape, entity, entity.Events, -1, serverOnly, depth);
    }

    private void ApplyRef(EntityShape shape, string key, int index, bool serverOnly, int depth)
    {
        if (_symbolicFunction?.Invoke(key) is { } function)
        {
            ApplyFunction(shape, function, index, serverOnly, depth);
            return;
        }
        if (_index.FindFunction(key) is { } info && info.ParamAdds.TryGetValue(index, out var adds))
            shape.UnionWith(adds, serverOnly);
    }
}
