namespace Darkraise.Win32UI.Controls;

using System.Buffers;
using System.Text;
using System.Text.Json;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout.Graph;

public partial class NodeGraph
{
    /// <summary>
    /// The schema version written by <see cref="ToJson"/>. <see cref="LoadJson"/> rejects anything
    /// newer than it understands rather than guessing at fields it has never seen.
    /// </summary>
    /// <summary>
    /// Version 2 added the optional node key <c>parentId</c> and the optional document key
    /// <c>annotations</c>. Version 3 added shapes (<c>shape</c>, <c>style</c>, <c>shapeData</c>,
    /// <c>edgeAttachment</c>) and edge styling (<c>dash</c>, <c>customDash</c>, <c>cornerRadius</c>,
    /// <c>waypoints</c>). Plan 3b added node <c>zIndex</c> and <c>labelEditable</c>, edge
    /// <c>labelEditable</c>, annotation <c>movable</c> and <c>resizable</c>, all optional, without a
    /// bump. Every addition is optional, which is what lets an older document load unchanged.
    /// Version 4 changed what an absent or null per-node key MEANS: in a version-4 document it is an
    /// inherited value rather than the historical default, so <c>labelPlacement</c> and the new
    /// <c>chrome</c>, <c>padding</c>, <c>minSize</c> and <c>labelInFootprint</c> keys round-trip an
    /// inherited value as still inherited. Documents at version 3 and below keep the old reading, which
    /// is why the reader takes the version rather than applying one rule to both.
    /// <c>edgeAttachment</c> stays outside the version-4 rule on purpose: there is no graph-wide
    /// attachment default yet for an absent key to inherit, so it keeps reading as the historical
    /// <c>Fixed</c> until that default exists — at which point inheriting from it is a new version,
    /// not a retrofit of 4.
    /// The edge keys <c>sourceAttachment</c> and <c>targetAttachment</c> are optional and read as
    /// <c>Inherit</c> when absent, so they too arrived without a bump.
    /// </summary>
    public const int JsonSchemaVersion = 4;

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

            writer.WriteStartArray("annotations");
            if (_annotations is not null)
                foreach (var annotation in _annotations)
                    WriteAnnotation(writer, annotation);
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

        // Omitted rather than written as null when absent: an unattached node and one attached to
        // nothing are the same node, and the key is what distinguishes "no value" from a value.
        if (node.ParentId is { } parentId)
            writer.WriteString("parentId", parentId);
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
        writer.WriteBoolean("showBackground", node.ShowBackground);
        writer.WriteNumber("minWidth", node.MinWidth);
        writer.WriteNumber("minHeight", node.MinHeight);

        if (node.Shape is { } shape)
            writer.WriteString("shape", shape.ToString());
        if (node.EdgeAttachment != EdgeAttachment.Fixed)
            writer.WriteString("edgeAttachment", node.EdgeAttachment.ToString());
        if (node.ZIndex != 0)
            writer.WriteNumber("zIndex", node.ZIndex);
        if (node.LabelEditable)
            writer.WriteBoolean("labelEditable", true);

        // Omitted when null, never written as a resolved value: a node that inherits its chrome is a
        // different node from one pinned to whatever the graph happened to resolve at save time, and
        // writing the resolved value would silently stop a later preset change from reaching it.
        if (node.Chrome is { } chrome)
            writer.WriteString("chrome", chrome.ToString());
        if (node.Padding is { } padding)
            writer.WriteNumber("padding", padding);
        if (node.MinSize is { } minSize)
        {
            writer.WriteStartObject("minSize");
            writer.WriteNumber("width", minSize.Width);
            writer.WriteNumber("height", minSize.Height);
            writer.WriteEndObject();
        }
        if (node.LabelInFootprint is { } labelInFootprint)
            writer.WriteBoolean("labelInFootprint", labelInFootprint);
        WriteStyle(writer, node.Style);
        if (node.ShapeData is { } data)
            WriteShapeData(writer, data);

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

