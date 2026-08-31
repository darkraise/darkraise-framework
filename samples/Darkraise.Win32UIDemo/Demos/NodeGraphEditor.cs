namespace Darkraise.Win32UIDemo.Demos;

using Darkraise.Mvvm;
using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Dialogs;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

/// <summary>
/// The NodeGraph page, built as an editor rather than a specimen: a palette to add nodes, an
/// inspector for whatever is selected, a context menu on the canvas, and JSON round-tripping to
/// disk. It fills the whole page area instead of sitting inside the scrolling <c>Page</c> helper —
/// a canvas that can pan and zoom wants every pixel, and nesting one inside a scroll region leaves
/// the user with two competing ways to move the same content.
/// </summary>
internal static class NodeGraphEditor
{
    // The node types the demo graph registers. "task" is its own custom template; the other three
    // are the registry's built-ins.
    private static readonly (string Type, string Label)[] PaletteTypes =
    [
        ("default", "Step"),
        ("input", "Input"),
        ("output", "Output"),
        ("task", "Task"),
    ];

    private const string JsonFilter = "JSON files (*.json)|*.json|All files (*.*)|*.*";

    public static Control Build()
    {
        var graph = NodeGraphDemos.BuildGraph();
        var nodeToolbar = NodeGraphDemos.BuildNodeToolbar(graph);
        int sequence = 0;
        foreach (var existing in graph.Nodes)
            existing.LabelEditable = true;

        GraphNode AddNode(string type, GraphPoint at)
        {
            var node = new GraphNode
            {
                Id = $"{type}-{++sequence}",
                Type = type,
                Label = $"{PaletteTypes.First(p => p.Type == type).Label} {sequence}",
                X = at.X,
                Y = at.Y,
                Width = type == "task" ? 230f : 150f,
                Height = type == "task" ? 190f : 56f,
                Resizable = true,
                LabelEditable = true,
                Toolbar = nodeToolbar,
            };
            graph.Nodes.Add(node);
            graph.SelectNode(node);
            return node;
        }

        // Drop a palette-added node into the middle of what the user is currently looking at, not
        // at the graph origin, which may be nowhere near the viewport after panning.
        GraphPoint ViewportCentre() => graph.ScreenToGraph(graph.Width / 2f, graph.Height / 2f);

        var inspector = new Inspector(graph);
        var palette = BuildPalette(AddNode, ViewportCentre);
        Action refreshZoom = () => { };
        Action showJson = () => { };
        var toolbar = BuildToolbar(graph, inspector, () => showJson(), r => refreshZoom = r);
        showJson = BuildJsonPanel(graph, inspector, () => refreshZoom(), graph);

        graph.SelectionChanged += (_, _) => inspector.Refresh();

        // Double-click means "edit this": select the node and put the caret in its name field,
        // which is where a rename actually happens.
        graph.NodeActivated += (_, e) =>
        {
            graph.SelectNode(e.Node);
            inspector.FocusName();
        };

        graph.Options.Interaction.CanvasContextMenu = context => BuildContextMenu(graph, context, AddNode, inspector);

        // Draw mode reports a rectangle; the editor turns it into a note and selects it so the
        // corner handles show straight away.
        int notes = 0;
        graph.AnnotationDrawn += (_, e) =>
        {
            var note = new GraphAnnotation
            {
                Id = $"note-{++notes}",
                Text = $"Note {notes}",
                X = e.Bounds.X,
                Y = e.Bounds.Y,
                Width = e.Bounds.Width,
                Height = e.Bounds.Height,
            };
            graph.Annotations.Add(note);
            graph.SelectAnnotation(note);
        };

        var canvasArea = View.DockPanel()
            .Dock(palette, DockPosition.Left)
            .Dock(inspector.View, DockPosition.Right)
            .Fill(graph)
            .Build();

        return View.DockPanel().Dock(toolbar, DockPosition.Top).Fill(canvasArea).Build();
    }

