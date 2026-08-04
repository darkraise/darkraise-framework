namespace Darkraise.Win32UI.Controls;

/// <summary>A registered node template: the factory that builds its content and its default handles.</summary>
internal readonly record struct NodeTypeRegistration(
    Func<GraphNode, Control> Factory,
    IReadOnlyList<GraphHandle>? DefaultHandles
);

/// <summary>Maps a node's <see cref="GraphNode.Type"/> to the template that renders it.</summary>
internal sealed class NodeTypeRegistry
{
    private readonly Dictionary<string, NodeTypeRegistration> _registrations = new(StringComparer.Ordinal);

    internal void Register(string type, Func<GraphNode, Control> factory, IReadOnlyList<GraphHandle>? defaultHandles)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(type);
        ArgumentNullException.ThrowIfNull(factory);
        _registrations[type] = new NodeTypeRegistration(factory, defaultHandles);
    }

    internal bool TryGet(string type, out NodeTypeRegistration registration) =>
        _registrations.TryGetValue(type, out registration);
}