    private static bool IsDefault(GraphNodeStyle s) =>
        s.Fill is null
        && s.Stroke is null
        && s.StrokeWidth is null
        && s.Dash == GraphDash.Solid
        && s.CustomDash is null
        && s.CornerRadius is null
        && s.TextColor is null
        && s.FontSize is null
        && s.LabelPlacement is null;

    private static void WriteStyle(Utf8JsonWriter writer, GraphNodeStyle style)
    {
        if (IsDefault(style))
            return;

        writer.WriteStartObject("style");
        if (style.Fill is { } fill)
            writer.WriteString("fill", ToHex(fill));
        if (style.Stroke is { } stroke)
            writer.WriteString("stroke", ToHex(stroke));
        if (style.StrokeWidth is { } strokeWidth)
            writer.WriteNumber("strokeWidth", strokeWidth);
        if (style.Dash != GraphDash.Solid)
            writer.WriteString("dash", style.Dash.ToString());
        if (style.CustomDash is { } custom)
            WriteDash(writer, "customDash", custom);
        if (style.CornerRadius is { } radius)
            writer.WriteNumber("cornerRadius", radius);
        if (style.TextColor is { } text)
            writer.WriteString("textColor", ToHex(text));
        if (style.FontSize is { } font)
            writer.WriteNumber("fontSize", font);
        if (style.LabelPlacement is { } placement)
            writer.WriteString("labelPlacement", placement.ToString());
        writer.WriteEndObject();
    }

    private static void WriteShapeData(Utf8JsonWriter writer, GraphShapeData data)
    {
        writer.WriteStartObject("shapeData");
        writer.WriteStartArray("compartments");
        foreach (var compartment in data.Compartments)
        {
            writer.WriteStartArray();
            foreach (string line in compartment)
                writer.WriteStringValue(line);
            writer.WriteEndArray();
        }
        writer.WriteEndArray();
        if (data.Stereotype is { } stereotype)
            writer.WriteString("stereotype", stereotype);
        if (data.EventIcon != BpmnEventIcon.None)
            writer.WriteString("eventIcon", data.EventIcon.ToString());
        if (data.TaskMarker != BpmnTaskMarker.None)
            writer.WriteString("taskMarker", data.TaskMarker.ToString());
        writer.WriteEndObject();
    }

