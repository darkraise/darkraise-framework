namespace Darkraise.Games.DontStarve.Lua;

/// <summary>Who added a component (a module path) and whether it exists on the server only.</summary>
internal sealed record ComponentOrigin(string Origin, bool ServerOnly);

/// <summary>An entity resolved to plain facts: its components, engine parts and fields, in the order first added.</summary>
internal sealed class EntityShape
{
    public Dictionary<string, ComponentOrigin> Components { get; } = new(StringComparer.Ordinal);

    public List<string> Parts { get; } = [];

    public List<string> Fields { get; } = [];

    /// <summary>The first origin is kept; a component is server only only when every add of it is.</summary>
    public void AddComponent(string name, string origin, bool serverOnly)
    {
        if (Components.TryGetValue(name, out var existing))
        {
            if (existing.ServerOnly && !serverOnly)
                Components[name] = existing with { ServerOnly = false };
            return;
        }
        Components[name] = new ComponentOrigin(origin, serverOnly);
    }

    public void AddPart(string name)
    {
        if (!Parts.Contains(name))
            Parts.Add(name);
    }

    public void AddField(string name)
    {
        if (!Fields.Contains(name))
            Fields.Add(name);
    }

    public void UnionWith(EntityShape other, bool serverOnly)
    {
        foreach (var (name, origin) in other.Components)
            AddComponent(name, origin.Origin, origin.ServerOnly || serverOnly);
        foreach (string part in other.Parts)
            AddPart(part);
        foreach (string field in other.Fields)
            AddField(field);
    }
}
