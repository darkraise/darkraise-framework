using System.Numerics;

namespace Darkraise.Models.Fbx;

/// <summary>
/// The object graph of an FBX file: its objects by id, the connections between them, its global settings and the
/// property templates its objects fall back on.
/// </summary>
internal sealed class FbxDocument
{
    private readonly Dictionary<long, List<FbxLink>> _children = [];
    private readonly Dictionary<long, List<FbxLink>> _parents = [];

    private FbxDocument(int version, FbxProperties settings, Dictionary<long, FbxObject> objects)
    {
        Version = version;
        Settings = settings;
        Objects = objects;
    }

    public int Version { get; }

    /// <summary>The <c>GlobalSettings</c> properties: axes and unit.</summary>
    public FbxProperties Settings { get; }

    /// <summary>
    /// How many frames a second the file's clips have, by <c>TimeMode</c>, or null when it names none, or one that is no rate.
    /// </summary>
    public double? Rate =>
        Settings.Integer("TimeMode", 0) switch
        {
            1 => 120,
            2 => 100,
            3 => 60,
            4 => 50,
            5 => 48,
            6 or 7 => 30,
            8 or 9 => 30_000 / 1001.0,
            10 => 25,
            11 => 24,
            12 => 1000,
            13 => 24_000 / 1001.0,
            14 => Settings.Number("CustomFrameRate", 0) is var rate and > 0 and <= 1000 ? rate : null,
            15 => 96,
            16 => 72,
            17 => 60_000 / 1001.0,
            18 => 120_000 / 1001.0,
            _ => null,
        };

    public Dictionary<long, FbxObject> Objects { get; }

    /// <summary>The objects in the order the file lists them.</summary>
    public List<FbxObject> Ordered { get; } = [];

    public static FbxDocument Build(int version, FbxNode[] roots)
    {
        var templates = new Dictionary<string, Dictionary<string, FbxNode>>(StringComparer.Ordinal);
        if (Find(roots, "Definitions") is { } definitions)
        {
            foreach (FbxNode type in definitions.ChildrenNamed("ObjectType"))
            {
                if (type.Properties.Length > 0 && type.Child("PropertyTemplate")?.Child("Properties70") is { } template)
                    templates[type.Text(0)] = FbxProperties.Index(template);
            }
        }

        FbxProperties settings = Find(roots, "GlobalSettings")?.Child("Properties70") is { } global
            ? new FbxProperties(FbxProperties.Index(global), null)
            : FbxProperties.Empty;

        var objects = new Dictionary<long, FbxObject>();
        var ordered = new List<FbxObject>();
        if (Find(roots, "Objects") is { } list)
        {
            foreach (FbxNode node in list.Children)
            {
                if (node.Properties.Length < 1 || node.Properties[0] is not long id)
                    continue;
                string fullName = node.Properties.Length > 1 ? node.Text(1) : "";
                string subclass = node.Properties.Length > 2 && node.Properties[2] is string kind ? kind : "";
                var own = node.Child("Properties70") is { } properties ? FbxProperties.Index(properties) : [];
                var props = new FbxProperties(own, templates.GetValueOrDefault(node.Name));
                var item = new FbxObject(id, node.Name, NameOf(fullName), subclass, node, props);
                if (objects.TryAdd(id, item))
                    ordered.Add(item);
            }
        }

        var document = new FbxDocument(version, settings, objects);
        document.Ordered.AddRange(ordered);
        if (Find(roots, "Connections") is { } connections)
        {
            foreach (FbxNode link in connections.ChildrenNamed("C"))
            {
                if (link.Properties.Length < 3)
                    continue;
                string kind = link.Text(0);
                long child = link.Long(1);
                long parent = link.Long(2);
                string? property = kind == "OP" && link.Properties.Length > 3 ? link.Text(3) : null;
                document.Link(new FbxLink(child, parent, property));
            }
        }

        return document;
    }

    /// <summary>The objects connected under <paramref name="parent"/>, in the order the file connects them.</summary>
    public IEnumerable<(FbxObject Child, string? Property)> ChildrenOf(long parent)
    {
        if (!_children.TryGetValue(parent, out List<FbxLink>? links))
            yield break;
        foreach (FbxLink link in links)
        {
            if (Objects.TryGetValue(link.Child, out FbxObject? child))
                yield return (child, link.Property);
        }
    }