    private static Control BuildPalette(Func<string, GraphPoint, GraphNode> addNode, Func<GraphPoint> centre)
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Xs };
        stack.Add(new Label { Text = "Add node", FontWeight = 600 });

        foreach (var (type, label) in PaletteTypes)
        {
            string captured = type;
            var button = new Button
            {
                Text = label,
                Icon = IconKind.Plus,
                Variant = ButtonVariant.Outline,
                Width = 150,
            };
            button.Click += () => addNode(captured, centre());
            stack.Add(button);
        }

        stack.Add(new Divider());
        stack.Add(
            new Label
            {
                Text = "Right-click the canvas to add a node where you release. Double-click a node to rename it.",
                TextColor = ThemeColor.Muted,
                Wrap = true,
                Width = 150,
            }
        );

        var card = new Card { Width = 182 };
        card.Add(stack);
        return card;
    }

    private static Control BuildToolbar(NodeGraph graph, Inspector inspector, Action showJson, Action<Action> publishRefresh)
    {
        var zoomStatus = new Label { Text = NodeGraphDemos.FormatZoom(graph.Viewport.Zoom), TextColor = ThemeColor.Muted };
        void RefreshZoom() => zoomStatus.Text = NodeGraphDemos.FormatZoom(graph.Viewport.Zoom);

        Button IconButton(IconKind icon, string tooltip, Action onClick)
        {
            var button = new Button
            {
                Icon = icon,
                Variant = ButtonVariant.Outline,
                Width = 36,
                Height = 32,
            };
            button.Click += () => onClick();
            View.Tooltip(button, tooltip);
            return button;
        }

        var zoomIn = IconButton(
            IconKind.ZoomIn,
            "Zoom in",
            () =>
            {
                graph.ZoomIn();
                RefreshZoom();
            }
        );
        var zoomOut = IconButton(
            IconKind.ZoomOut,
            "Zoom out",
            () =>
            {
                graph.ZoomOut();
                RefreshZoom();
            }
        );
        var fit = IconButton(
            IconKind.Maximize,
            "Fit view",
            () =>
            {
                graph.FitView();
                RefreshZoom();
            }
        );

        // Assigning a preset replaces the whole options instance, so every control below has to be
        // rewritten from the new values afterwards. Writing a control's value raises its own change
        // event, which would write straight back into the options we are mid-way through reading —
        // so the resync suppresses the echo rather than relying on the values happening to agree.
        bool syncing = false;

        var snap = new CheckBox { Text = "Snap to grid" };
        snap.CheckedChanged += on =>
        {
            if (!syncing)
                graph.Options.Viewport.SnapToGrid = on;
        };

        var guides = new CheckBox { Text = "Guides", IsChecked = true };
        guides.CheckedChanged += on =>
        {
            if (!syncing)
                graph.Options.Interaction.AlignmentGuides = on;
        };

        var spread = new CheckBox { Text = "Spread steps" };
        spread.CheckedChanged += on =>
        {
            if (!syncing)
                graph.Options.Edges.SpreadStepEdges = on;
        };

        var ports = new CheckBox
        {
            Text = "Ports always",
            IsChecked = graph.Options.Nodes.HandleVisibility == GraphHandleVisibility.Always,
        };
        ports.CheckedChanged += on =>
        {
            if (!syncing)
                graph.Options.Nodes.HandleVisibility = on ? GraphHandleVisibility.Always : GraphHandleVisibility.OnHover;
        };

        var dragMode = new SegmentedControl { SizeVariant = FontSize.Sm };
        dragMode.AddItem("Select", IconKind.BoxSelect, "Drag selects; Space, middle or right drag pans");
        dragMode.AddItem("Pan", IconKind.Hand, "Drag pans; Shift drag selects");
        dragMode.SelectedIndex = 0;
        dragMode.SelectionChanged += index =>
        {
            if (!syncing)
                graph.Options.Interaction.CanvasDragMode = index == 1 ? CanvasDragMode.Pan : CanvasDragMode.Marquee;
        };

        var connect = new SegmentedControl { SizeVariant = FontSize.Sm };
        connect.AddItem("Ports", IconKind.Circle, "Drag from one of a node's fixed ports");
        connect.AddItem("Centre", IconKind.CircleDot, "Drag from a disc at the node's centre; the body still moves it");
        connect.AddItem("Outline", IconKind.CircleDashed, "Drag from a band just inside the outline; the body still moves it");
        connect.SelectionChanged += index =>
        {
            if (!syncing)
                graph.Options.Interaction.ConnectMode = (GraphConnectMode)Math.Max(index, 0);
        };

        var chrome = new CheckBox { Text = "Card" };
        View.Tooltip(chrome, "Give each node a card: a surface, a border, and the theme's padding around its content");
        chrome.CheckedChanged += on =>
        {
            if (!syncing)
                graph.Options.Nodes.Chrome = on ? NodeChrome.Box : NodeChrome.None;
        };

        var placement = new SegmentedControl { SizeVariant = FontSize.Sm };
        placement.AddItem("Inside", null, "The name sits inside the node's box");
        placement.AddItem("Below", null, "The name sits under the box, painted by the graph");
        placement.AddItem("Above", null, "The name sits over the box, painted by the graph");
        placement.SelectionChanged += index =>
        {
            if (!syncing)
                graph.Options.Nodes.LabelPlacement = (LabelPlacement)Math.Max(index, 0);
        };

        var inFootprint = new CheckBox { Text = "In footprint" };
        View.Tooltip(inFootprint, "Reserve an outside caption inside the node's box, so layout and routing see it");
        inFootprint.CheckedChanged += on =>
        {
            if (!syncing)
                graph.Options.Nodes.LabelInFootprint = on;
        };

        void SyncFromOptions()
        {
            var options = graph.Options;
            syncing = true;
            snap.IsChecked = options.Viewport.SnapToGrid;
            guides.IsChecked = options.Interaction.AlignmentGuides;
            spread.IsChecked = options.Edges.SpreadStepEdges;
            ports.IsChecked = options.Nodes.HandleVisibility == GraphHandleVisibility.Always;
            dragMode.SelectedIndex = options.Interaction.CanvasDragMode == CanvasDragMode.Pan ? 1 : 0;
            connect.SelectedIndex = (int)options.Interaction.ConnectMode;
            chrome.IsChecked = options.Nodes.Chrome == NodeChrome.Box;
            placement.SelectedIndex = (int)options.Nodes.LabelPlacement;
            inFootprint.IsChecked = options.Nodes.LabelInFootprint;
            syncing = false;

            // Centre-connect hides a node's ports at rest — they are no longer press targets, so the
            // host stops painting an affordance that would do nothing. Leaving the toggle live would
            // offer a control that changes nothing the user can see.
            ports.Enabled = options.Interaction.ConnectMode != GraphConnectMode.Center;
        }

        var preset = new SegmentedControl { SizeVariant = FontSize.Sm };
        preset.AddItem("Default", null, "The framework's own defaults");
        preset.AddItem("n8n", null, "Fixed ports, bezier links, the name beneath an icon-sized box");
        preset.AddItem("draw.io", null, "Connect from the outline, right-angle links, alignment guides");
        preset.AddItem("UML", null, "As draw.io on a coarser grid, without the guides");
        preset.AddItem("Script", null, "Connect from the card centre, no grid");
        preset.SelectedIndex = 0;
        preset.SelectionChanged += index =>
        {
            var previous = graph.Options;
            var next = index switch
            {
                1 => GraphOptions.N8n(),
                2 => GraphOptions.DrawIo(),
                3 => GraphOptions.Uml(),
                4 => GraphOptions.RScript(),
                _ => new GraphOptions(),
            };

            // A preset is a whole instance, so assigning one drops everything this page set for
            // itself — its dotted backdrop, its minimap and zoom cluster, its fit-on-load, and the
            // context menu that is the only way to add a node where you right-click. A preset
            // decides what kind of diagram tool the canvas is; it has no opinion on the furniture
            // the page hangs off it, so that is carried across rather than reset. Read from the
            // live instance, not a snapshot taken at construction: the context menu is attached
            // after this toolbar is built, and a snapshot would carry a null over the top of it.
            next.Chrome.Background = previous.Chrome.Background;
            next.Chrome.BackgroundGap = previous.Chrome.BackgroundGap;
            next.Chrome.ShowMinimap = previous.Chrome.ShowMinimap;
            next.Chrome.ShowZoomControls = previous.Chrome.ShowZoomControls;
            next.Chrome.MinimapPosition = previous.Chrome.MinimapPosition;
            next.Chrome.ZoomControlsPosition = previous.Chrome.ZoomControlsPosition;
            next.Viewport.FitViewOnLoad = previous.Viewport.FitViewOnLoad;
            next.Interaction.CanvasContextMenu = previous.Interaction.CanvasContextMenu;
            next.Interaction.IsValidConnection = previous.Interaction.IsValidConnection;

            graph.Options = next;
            SyncFromOptions();
        };

        // Once up front, so the controls state what the graph actually carries rather than whatever
        // each of them happened to be constructed with.
        SyncFromOptions();

        var note = IconButton(IconKind.StickyNote, "Draw a note (click or drag on the canvas)", graph.BeginDrawAnnotation);
        var toFront = IconButton(IconKind.ChevronsUp, "Bring to front", graph.BringToFront);
        var forward = IconButton(IconKind.ChevronUp, "Bring forward", graph.BringForward);
        var backward = IconButton(IconKind.ChevronDown, "Send backward", graph.SendBackward);
        var toBack = IconButton(IconKind.ChevronsDown, "Send to back", graph.SendToBack);

        var import = new Button { Text = "Import", Icon = IconKind.FolderOpen };
        publishRefresh(RefreshZoom);
        import.Click += () => Import(graph, inspector, RefreshZoom);

        var export = new Button { Text = "Export", Icon = IconKind.Save };
        export.Click += () => Export(graph);

        var json = new Button
        {
            Text = "JSON",
            Icon = IconKind.Code,
            Variant = ButtonVariant.Outline,
        };
        json.Click += () => showJson();

        var row = new LPC.Inline { Gap = LPC.StackGap.Sm, Align = StackAlign.Center };
        row.Add(
            new Label
            {
                Text = "NodeGraph",
                FontSizeKind = FontSize.Lg,
                FontWeight = 700,
            }
        );
        row.Add(new Divider { Orientation = Orientation.Vertical });
        row.Add(zoomIn);
        row.Add(zoomOut);
        row.Add(fit);
        row.Add(snap);
        row.Add(guides);
        row.Add(ports);
        row.Add(spread);
        row.Add(zoomStatus);
        row.Add(new Divider { Orientation = Orientation.Vertical });
        row.Add(import);
        row.Add(export);
        row.Add(json);

        // A second row for the interaction tools: one row no longer fits the header at the
        // widths the demo shell leaves for the page.
        var tools = new LPC.Inline { Gap = LPC.StackGap.Sm, Align = StackAlign.Center };
        tools.Add(dragMode);
        tools.Add(note);
        tools.Add(new Divider { Orientation = Orientation.Vertical });
        tools.Add(toFront);
        tools.Add(forward);
        tools.Add(backward);
        tools.Add(toBack);

        // A third row for the configuration surface: a preset assigns a whole GraphOptions, and the
        // individual controls beside it refine whatever the preset left. Kept apart from the tools
        // row because these change what kind of diagram tool the canvas is, not what the pointer does.
        // Two rows, not one, for the same reason the tools split off above: the demo shell leaves
        // roughly 880 units for this header, and preset + connect + name + the two node toggles run
        // past 1,100. An Inline does not wrap — it clips — so the split has to be made by hand.
        var config = new LPC.Inline { Gap = LPC.StackGap.Sm, Align = StackAlign.Center };
        config.Add(new Label { Text = "Preset", FontSizeKind = FontSize.Sm });
        config.Add(preset);
        config.Add(new Divider { Orientation = Orientation.Vertical });
        config.Add(chrome);
        config.Add(inFootprint);

        var nodeConfig = new LPC.Inline { Gap = LPC.StackGap.Sm, Align = StackAlign.Center };
        nodeConfig.Add(new Label { Text = "Connect", FontSizeKind = FontSize.Sm });
        nodeConfig.Add(connect);
        nodeConfig.Add(new Divider { Orientation = Orientation.Vertical });
        nodeConfig.Add(new Label { Text = "Name", FontSizeKind = FontSize.Sm });
        nodeConfig.Add(placement);

        var rows = new LPC.Stack { Gap = LPC.StackGap.Xs };
        rows.Add(row);
        rows.Add(tools);
        rows.Add(config);
        rows.Add(nodeConfig);

        var box = new LPC.Box { Spacing = LPC.Box.BoxPadding.Sm };
        box.Add(rows);
        return box;
    }

    private static ContextMenu? BuildContextMenu(
        NodeGraph graph,
        GraphContextEventArgs context,
        Func<string, GraphPoint, GraphNode> addNode,
        Inspector inspector
    )
    {
        var menu = new ContextMenu();

        if (context.Node is { } node)
        {
            menu.Items.Add(
                new MenuItem
                {
                    Text = "Rename",
                    Icon = IconKind.PenLine,
                    Command = new RelayCommand(() =>
                    {
                        graph.SelectNode(node);
                        inspector.FocusName();
                    }),
                }
            );
            menu.Items.Add(
                new MenuItem
                {
                    Text = "Duplicate",
                    Icon = IconKind.Copy,
                    Command = new RelayCommand(() =>
                    {
                        var copy = addNode(node.Type, new GraphPoint(node.X + 40f, node.Y + 40f));
                        copy.Label = $"{node.Label} copy";
                    }),
                }
            );
            menu.Items.Add(MenuItem.Separator());
            menu.Items.Add(
                new MenuItem
                {
                    Text = "Delete",
                    Icon = IconKind.Trash2,
                    Variant = SemanticVariant.Destructive,
                    Command = new RelayCommand(() => graph.Nodes.Remove(node)),
                }
            );
            return menu;
        }

        if (context.Edge is { } edge)
        {
            menu.Items.Add(
                new MenuItem
                {
                    Text = "Delete edge",
                    Icon = IconKind.Trash2,
                    Variant = SemanticVariant.Destructive,
                    Command = new RelayCommand(() => graph.Edges.Remove(edge)),
                }
            );
            return menu;
        }

        // Blank canvas: the point the user clicked is the point the node lands on, which is the
        // whole reason ContextRequested reports in graph space.
        foreach (var (type, label) in PaletteTypes)
        {
            string capturedType = type;
            var position = context.Position;
            menu.Items.Add(
                new MenuItem
                {
                    Text = $"Add {label}",
                    Icon = IconKind.Plus,
                    Command = new RelayCommand(() => addNode(capturedType, position)),
                }
            );
        }

        return menu;
    }

    private static void Import(NodeGraph graph, Inspector inspector, Action refreshZoom)
    {
        string? path = ThemedDialogs.OpenFile("Import graph", JsonFilter);
        if (path is null)
            return;

        Apply(graph, inspector, refreshZoom, () => File.ReadAllText(path));
    }

    private static void Export(NodeGraph graph)
    {
        string? path = ThemedDialogs.SaveFile("Export graph", JsonFilter, defaultName: "graph.json");
        if (path is null)
            return;

        try
        {
            File.WriteAllText(path, graph.ToJson(indented: true));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ThemedDialogs.Error(ex.Message, "Export failed");
        }
    }

    /// <summary>
    /// The document itself, on screen and editable — the point of a demo is that the format is
    /// visible, not merely round-trippable. Applying goes through the same LoadJson the file import
    /// uses, so a hand-edited document is validated exactly as a loaded one is.
    /// <para/>
    /// The dialog is attached to the window rather than to the page, because a modal paints over
    /// the whole window and docking it into the editor's own layout would give it a slot in it.
    /// </summary>
    private static Action BuildJsonPanel(NodeGraph graph, Inspector inspector, Action refreshZoom, Control anchor)
    {
        var editor = new CodeDisplay
        {
            Language = CodeLanguage.Json,
            ReadOnly = false,
            Width = 640,
            Height = 420,
        };

        var dialog = new ModalDialog { Title = "Graph JSON", TitleIcon = IconKind.Code };
        var content = new LPC.Stack { Gap = LPC.StackGap.Sm };
        content.Add(new Label { Text = "Edit the document and apply it, or copy it elsewhere.", TextColor = ThemeColor.Muted });
        content.Add(editor);
        dialog.Content = content;

        var cancel = new Button { Text = "Close", Variant = ButtonVariant.Outline };
        cancel.Click += () => dialog.IsOpen = false;
        var apply = new Button { Text = "Apply", Variant = ButtonVariant.Primary };
        apply.Click += () =>
        {
            if (Apply(graph, inspector, refreshZoom, () => editor.Code))
                dialog.IsOpen = false;
        };

        var footer = new LPC.Inline { Gap = LPC.StackGap.Sm, Justify = StackJustify.End };
        footer.Add(cancel);
        footer.Add(apply);
        dialog.Footer = footer;

        bool attached = false;
        return () =>
        {
            if (!attached)
            {
                for (Control? cursor = anchor; cursor is not null; cursor = cursor.Parent)
                    if (cursor is Window window)
                    {
                        window.Add(dialog);
                        attached = true;
                        break;
                    }

                if (!attached)
                    return;
            }

            editor.Code = graph.ToJson(indented: true);
            dialog.IsOpen = true;
        };
    }

    /// <summary>
    /// One place where a document becomes the graph, so the file and the panel report failures the
    /// same way. LoadJson leaves the canvas untouched when it throws, so there is nothing to undo.
    /// </summary>
    private static bool Apply(NodeGraph graph, Inspector inspector, Action refreshZoom, Func<string> read)
    {
        try
        {
            graph.LoadJson(read());
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            ThemedDialogs.Error(ex.Message, "That document could not be loaded");
            return false;
        }

        inspector.Refresh();
        refreshZoom();
        return true;
    }

    /// <summary>
    /// Properties of whatever is selected. Writes flow straight into the model, and the model's own
    /// change notifications repaint the canvas — the inspector never touches the canvas itself.
    /// </summary>
    private sealed class Inspector
    {
        private readonly NodeGraph _graph;
        private readonly TextBox _name = new() { Placeholder = "Name", Width = 200 };
        private readonly TextBox _x = new() { Placeholder = "X", Width = 94 };
        private readonly TextBox _y = new() { Placeholder = "Y", Width = 94 };
        private readonly TextBox _width = new() { Placeholder = "Width", Width = 94 };
        private readonly TextBox _height = new() { Placeholder = "Height", Width = 94 };
        private readonly TextBox _zIndex = new() { Placeholder = "Z-order", Width = 94 };
        private readonly CheckBox _resizable = new() { Text = "Resizable" };
        private readonly CheckBox _draggable = new() { Text = "Draggable" };
        private readonly CheckBox _labelEditable = new() { Text = "Label editable" };
        private readonly CheckBox _showBackground = new() { Text = "Background", IsChecked = true };
        private readonly ComboBox _shape = new() { Width = 200 };
        private readonly TextBox _fill = new() { Placeholder = "#RRGGBB or empty", Width = 94 };
        private readonly TextBox _stroke = new() { Placeholder = "#RRGGBB or empty", Width = 94 };
        private readonly TextBox _strokeWidth = new() { Placeholder = "Stroke", Width = 94 };
        private readonly TextBox _cornerRadius = new() { Placeholder = "Radius", Width = 94 };
        private readonly ComboBox _labelPlacement = new() { Width = 200 };
        private readonly ComboBox _dash = new() { Width = 200 };
        private readonly TextBox _dashPattern = new() { Placeholder = "dash,gap", Width = 94 };
        private readonly TextBox _edgeCorner = new() { Placeholder = "Corner", Width = 94 };
        private readonly TextBox _edgeStroke = new() { Placeholder = "Stroke", Width = 94 };
        private readonly ComboBox _markerStart = new() { Width = 94 };
        private readonly ComboBox _markerEnd = new() { Width = 94 };
        private readonly CheckBox _edgeLabelEditable = new() { Text = "Label editable" };
        private readonly ComboBox _sourcePort = new() { Width = 94 };
        private readonly ComboBox _targetPort = new() { Width = 94 };
        private readonly Label _lastEdit = new()
        {
            Text = "No inline edit yet - double-click a node or an edge label.",
            TextColor = ThemeColor.Muted,
            Wrap = true,
        };
        private readonly ComboBox _routing = new() { Width = 200 };
        private readonly Label _empty = new()
        {
            Text = "Select a node or an edge.",
            TextColor = ThemeColor.Muted,
            Wrap = true,
        };
        private readonly LPC.Stack _nodeFields = new() { Gap = LPC.StackGap.Xs };
        private readonly LPC.Stack _edgeFields = new() { Gap = LPC.StackGap.Xs };
        private readonly Label _heading = new() { Text = "Inspector", FontWeight = 600 };

        // Refresh writes the model's values into the controls, which raises their change events.
        // Without this the write-back would immediately re-apply what was just read, and rounding a
        // float through its own text would drift a node a fraction on every selection change.
        private bool _loading;

        public Inspector(NodeGraph graph)
        {
            _graph = graph;

            _name.TextChanged += text => Write(node => node.Label = text, edge => edge.Label = text);
            _x.TextChanged += text => WriteNode(node => node.SetPosition(Parse(text, node.X), node.Y));
            _y.TextChanged += text => WriteNode(node => node.SetPosition(node.X, Parse(text, node.Y)));
            _width.TextChanged += text => WriteNode(node => node.Width = Parse(text, (node.Width ?? node.MeasuredWidth)));
            _height.TextChanged += text => WriteNode(node => node.Height = Parse(text, (node.Height ?? node.MeasuredHeight)));
            _zIndex.TextChanged += text => WriteNode(node => node.ZIndex = int.TryParse(text, out int z) ? z : node.ZIndex);
            _resizable.CheckedChanged += on => WriteNode(node => node.Resizable = on);
            _draggable.CheckedChanged += on => WriteNode(node => node.Draggable = on);
            _labelEditable.CheckedChanged += on => WriteNode(node => node.LabelEditable = on);
            _showBackground.CheckedChanged += on => WriteNode(node => node.ShowBackground = on);

            // Index 0 is "(card)": the node's own template with no shape outline.
            _shape.Items.Add("(card)");
            _shape.Items.AddRange(Enum.GetNames<GraphShape>());
            _shape.SelectionChanged += index =>
                WriteNode(node => node.Shape = index <= 0 ? null : Enum.GetValues<GraphShape>()[index - 1]);
            _fill.TextChanged += text => WriteNode(node => node.Style.Fill = ParseHex(text));
            _stroke.TextChanged += text => WriteNode(node => node.Style.Stroke = ParseHex(text));
            _strokeWidth.TextChanged += text =>
                WriteNode(node => node.Style.StrokeWidth = float.TryParse(text, out float w) ? w : null);
            _cornerRadius.TextChanged += text =>
                WriteNode(node => node.Style.CornerRadius = float.TryParse(text, out float r) ? r : null);
            _labelPlacement.Items.AddRange(Enum.GetNames<LabelPlacement>());
            _labelPlacement.SelectionChanged += index =>
                WriteNode(node => node.Style.LabelPlacement = Enum.GetValues<LabelPlacement>()[Math.Max(index, 0)]);

            _dash.Items.AddRange(Enum.GetNames<GraphDash>());
            _dash.SelectionChanged += index => WriteEdge(edge => edge.Dash = Enum.GetValues<GraphDash>()[Math.Max(index, 0)]);
            _dashPattern.TextChanged += text =>
                WriteEdge(edge =>
                {
                    var parts = text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    edge.CustomDash =
                        parts.Length == 2 && float.TryParse(parts[0], out float d) && float.TryParse(parts[1], out float g)
                            ? DashStyle.Dash(d, g)
                            : null;
                });
            _edgeCorner.TextChanged += text => WriteEdge(edge => edge.CornerRadius = Parse(text, edge.CornerRadius));
            _edgeStroke.TextChanged += text => WriteEdge(edge => edge.StrokeWidth = Parse(text, edge.StrokeWidth));
            _markerStart.Items.AddRange(Enum.GetNames<GraphMarker>());
            _markerStart.SelectionChanged += index =>
                WriteEdge(edge => edge.MarkerStart = Enum.GetValues<GraphMarker>()[Math.Max(index, 0)]);
            _markerEnd.Items.AddRange(Enum.GetNames<GraphMarker>());
            _markerEnd.SelectionChanged += index =>
                WriteEdge(edge => edge.MarkerEnd = Enum.GetValues<GraphMarker>()[Math.Max(index, 0)]);
            _edgeLabelEditable.CheckedChanged += on => WriteEdge(edge => edge.LabelEditable = on);
            _sourcePort.SelectionChanged += index =>
                WriteEdge(edge =>
                    edge.SourceHandleId =
                        index >= 0 && index < _sourcePort.Items.Count ? _sourcePort.Items[index] : edge.SourceHandleId
                );
            _targetPort.SelectionChanged += index =>
                WriteEdge(edge =>
                    edge.TargetHandleId =
                        index >= 0 && index < _targetPort.Items.Count ? _targetPort.Items[index] : edge.TargetHandleId
                );

            // The event carries both strings, which is what a consumer keying an undo step needs;
            // shown here so the round trip through the inline editor is visible, not just felt.
            graph.LabelEdited += (_, e) =>
                _lastEdit.Text =
                    $"Last inline edit on {(e.Node is not null ? "node " + e.Node.Id : "edge " + e.Edge!.Id)}: \"{e.Previous}\" -> \"{e.Current}\"";

            _routing.Items.AddRange(Enum.GetNames<GraphEdgeRouting>());
            _routing.SelectionChanged += index =>
                WriteEdge(edge => edge.Routing = Enum.GetValues<GraphEdgeRouting>()[Math.Max(index, 0)]);

            _nodeFields.Add(new Label { Text = "Name", TextColor = ThemeColor.Muted });
            _nodeFields.Add(_name);
            _nodeFields.Add(new Label { Text = "Position", TextColor = ThemeColor.Muted });
            _nodeFields.Add(Row(_x, _y));
            _nodeFields.Add(new Label { Text = "Size", TextColor = ThemeColor.Muted });
            _nodeFields.Add(Row(_width, _height));
            _nodeFields.Add(new Label { Text = "Z-order (higher paints on top)", TextColor = ThemeColor.Muted });
            _nodeFields.Add(_zIndex);
            _nodeFields.Add(_resizable);
            _nodeFields.Add(_draggable);
            _nodeFields.Add(_labelEditable);
            _nodeFields.Add(_showBackground);
            _nodeFields.Add(new Label { Text = "Shape", TextColor = ThemeColor.Muted });
            _nodeFields.Add(_shape);
            _nodeFields.Add(new Label { Text = "Fill / stroke", TextColor = ThemeColor.Muted });
            _nodeFields.Add(Row(_fill, _stroke));
            _nodeFields.Add(new Label { Text = "Stroke width / corner radius", TextColor = ThemeColor.Muted });
            _nodeFields.Add(Row(_strokeWidth, _cornerRadius));
            _nodeFields.Add(new Label { Text = "Label placement", TextColor = ThemeColor.Muted });
            _nodeFields.Add(_labelPlacement);

            var deleteNode = new Button
            {
                Text = "Delete node",
                Icon = IconKind.Trash2,
                Variant = ButtonVariant.Destructive,
            };
            deleteNode.Click += () => WriteNode(node => _graph.Nodes.Remove(node));
            _nodeFields.Add(deleteNode);

            _edgeFields.Add(new Label { Text = "Label", TextColor = ThemeColor.Muted });
            _edgeFields.Add(_name);
            _edgeFields.Add(new Label { Text = "Routing", TextColor = ThemeColor.Muted });
            _edgeFields.Add(_routing);
            _edgeFields.Add(new Label { Text = "Dash (Custom reads the pattern)", TextColor = ThemeColor.Muted });
            _edgeFields.Add(Row(_dash, _dashPattern));
            _edgeFields.Add(new Label { Text = "Corner radius / stroke width", TextColor = ThemeColor.Muted });
            _edgeFields.Add(Row(_edgeCorner, _edgeStroke));
            _edgeFields.Add(new Label { Text = "Markers (start / end)", TextColor = ThemeColor.Muted });
            _edgeFields.Add(Row(_markerStart, _markerEnd));
            _edgeFields.Add(new Label { Text = "Ports (source / target)", TextColor = ThemeColor.Muted });
            _edgeFields.Add(Row(_sourcePort, _targetPort));
            _edgeFields.Add(_edgeLabelEditable);

            var deleteEdge = new Button
            {
                Text = "Delete edge",
                Icon = IconKind.Trash2,
                Variant = ButtonVariant.Destructive,
            };
            deleteEdge.Click += () => WriteEdge(edge => _graph.Edges.Remove(edge));
            _edgeFields.Add(deleteEdge);

            var stack = new LPC.Stack { Gap = LPC.StackGap.Sm };
            stack.Add(_heading);
            stack.Add(_empty);
            stack.Add(_nodeFields);
            stack.Add(_edgeFields);
            stack.Add(_lastEdit);

            var card = new Card { Width = 236 };
            card.Add(stack);
            View = card;
            Refresh();
        }

        public Control View { get; }

        public void FocusName() => _name.Focus();

        public void Refresh()
        {
            var node = _graph.SelectedNodes.Count == 1 ? _graph.SelectedNodes[0] : null;
            var edge = node is null && _graph.SelectedEdges.Count == 1 ? _graph.SelectedEdges[0] : null;

            _loading = true;
            try
            {
                _nodeFields.Visible = node is not null;
                _edgeFields.Visible = edge is not null;
                _empty.Visible = node is null && edge is null;
                _heading.Text =
                    node is not null ? "Node"
                    : edge is not null ? "Edge"
                    : "Inspector";

                if (node is not null)
                {
                    _name.Text = node.Label ?? "";
                    _x.Text = Format(node.X);
                    _y.Text = Format(node.Y);
                    _width.Text = Format((node.Width ?? node.MeasuredWidth));
                    _height.Text = Format((node.Height ?? node.MeasuredHeight));
                    _zIndex.Text = node.ZIndex.ToString();
                    _resizable.IsChecked = node.Resizable;
                    _draggable.IsChecked = node.Draggable;
                    _labelEditable.IsChecked = node.LabelEditable;
                    _showBackground.IsChecked = node.ShowBackground;
                    _shape.SelectedIndex = node.Shape is { } shape ? Array.IndexOf(Enum.GetValues<GraphShape>(), shape) + 1 : 0;
                    _fill.Text = Hex(node.Style.Fill);
                    _stroke.Text = Hex(node.Style.Stroke);
                    _strokeWidth.Text = node.Style.StrokeWidth is { } sw ? Format(sw) : "";
                    _cornerRadius.Text = node.Style.CornerRadius is { } cr ? Format(cr) : "";
                    _labelPlacement.SelectedIndex = Array.IndexOf(Enum.GetValues<LabelPlacement>(), node.Style.LabelPlacement);
                }
                else if (edge is not null)
                {
                    _name.Text = edge.Label ?? "";
                    _routing.SelectedIndex = Array.IndexOf(Enum.GetValues<GraphEdgeRouting>(), edge.Routing);
                    _dash.SelectedIndex = Array.IndexOf(Enum.GetValues<GraphDash>(), edge.Dash);
                    _dashPattern.Text = edge.CustomDash is { } custom
                        ? $"{Format(custom.Describe().Dash)},{Format(custom.Describe().Gap)}"
                        : "";
                    _edgeCorner.Text = Format(edge.CornerRadius);
                    _edgeStroke.Text = Format(edge.StrokeWidth);
                    _markerStart.SelectedIndex = Array.IndexOf(Enum.GetValues<GraphMarker>(), edge.MarkerStart);
                    _markerEnd.SelectedIndex = Array.IndexOf(Enum.GetValues<GraphMarker>(), edge.MarkerEnd);
                    _edgeLabelEditable.IsChecked = edge.LabelEditable;
                    FillPorts(_sourcePort, _graph.Nodes[edge.SourceId], edge.SourceHandleId);
                    FillPorts(_targetPort, _graph.Nodes[edge.TargetId], edge.TargetHandleId);
                }
            }
            finally
            {
                _loading = false;
            }
        }

        private static Control Row(Control left, Control right)
        {
            var row = new LPC.Inline { Gap = LPC.StackGap.Xs };
            row.Add(left);
            row.Add(right);
            return row;
        }

        private static string Format(float value) => value.ToString("0.##");

        private static string Hex(Color? color) => color is { } c ? $"#{c.R:X2}{c.G:X2}{c.B:X2}" : "";

        private static Color? ParseHex(string text)
        {
            string t = text.Trim().TrimStart('#');
            return t.Length == 6 && int.TryParse(t, System.Globalization.NumberStyles.HexNumber, null, out int rgb)
                ? Color.FromArgb((rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF)
                : null;
        }

        private static void FillPorts(ComboBox combo, GraphNode? node, string? current)
        {
            combo.Items.Clear();
            if (node is null)
                return;
            foreach (var handle in node.Handles)
                combo.Items.Add(handle.Id);
            combo.SelectedIndex = current is null ? -1 : combo.Items.IndexOf(current);
        }

        private static float Parse(string text, float fallback) => float.TryParse(text, out float parsed) ? parsed : fallback;

        private void Write(Action<GraphNode> onNode, Action<GraphEdge> onEdge)
        {
            if (_graph.SelectedNodes.Count == 1)
                WriteNode(onNode);
            else
                WriteEdge(onEdge);
        }

        private void WriteNode(Action<GraphNode> write)
        {
            if (_loading || _graph.SelectedNodes.Count != 1)
                return;
            write(_graph.SelectedNodes[0]);
        }

        private void WriteEdge(Action<GraphEdge> write)
        {
            if (_loading || _graph.SelectedEdges.Count != 1)
                return;
            write(_graph.SelectedEdges[0]);
        }
    }
}