    /// <summary>A dash travels as [dash, gap, offset] - the two-length form is the only one
    /// GraphDashStyles and this writer produce.</summary>
    private static void WriteDash(Utf8JsonWriter writer, string name, DashStyle dash)
    {
        var (length, gap, offset) = dash.Describe();
        writer.WriteStartArray(name);
        writer.WriteNumberValue(length);
        writer.WriteNumberValue(gap);
        writer.WriteNumberValue(offset);
        writer.WriteEndArray();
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
        if (edge.SourceAttachment != EdgeAttachmentOverride.Inherit)
            writer.WriteString("sourceAttachment", edge.SourceAttachment.ToString());
        if (edge.TargetAttachment != EdgeAttachmentOverride.Inherit)
            writer.WriteString("targetAttachment", edge.TargetAttachment.ToString());
        writer.WriteString("routing", edge.Routing.ToString());
        if (edge.Label is { } label)
            writer.WriteString("label", label);
        writer.WriteBoolean("labelBackground", edge.LabelBackground);
        if (edge.LabelEditable)
            writer.WriteBoolean("labelEditable", true);
        writer.WriteString("markerStart", edge.MarkerStart.ToString());
        writer.WriteString("markerEnd", edge.MarkerEnd.ToString());
        writer.WriteNumber("strokeWidth", edge.StrokeWidth);
        if (edge.Stroke is { } stroke)
            writer.WriteString("stroke", ToHex(stroke));
        if (edge.Dash != GraphDash.Solid)
            writer.WriteString("dash", edge.Dash.ToString());
        if (edge.CustomDash is { } customDash)
            WriteDash(writer, "customDash", customDash);
        if (edge.CornerRadius != 5f)
            writer.WriteNumber("cornerRadius", edge.CornerRadius);
        if (edge.Waypoints.Count > 0)
        {
            writer.WriteStartArray("waypoints");
            foreach (var point in edge.Waypoints)
            {
                writer.WriteStartObject();
                writer.WriteNumber("x", point.X);
                writer.WriteNumber("y", point.Y);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
        }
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
        List<GraphAnnotation> annotations;
        GraphViewport? viewport;

        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new ArgumentException("The graph document must be a JSON object.", nameof(json));

            int version = ReadVersion(root);
            if (version > JsonSchemaVersion)
                throw new ArgumentException(
                    $"The graph document is schema version {version}; this build understands up to {JsonSchemaVersion}.",
                    nameof(json)
                );

            nodes = ReadNodes(root, version);
            edges = ReadEdges(root);
            annotations = ReadAnnotations(root);
            ValidateDocument(nodes, edges, annotations);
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
        // Materialisation can still throw — a registered factory, a measure, a NodeAdded handler —
        // and that is after the clear. Keep what was there and put it back, so the promise above
        // holds for the whole load and not only for the parse.
        var previousNodes = Nodes.ToList();
        var previousEdges = Edges.ToList();
        var previousAnnotations = Annotations.ToList();
        BeginSelectionBatch();
        try
        {
            try
            {
                Replace(nodes, edges, annotations);
            }
            catch (Exception loadFailure)
            {
                // The restore runs the same factories and handlers the load did, so it can fail
                // the same way; then the caller must hear both, because the canvas is now neither.
                try
                {
                    Replace(previousNodes, previousEdges, previousAnnotations);
                }
                catch (Exception restoreFailure)
                {
                    throw new AggregateException(
                        "Loading the graph document failed, and restoring the previous contents also failed.",
                        loadFailure,
                        restoreFailure
                    );
                }
                throw;
            }
        }
        finally
        {
            EndSelectionBatch();
        }

        void Replace(List<GraphNode> newNodes, List<GraphEdge> newEdges, List<GraphAnnotation> newAnnotations)
        {
            Edges.Clear();
            Nodes.Clear();
            Annotations.Clear();
            foreach (var node in newNodes)
                Nodes.Add(node);
            foreach (var edge in newEdges)
                Edges.Add(edge);
            foreach (var annotation in newAnnotations)
                Annotations.Add(annotation);
        }

        if (viewport is { } restored)
            SetViewport(restored);
    }

    private static List<GraphNode> ReadNodes(JsonElement root, int version)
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
                // Set on the DETACHED node, in the initializer: a parent legitimately appears later
                // in the array than its child, and the setter's cycle guard only runs once a node is
                // in a graph. Setting it here is what makes document order irrelevant.
                ParentId = OptionalString(element, "parentId"),
                Label = OptionalString(element, "label"),
                Width = OptionalSingle(element, "width"),
                Height = OptionalSingle(element, "height"),
                Visible = OptionalBoolean(element, "visible") ?? true,
                Draggable = OptionalBoolean(element, "draggable") ?? true,
                Selectable = OptionalBoolean(element, "selectable") ?? true,
                Connectable = OptionalBoolean(element, "connectable") ?? true,
                Deletable = OptionalBoolean(element, "deletable") ?? true,
                Resizable = OptionalBoolean(element, "resizable") ?? false,
                ShowBackground = OptionalBoolean(element, "showBackground") ?? true,
                MinWidth = OptionalSingle(element, "minWidth") ?? 20f,
                MinHeight = OptionalSingle(element, "minHeight") ?? 20f,
                ZIndex = OptionalInt32(element, "zIndex") ?? 0,
                LabelEditable = OptionalBoolean(element, "labelEditable") ?? false,
            };
            node.SetPosition(OptionalSingle(element, "x") ?? 0f, OptionalSingle(element, "y") ?? 0f);