    /// <summary>The objects <paramref name="child"/> is connected under, with the property it is connected to.</summary>
    public IEnumerable<(FbxObject Parent, string? Property)> ParentsOf(long child)
    {
        if (!_parents.TryGetValue(child, out List<FbxLink>? links))
            yield break;
        foreach (FbxLink link in links)
        {
            if (Objects.TryGetValue(link.Parent, out FbxObject? parent))
                yield return (parent, link.Property);
        }
    }

    /// <summary>Whether <paramref name="child"/> is connected under the scene root, id 0.</summary>
    public bool IsUnderRoot(long child) =>
        _parents.TryGetValue(child, out List<FbxLink>? links) && links.Any(link => link.Parent == 0);

    private void Link(FbxLink link)
    {
        if (!_children.TryGetValue(link.Parent, out List<FbxLink>? children))
            _children[link.Parent] = children = [];
        children.Add(link);
        if (!_parents.TryGetValue(link.Child, out List<FbxLink>? parents))
            _parents[link.Child] = parents = [];
        parents.Add(link);
    }

    private static FbxNode? Find(FbxNode[] roots, string name) => roots.FirstOrDefault(root => root.Name == name);

    // A binary file writes "Name\0\x01Class"; the class after the separator repeats the record's.
    private static string NameOf(string fullName)
    {
        int separator = fullName.IndexOf("\0\u0001", StringComparison.Ordinal);
        return separator < 0 ? fullName : fullName[..separator];
    }

    private readonly record struct FbxLink(long Child, long Parent, string? Property);
}

/// <summary>An object of an FBX file, such as a <c>Model</c>, a <c>Geometry</c> or a <c>Material</c>.</summary>
/// <param name="Id">The object's id, unique in the file.</param>
/// <param name="Type">The record's name: <c>Model</c>, <c>Geometry</c>, <c>Material</c>…</param>
/// <param name="Name">The object's name.</param>
/// <param name="Subclass">The record's third property, such as <c>Mesh</c> or <c>LimbNode</c>.</param>
/// <param name="Node">The object's record.</param>
/// <param name="Properties">Its properties, with its type's template.</param>
internal sealed record FbxObject(long Id, string Type, string Name, string Subclass, FbxNode Node, FbxProperties Properties);

/// <summary>An object's <c>Properties70</c>, falling back on its type's template for a property it does not set.</summary>
internal sealed class FbxProperties(Dictionary<string, FbxNode> own, Dictionary<string, FbxNode>? template)
{
    public static FbxProperties Empty { get; } = new([], null);

    public static Dictionary<string, FbxNode> Index(FbxNode properties)
    {
        var index = new Dictionary<string, FbxNode>(StringComparer.Ordinal);
        foreach (FbxNode property in properties.ChildrenNamed("P"))
        {
            if (property.Properties.Length > 0 && property.Properties[0] is string name)
                index[name] = property;
        }

        return index;
    }

    /// <summary>Whether the object itself sets <paramref name="name"/>, not its template.</summary>
    public bool Sets(string name) => own.ContainsKey(name);

    public double Number(string name, double fallback) =>
        Find(name) is { Properties.Length: > 4 } property && property.Properties[4] is not string ? property.Number(4) : fallback;

    /// <summary>The number the object itself sets, ignoring its template, or null.</summary>
    public double? OwnNumber(string name) =>
        own.TryGetValue(name, out FbxNode? property) && property.Properties.Length > 4 && property.Properties[4] is not string
            ? property.Number(4)
            : null;

    public long Integer(string name, long fallback) =>
        Find(name) is { Properties.Length: > 4 } property && property.Properties[4] is not string ? property.Long(4) : fallback;

    public bool Bool(string name, bool fallback) => Integer(name, fallback ? 1 : 0) != 0;

    public Vector3 Vector(string name, Vector3 fallback) =>
        Find(name) is { Properties.Length: > 6 } property
            ? new Vector3((float)property.Number(4), (float)property.Number(5), (float)property.Number(6))
            : fallback;

    public string? Text(string name) =>
        Find(name) is { Properties.Length: > 4 } property && property.Properties[4] is string text ? text : null;

    private FbxNode? Find(string name) =>
        own.TryGetValue(name, out FbxNode? property) ? property : template?.GetValueOrDefault(name);
}
