namespace Darkraise.Win32UI.Controls;

using System.Buffers;
using System.Text;
using System.Text.Json;
using Darkraise.Win32UI.Graphics;

public partial class NodeGraph
{
    /// <summary>
    /// The schema version written by <see cref="ToJson"/>. <see cref="LoadJson"/> rejects anything
    /// newer than it understands rather than guessing at fields it has never seen.
    /// </summary>
    public const int JsonSchemaVersion = 1;

    /// <summary>
    /// Serialize the graph's model — nodes, their handles, edges and the viewport — to JSON.
    /// <para/>
    /// What travels is the model, not the presentation built from it. A node's
    /// <see cref="GraphNode.Type"/> is written rather than the control tree it produced, so loading
    /// rebuilds content through <see cref="RegisterNodeType"/>; the receiving graph must have the
    /// same types registered. <see cref="GraphNode.Tag"/>, <see cref="GraphNode.Toolbar"/>,
    /// <see cref="GraphEdge.Toolbar"/> and <see cref="GraphEdge.CustomRouter"/> hold live objects
    /// and delegates with no textual form, so they are deliberately absent — a consumer that needs
    /// them re-attaches them after loading, keyed by id.
    /// <para/>
    /// Selection is transient rather than model state and is not written.
    /// </summary>
    public string ToJson(bool indented = false)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = indented }))
        {
            writer.WriteStartObject();
            writer.WriteNumber("version", JsonSchemaVersion);

            writer.WriteStartObject("viewport");
            writer.WriteNumber("x", Viewport.X);
            writer.WriteNumber("y", Viewport.Y);
            writer.WriteNumber("zoom", Viewport.Zoom);
            writer.WriteEndObject();

            writer.WriteStartArray("nodes");
            foreach (var node in Nodes)
                WriteNode(writer, node);
            writer.WriteEndArray();

            writer.WriteStartArray("edges");
            foreach (var edge in Edges)
                WriteEdge(writer, edge);
            writer.WriteEndArray();

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private static void WriteNode(Utf8JsonWriter writer, GraphNode node)
    {
        writer.WriteStartObject();
        writer.WriteString("id", node.Id);
        writer.WriteString("type", node.Type);
        if (node.Label is { } label)
            writer.WriteString("label", label);
        writer.WriteNumber("x", node.X);
        writer.WriteNumber("y", node.Y);

        // Null width means "measure the content", which is a different node from one pinned to the
        // size that measurement happened to produce. Omitting the key preserves that distinction.
        if (node.Width is { } width)
            writer.WriteNumber("width", width);
        if (node.Height is { } height)
            writer.WriteNumber("height", height);

        writer.WriteBoolean("visible", node.Visible);
        writer.WriteBoolean("draggable", node.Draggable);
        writer.WriteBoolean("selectable", node.Selectable);
        writer.WriteBoolean("connectable", node.Connectable);
        writer.WriteBoolean("deletable", node.Deletable);
        writer.WriteBoolean("resizable", node.Resizable);
        writer.WriteNumber("minWidth", node.MinWidth);
        writer.WriteNumber("minHeight", node.MinHeight);

        writer.WriteStartArray("handles");
        foreach (var handle in node.Handles)
        {
            writer.WriteStartObject();
            writer.WriteString("id", handle.Id);
            writer.WriteString("kind", handle.Kind.ToString());
            writer.WriteString("side", handle.Side.ToString());
            writer.WriteNumber("alignment", handle.Alignment);
            writer.WriteNumber("offsetX", handle.Offset.X);
            writer.WriteNumber("offsetY", handle.Offset.Y);
            writer.WriteBoolean("connectable", handle.Connectable);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();

        writer.WriteEndObject();
    }

    private static void WriteEdge(Utf8JsonWriter writer, GraphEdge edge)
    {
        writer.WriteStartObject();
        writer.WriteString("id", edge.Id);
        writer.WriteString("source", edge.SourceId);
        writer.WriteString("target", edge.TargetId);
        if (edge.SourceHandleId is { } sourceHandle)
            writer.WriteString("sourceHandle", sourceHandle);
        if (edge.TargetHandleId is { } targetHandle)
            writer.WriteString("targetHandle", targetHandle);
        writer.WriteString("routing", edge.Routing.ToString());
        if (edge.Label is { } label)
            writer.WriteString("label", label);
        writer.WriteBoolean("labelBackground", edge.LabelBackground);
        writer.WriteString("markerStart", edge.MarkerStart.ToString());
        writer.WriteString("markerEnd", edge.MarkerEnd.ToString());
        writer.WriteNumber("strokeWidth", edge.StrokeWidth);
        if (edge.Stroke is { } stroke)
            writer.WriteString("stroke", ToHex(stroke));
        writer.WriteBoolean("deletable", edge.Deletable);
        writer.WriteBoolean("reconnectable", edge.Reconnectable);
        writer.WriteBoolean("animated", edge.Animated);
        writer.WriteEndObject();
    }

    /// <summary>
    /// Replace this graph's contents with the model described by <paramref name="json"/>.
    /// <para/>
    /// The load is all-or-nothing: everything is parsed and validated into detached objects before
    /// the graph is touched, so a malformed document leaves the canvas exactly as it was rather
    /// than half-replaced. Node types must already be registered — see <see cref="ToJson"/> for
    /// what deliberately does not travel.
    /// </summary>
    /// <exception cref="ArgumentException">The document is malformed, or its schema is newer than
    /// <see cref="JsonSchemaVersion"/>.</exception>
    public void LoadJson(string json)
    {
        ArgumentException.ThrowIfNullOrEmpty(json);

        List<GraphNode> nodes;
        List<GraphEdge> edges;
        GraphViewport? viewport;

        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new ArgumentException("The graph document must be a JSON object.", nameof(json));

            int version = root.TryGetProperty("version", out var versionElement) ? versionElement.GetInt32() : JsonSchemaVersion;
            if (version > JsonSchemaVersion)
                throw new ArgumentException(
                    $"The graph document is schema version {version}; this build understands up to {JsonSchemaVersion}.",
                    nameof(json)
                );

            nodes = ReadNodes(root);
            edges = ReadEdges(root);
            viewport = ReadViewport(root);
        }
        catch (JsonException ex)
        {
            throw new ArgumentException("The graph document is not valid JSON.", nameof(json), ex);
        }
        catch (Exception ex) when (ex is InvalidOperationException or FormatException or OverflowException)
        {
            // A well-formed document whose values are the wrong shape — a string where a number
            // belongs, an unknown enum name. Same outcome for the caller as malformed JSON.
            throw new ArgumentException("The graph document has an unexpected shape.", nameof(json), ex);
        }

        // Only now is anything mutated. One selection batch so a load reports a single change
        // rather than one per object cleared.
        BeginSelectionBatch();
        try
        {
            Edges.Clear();
            Nodes.Clear();
            foreach (var node in nodes)
                Nodes.Add(node);
            foreach (var edge in edges)
                Edges.Add(edge);
        }
        finally
        {
            EndSelectionBatch();
        }

        if (viewport is { } restored)
            SetViewport(restored);
    }

    private static List<GraphNode> ReadNodes(JsonElement root)
    {
        var nodes = new List<GraphNode>();
        if (!root.TryGetProperty("nodes", out var array) || array.ValueKind != JsonValueKind.Array)
            return nodes;

        foreach (var element in array.EnumerateArray())
        {
            var node = new GraphNode
            {
                Id = RequiredString(element, "id"),
                Type = OptionalString(element, "type") ?? "default",
                Label = OptionalString(element, "label"),
                Width = OptionalSingle(element, "width"),
                Height = OptionalSingle(element, "height"),
                Visible = OptionalBoolean(element, "visible") ?? true,
                Draggable = OptionalBoolean(element, "draggable") ?? true,
                Selectable = OptionalBoolean(element, "selectable") ?? true,
                Connectable = OptionalBoolean(element, "connectable") ?? true,
                Deletable = OptionalBoolean(element, "deletable") ?? true,
                Resizable = OptionalBoolean(element, "resizable") ?? false,
                MinWidth = OptionalSingle(element, "minWidth") ?? 20f,
                MinHeight = OptionalSingle(element, "minHeight") ?? 20f,
            };
            node.SetPosition(OptionalSingle(element, "x") ?? 0f, OptionalSingle(element, "y") ?? 0f);

            // Populated before the node joins the graph: the registry only supplies its default
            // handles to a node that has none, so adding them afterwards would leave the node
            // carrying both sets.
            if (element.TryGetProperty("handles", out var handles) && handles.ValueKind == JsonValueKind.Array)
                foreach (var handleElement in handles.EnumerateArray())
                    node.Handles.Add(ReadHandle(handleElement));

            nodes.Add(node);
        }

        return nodes;
    }

    private static GraphHandle ReadHandle(JsonElement element) =>
        new()
        {
            Id = RequiredString(element, "id"),
            Kind = ParseEnum(OptionalString(element, "kind"), HandleKind.Source),
            Side = ParseEnum(OptionalString(element, "side"), HandleSide.Right),
            Alignment = OptionalSingle(element, "alignment") ?? 0.5f,
            Offset = new GraphPoint(OptionalSingle(element, "offsetX") ?? 0f, OptionalSingle(element, "offsetY") ?? 0f),
            Connectable = OptionalBoolean(element, "connectable") ?? true,
        };

    private static List<GraphEdge> ReadEdges(JsonElement root)
    {
        var edges = new List<GraphEdge>();
        if (!root.TryGetProperty("edges", out var array) || array.ValueKind != JsonValueKind.Array)
            return edges;

        foreach (var element in array.EnumerateArray())
            edges.Add(
                new GraphEdge
                {
                    Id = RequiredString(element, "id"),
                    SourceId = RequiredString(element, "source"),
                    TargetId = RequiredString(element, "target"),
                    SourceHandleId = OptionalString(element, "sourceHandle"),
                    TargetHandleId = OptionalString(element, "targetHandle"),
                    Routing = ParseEnum(OptionalString(element, "routing"), GraphEdgeRouting.Bezier),
                    Label = OptionalString(element, "label"),
                    LabelBackground = OptionalBoolean(element, "labelBackground") ?? true,
                    MarkerStart = ParseEnum(OptionalString(element, "markerStart"), GraphMarker.None),
                    MarkerEnd = ParseEnum(OptionalString(element, "markerEnd"), GraphMarker.None),
                    StrokeWidth = OptionalSingle(element, "strokeWidth") ?? 2f,
                    Stroke = ParseColor(OptionalString(element, "stroke")),
                    Deletable = OptionalBoolean(element, "deletable") ?? true,
                    Reconnectable = OptionalBoolean(element, "reconnectable") ?? true,
                    Animated = OptionalBoolean(element, "animated") ?? false,
                }
            );

        return edges;
    }

    private static GraphViewport? ReadViewport(JsonElement root)
    {
        if (!root.TryGetProperty("viewport", out var element) || element.ValueKind != JsonValueKind.Object)
            return null;

        return new GraphViewport(
            OptionalSingle(element, "x") ?? 0f,
            OptionalSingle(element, "y") ?? 0f,
            OptionalSingle(element, "zoom") ?? 1f
        );
    }

    private static string RequiredString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()!
            : throw new ArgumentException($"A graph object is missing its required '{name}'.");

    /// <summary>
    /// A key that is absent, or explicitly null, means "use the default". A key that is PRESENT but
    /// of the wrong kind is an error, not a default: coercing a string where a number belongs would
    /// quietly park a node at the origin, which is the same silent corruption an unrecognised enum
    /// name is refused for.
    /// </summary>
    private static bool TryReadOptional(JsonElement element, string name, JsonValueKind expected, out JsonElement value)
    {
        if (!element.TryGetProperty(name, out value) || value.ValueKind == JsonValueKind.Null)
            return false;

        bool matches = expected switch
        {
            JsonValueKind.True => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
            _ => value.ValueKind == expected,
        };

        return matches ? true : throw new ArgumentException($"'{name}' is not a {expected}.");
    }

    private static string? OptionalString(JsonElement element, string name) =>
        TryReadOptional(element, name, JsonValueKind.String, out var value) ? value.GetString() : null;

    private static float? OptionalSingle(JsonElement element, string name) =>
        TryReadOptional(element, name, JsonValueKind.Number, out var value) ? value.GetSingle() : null;

    private static bool? OptionalBoolean(JsonElement element, string name) =>
        TryReadOptional(element, name, JsonValueKind.True, out var value) ? value.GetBoolean() : null;

    /// <summary>
    /// Enum names round-trip as text so a document stays readable and survives members being
    /// reordered. An unrecognised name is an error rather than a silent fallback: quietly turning
    /// an edge the writer marked SmoothStep into a Bezier would corrupt the graph without saying so.
    /// </summary>
    private static TEnum ParseEnum<TEnum>(string? value, TEnum fallback)
        where TEnum : struct, Enum
    {
        if (value is null)
            return fallback;

        return Enum.TryParse<TEnum>(value, ignoreCase: true, out var parsed)
            ? parsed
            : throw new ArgumentException($"'{value}' is not a valid {typeof(TEnum).Name}.");
    }

    private static string ToHex(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}{color.A:X2}";

    private static Color? ParseColor(string? value)
    {
        if (value is null)
            return null;

        var span = value.AsSpan().TrimStart('#');
        if (span.Length is not (6 or 8))
            throw new ArgumentException($"'{value}' is not a #RRGGBB or #RRGGBBAA colour.");

        byte r = ParseByte(span[..2]);
        byte g = ParseByte(span[2..4]);
        byte b = ParseByte(span[4..6]);
        byte a = span.Length == 8 ? ParseByte(span[6..8]) : (byte)255;
        return new Color(r, g, b, a);

        static byte ParseByte(ReadOnlySpan<char> hex) =>
            byte.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out byte parsed)
                ? parsed
                : throw new ArgumentException($"'{hex}' is not a hex byte.");
    }
}