            // Populated before the node joins the graph: the registry only supplies its default
            // handles to a node that has none, so adding them afterwards would leave the node
            // carrying both sets.
            if (element.TryGetProperty("handles", out var handles) && handles.ValueKind == JsonValueKind.Array)
                foreach (var handleElement in handles.EnumerateArray())
                    node.Handles.Add(ReadHandle(handleElement));

            node.Shape = OptionalString(element, "shape") is { } shapeName ? ParseEnum(shapeName, GraphShape.Rectangle) : null;
            node.EdgeAttachment = ParseEnum(OptionalString(element, "edgeAttachment"), EdgeAttachment.Fixed);
            node.Chrome = OptionalString(element, "chrome") is { } chromeName ? ParseEnum(chromeName, NodeChrome.Box) : null;
            node.Padding = OptionalSingle(element, "padding");
            node.MinSize = ReadMinSize(element);
            node.LabelInFootprint = OptionalBoolean(element, "labelInFootprint");
            if (element.TryGetProperty("style", out var style) && style.ValueKind == JsonValueKind.Object)
                ReadStyle(style, node.Style, version);

            // Outside ReadStyle on purpose: a version-3 document meant Inside whenever it said
            // nothing, INCLUDING when it carried no style object at all — the case ReadStyle never
            // sees. Pinning it here is what keeps an old document meaning what it meant.
            if (version <= 3 && node.Style.LabelPlacement is null)
                node.Style.LabelPlacement = LabelPlacement.Inside;
            if (element.TryGetProperty("shapeData", out var data) && data.ValueKind == JsonValueKind.Object)
                node.ShapeData = ReadShapeData(data);

            nodes.Add(node);
        }

        return nodes;
    }

    private static void ReadStyle(JsonElement element, GraphNodeStyle style, int version)
    {
        style.Fill = ParseColor(OptionalString(element, "fill"));
        style.Stroke = ParseColor(OptionalString(element, "stroke"));
        style.StrokeWidth = OptionalSingle(element, "strokeWidth");
        style.Dash = ParseEnum(OptionalString(element, "dash"), GraphDash.Solid);
        style.CustomDash = ReadDash(element, "customDash");
        style.CornerRadius = OptionalSingle(element, "cornerRadius");
        style.TextColor = ParseColor(OptionalString(element, "textColor"));
        style.FontSize = OptionalSingle(element, "fontSize");
        style.LabelPlacement =
            OptionalString(element, "labelPlacement") is { } placementName ? ParseEnum(placementName, LabelPlacement.Inside)
            : version <= 3 ? LabelPlacement.Inside
            : null;
    }

    private static GraphShapeData ReadShapeData(JsonElement element)
    {
        var data = new GraphShapeData
        {
            Stereotype = OptionalString(element, "stereotype"),
            EventIcon = ParseEnum(OptionalString(element, "eventIcon"), BpmnEventIcon.None),
            TaskMarker = ParseEnum(OptionalString(element, "taskMarker"), BpmnTaskMarker.None),
        };

        if (element.TryGetProperty("compartments", out var compartments) && compartments.ValueKind == JsonValueKind.Array)
            data.Compartments = compartments
                .EnumerateArray()
                .Select(c => (IReadOnlyList<string>)c.EnumerateArray().Select(l => l.GetString() ?? "").ToArray())
                .ToArray();

        return data;
    }

    /// <summary>
    /// The document's schema version. Absent means this build's own — a document written before the
    /// key existed is current by definition — but a version that is present and not a whole number
    /// is refused by name rather than through the generic shape error, because it decides how every
    /// other key in the document is interpreted.
    /// </summary>
    private static int ReadVersion(JsonElement root)
    {
        if (!TryReadOptional(root, "version", JsonValueKind.Number, out var value))
            return JsonSchemaVersion;

        return value.TryGetInt32(out int version) ? version : throw new ArgumentException("'version' is not a 32-bit integer.");
    }

    /// <summary>
    /// A dash pattern travels as <c>[length, gap]</c> or <c>[length, gap, offset]</c>. Absent or null
    /// means the edge has no custom dash; anything else present is refused rather than dropped. The
    /// difference matters: dropping it loads an edge that silently lacks the pattern its document
    /// asked for, which is the same quiet corruption <see cref="TryReadOptional"/> refuses a
    /// wrong-kind value for everywhere else in this file.
    /// </summary>
    private static DashStyle? ReadDash(JsonElement element, string name)
    {
        if (!TryReadOptional(element, name, JsonValueKind.Array, out var array))
            return null;

        // Two entries is the floor, not a preference: a dash with no gap is a solid line, and a gap
        // with no length is nothing at all.
        if (array.GetArrayLength() < 2)
            throw new ArgumentException($"'{name}' needs at least a length and a gap.");

        float length = DashNumber(array, 0, name);
        float gap = DashNumber(array, 1, name);
        float offset = array.GetArrayLength() > 2 ? DashNumber(array, 2, name) : 0f;
        return DashStyle.Dash(length, gap, offset);
    }

    /// <summary>One element of a dash array, named by its index so a refusal says which entry was wrong.</summary>
    private static float DashNumber(JsonElement array, int index, string name)
    {
        var value = array[index];
        return value.ValueKind == JsonValueKind.Number && value.TryGetSingle(out float number)
            ? number
            : throw new ArgumentException($"'{name}[{index}]' is not a number.");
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

    private static void WriteAnnotation(Utf8JsonWriter writer, GraphAnnotation annotation)
    {
        writer.WriteStartObject();
        writer.WriteString("id", annotation.Id);
        if (annotation.Text is { } text)
            writer.WriteString("text", text);
        writer.WriteNumber("x", annotation.X);
        writer.WriteNumber("y", annotation.Y);
        writer.WriteNumber("width", annotation.Width);
        writer.WriteNumber("height", annotation.Height);
        if (annotation.Fill is { } fill)
            writer.WriteString("fill", ToHex(fill));
        if (annotation.Stroke is { } stroke)
            writer.WriteString("stroke", ToHex(stroke));
        // Styling knobs. The nullable ones are written only when set, so a document that never
        // touched them stays as short as it was and an unset property keeps meaning "take the
        // theme's" rather than becoming a hard-coded copy of today's theme.
        if (annotation.TextColor is { } textColor)
            writer.WriteString("textColor", ToHex(textColor));
        if (annotation.FontFamily is { } fontFamily)
            writer.WriteString("fontFamily", fontFamily);
        if (annotation.FontSize is { } fontSize)
            writer.WriteNumber("fontSize", fontSize);
        if (annotation.CornerRadius is { } cornerRadius)
            writer.WriteNumber("cornerRadius", cornerRadius);
        if (annotation.Bold)
            writer.WriteBoolean("bold", true);
        if (annotation.Italic)
            writer.WriteBoolean("italic", true);
        if (annotation.TextHAlign != 0)
            writer.WriteNumber("textHAlign", annotation.TextHAlign);
        if (annotation.TextVAlign != 0)
            writer.WriteNumber("textVAlign", annotation.TextVAlign);
        writer.WriteNumber("borderWidth", annotation.BorderWidth);
        writer.WriteBoolean("filled", annotation.Filled);
        writer.WriteBoolean("bordered", annotation.Bordered);
        writer.WriteBoolean("visible", annotation.Visible);
        writer.WriteBoolean("selectable", annotation.Selectable);
        writer.WriteBoolean("deletable", annotation.Deletable);
        writer.WriteBoolean("movable", annotation.Movable);
        writer.WriteBoolean("resizable", annotation.Resizable);
        writer.WriteEndObject();
    }

    private static List<GraphAnnotation> ReadAnnotations(JsonElement root)
    {
        var annotations = new List<GraphAnnotation>();
        if (!root.TryGetProperty("annotations", out var array) || array.ValueKind != JsonValueKind.Array)
            return annotations;

        foreach (var element in array.EnumerateArray())
            annotations.Add(
                new GraphAnnotation
                {
                    Id = RequiredString(element, "id"),
                    Text = OptionalString(element, "text"),
                    X = OptionalSingle(element, "x") ?? 0f,
                    Y = OptionalSingle(element, "y") ?? 0f,
                    Width = OptionalSingle(element, "width") ?? 200f,
                    Height = OptionalSingle(element, "height") ?? 120f,
                    Fill = ParseColor(OptionalString(element, "fill")),
                    Stroke = ParseColor(OptionalString(element, "stroke")),
                    TextColor = ParseColor(OptionalString(element, "textColor")),
                    FontFamily = OptionalString(element, "fontFamily"),
                    FontSize = OptionalSingle(element, "fontSize"),
                    CornerRadius = OptionalSingle(element, "cornerRadius"),
                    Bold = OptionalBoolean(element, "bold") ?? false,
                    Italic = OptionalBoolean(element, "italic") ?? false,
                    TextHAlign = (int)(OptionalSingle(element, "textHAlign") ?? 0f),
                    TextVAlign = (int)(OptionalSingle(element, "textVAlign") ?? 0f),
                    BorderWidth = OptionalSingle(element, "borderWidth") ?? 1f,
                    Filled = OptionalBoolean(element, "filled") ?? true,
                    Bordered = OptionalBoolean(element, "bordered") ?? true,
                    Visible = OptionalBoolean(element, "visible") ?? true,
                    Selectable = OptionalBoolean(element, "selectable") ?? true,
                    Deletable = OptionalBoolean(element, "deletable") ?? true,
                    Movable = OptionalBoolean(element, "movable") ?? true,
                    Resizable = OptionalBoolean(element, "resizable") ?? true,
                }
            );

        return annotations;
    }

    /// <summary>
    /// Refuse a document that the mutation block would choke on, BEFORE anything is mutated -
    /// <see cref="LoadJson"/> is all-or-nothing, and a failure once the nodes are added leaves the
    /// canvas half-replaced. Two ways that happens: an attachment chain that closes a loop, and a
    /// duplicate id, which the collections reject on insert. The annotations are added last, so a
    /// duplicate there would fail at the worst possible moment.
    /// <para/>
    /// Runs on the detached lists, so it resolves ids against the document rather than the graph.
    /// No param name is supplied: these are not the caller's parameters, and naming one would make
    /// the exception point at something the caller never passed.
    /// </summary>
    private static void ValidateDocument(List<GraphNode> nodes, List<GraphEdge> edges, List<GraphAnnotation> annotations)
    {
        RejectDuplicateIds(nodes.Select(n => n.Id), "node");
        RejectDuplicateIds(edges.Select(e => e.Id), "edge");
        RejectDuplicateIds(annotations.Select(a => a.Id), "annotation");

        var byId = new Dictionary<string, GraphNode>(nodes.Count);
        foreach (var node in nodes)
            byId[node.Id] = node;

        foreach (var node in nodes)
        {
            HashSet<string> visited = [node.Id];
            var current = node.ParentId is { } id ? byId.GetValueOrDefault(id) : null;
            while (current is not null)
            {
                if (!visited.Add(current.Id))
                    throw new ArgumentException($"The graph document attaches node '{node.Id}' in a cycle.");

                current = current.ParentId is { } next ? byId.GetValueOrDefault(next) : null;
            }
        }
    }

    private static void RejectDuplicateIds(IEnumerable<string> ids, string kind)
    {
        HashSet<string> seen = [];
        foreach (string id in ids)
            if (!seen.Add(id))
                throw new ArgumentException($"The graph document contains more than one {kind} with id '{id}'.");
    }

    private static List<GraphEdge> ReadEdges(JsonElement root)
    {
        var edges = new List<GraphEdge>();
        if (!root.TryGetProperty("edges", out var array) || array.ValueKind != JsonValueKind.Array)
            return edges;

        foreach (var element in array.EnumerateArray())
        {
            var edge = new GraphEdge
            {
                Id = RequiredString(element, "id"),
                SourceId = RequiredString(element, "source"),
                TargetId = RequiredString(element, "target"),
                SourceHandleId = OptionalString(element, "sourceHandle"),
                TargetHandleId = OptionalString(element, "targetHandle"),
                SourceAttachment = ParseEnum(OptionalString(element, "sourceAttachment"), EdgeAttachmentOverride.Inherit),
                TargetAttachment = ParseEnum(OptionalString(element, "targetAttachment"), EdgeAttachmentOverride.Inherit),
                Routing = ParseEnum(OptionalString(element, "routing"), GraphEdgeRouting.Bezier),
                Label = OptionalString(element, "label"),
                LabelBackground = OptionalBoolean(element, "labelBackground") ?? true,
                LabelEditable = OptionalBoolean(element, "labelEditable") ?? false,
                MarkerStart = ParseEnum(OptionalString(element, "markerStart"), GraphMarker.None),
                MarkerEnd = ParseEnum(OptionalString(element, "markerEnd"), GraphMarker.None),
                StrokeWidth = OptionalSingle(element, "strokeWidth") ?? 2f,
                Stroke = ParseColor(OptionalString(element, "stroke")),
                Deletable = OptionalBoolean(element, "deletable") ?? true,
                Reconnectable = OptionalBoolean(element, "reconnectable") ?? true,
                Animated = OptionalBoolean(element, "animated") ?? false,
                Dash = ParseEnum(OptionalString(element, "dash"), GraphDash.Solid),
                CustomDash = ReadDash(element, "customDash"),
                CornerRadius = OptionalSingle(element, "cornerRadius") ?? 5f,
            };

            // A detached edge's collection finds no owner and notifies nothing, which is right
            // before the edge joins a graph.
            if (element.TryGetProperty("waypoints", out var waypoints) && waypoints.ValueKind == JsonValueKind.Array)
                foreach (var point in waypoints.EnumerateArray())
                    edge.Waypoints.Add(new GraphPoint(OptionalSingle(point, "x") ?? 0f, OptionalSingle(point, "y") ?? 0f));

            edges.Add(edge);
        }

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

    /// <summary>A minimum travels as an object so the two axes cannot be confused with the resize
    /// floor's flat <c>minWidth</c>/<c>minHeight</c>, which are a different bound entirely.</summary>
    private static GraphSize? ReadMinSize(JsonElement element) =>
        TryReadOptional(element, "minSize", JsonValueKind.Object, out var value)
            ? new GraphSize(OptionalSingle(value, "width") ?? 0f, OptionalSingle(value, "height") ?? 0f)
            : null;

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

    /// <summary>
    /// A fractional or out-of-range value is still a valid JSON <see cref="JsonValueKind.Number"/>,
    /// so the kind check above lets it through; only <see cref="JsonElement.TryGetInt32"/> can tell
    /// it isn't a 32-bit integer, and only checking it here keeps the message naming the key instead
    /// of falling through to the generic "unexpected shape" refusal.
    /// </summary>
    private static int? OptionalInt32(JsonElement element, string name)
    {
        if (!TryReadOptional(element, name, JsonValueKind.Number, out var value))
            return null;

        return value.TryGetInt32(out int result) ? result : throw new ArgumentException($"'{name}' is not a 32-bit integer.");
    }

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
