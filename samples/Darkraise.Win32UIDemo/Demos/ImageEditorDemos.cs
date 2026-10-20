namespace Darkraise.Win32UIDemo.Demos;

using System.Buffers.Binary;
using Darkraise.Imaging;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Editor;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Imaging;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UIDemo.ComponentDemos;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

/// <summary>
/// The embedded image editor at three feature sets. Each page builds a real session over one shared engine, so
/// the rail, the panel column, the rulers and the menus on screen are the ones a host with those flags gets.
/// </summary>
internal static class ImageEditorDemos
{
    private const string ProcessName = "darkraise-win32ui-demo";

    private static readonly string[] GroupNames =
    [
        "Layers",
        "Painting",
        "Selections",
        "Retouching",
        "Transform",
        "GuidesAndGrid",
    ];

    // Group membership and what a flag carries are written out. Neither can be read back with HasFlag: the
    // Selections union holds the Brush bit, which QuickMask carries, and Brush is not a selection flag.
    private static readonly FlagRow[] Rows =
    [
        new("LayersPanel", EditorFeatures.LayersPanel, "Layers"),
        new("LayerMasks", EditorFeatures.LayerMasks, "Layers", EditorFeatures.LayersPanel),
        new("LayerGroups", EditorFeatures.LayerGroups, "Layers", EditorFeatures.LayersPanel),
        new("LayerMerging", EditorFeatures.LayerMerging, "Layers", EditorFeatures.LayersPanel),
        new("LayerClipping", EditorFeatures.LayerClipping, "Layers", EditorFeatures.LayersPanel),
        new("LayerTransform", EditorFeatures.LayerTransform, "Layers", EditorFeatures.LayersPanel),
        new("Brush", EditorFeatures.Brush, "Painting"),
        new("Pencil", EditorFeatures.Pencil, "Painting"),
        new("Eraser", EditorFeatures.Eraser, "Painting"),
        new("PaintBucket", EditorFeatures.PaintBucket, "Painting"),
        new("Gradient", EditorFeatures.Gradient, "Painting"),
        new("Eyedropper", EditorFeatures.Eyedropper, "Painting"),
        new("Fill", EditorFeatures.Fill, "Painting"),
        new("ColorPanel", EditorFeatures.ColorPanel, "Painting"),
        new("Marquee", EditorFeatures.Marquee, "Selections"),
        new("Lasso", EditorFeatures.Lasso, "Selections"),
        new("MagicWand", EditorFeatures.MagicWand, "Selections"),
        new("QuickMask", EditorFeatures.QuickMask, "Selections", EditorFeatures.Brush),
        new("CloneStamp", EditorFeatures.CloneStamp, "Retouching"),
        new("SpotHealing", EditorFeatures.SpotHealing, "Retouching"),
        new("HealingBrush", EditorFeatures.HealingBrush, "Retouching"),
        new("ContentAwareFill", EditorFeatures.ContentAwareFill, "Retouching", EditorFeatures.Fill),
        new("Text", EditorFeatures.Text),
        new("Shapes", EditorFeatures.Shapes),
        new("FreeTransform", EditorFeatures.FreeTransform, "Transform"),
        new("DistortPerspective", EditorFeatures.DistortPerspective, "Transform"),
        new("HistoryPanel", EditorFeatures.HistoryPanel),
        new("Rulers", EditorFeatures.Rulers, "GuidesAndGrid"),
        new("Guides", EditorFeatures.Guides, "GuidesAndGrid", EditorFeatures.Rulers),
        new("Grid", EditorFeatures.Grid, "GuidesAndGrid"),
        new("AdjustmentLayers", EditorFeatures.AdjustmentLayers, null, EditorFeatures.LayersPanel),
        new("Develop", EditorFeatures.Develop),
        new("Preferences", EditorFeatures.Preferences),
    ];

    private static EngineRuntime? _engine;
    private static EngineDocumentOpenPort? _openPort;
    private static string? _samplePath;

    public static IEnumerable<Entry> Entries()
    {
        yield return Editor(
            "Image Editor: Baseline",
            "EditorFeatures.None: the canvas with the Move, Crop, Hand and Zoom tools, undo, the clipboard, the Image "
                + "menu's size, rotate and flip commands, and zoom. Tick a flag to rebuild the session with it.",
            EditorFeatures.None,
            "EditorFeatures.None"
        );
        yield return Editor(
            "Image Editor: Subset",
            "A host that asks for a few single flags: layers, three painting tools with the Color panel, the marquee "
                + "and the History panel. The rail, the panel column and the menus hold only what those flags own.",
            EditorFeatures.LayersPanel
                | EditorFeatures.Brush
                | EditorFeatures.Eraser
                | EditorFeatures.Eyedropper
                | EditorFeatures.ColorPanel
                | EditorFeatures.Marquee
                | EditorFeatures.HistoryPanel,
            "EditorFeatures.LayersPanel | EditorFeatures.Brush\n"
                + "            | EditorFeatures.Eraser | EditorFeatures.Eyedropper\n"
                + "            | EditorFeatures.ColorPanel | EditorFeatures.Marquee\n"
                + "            | EditorFeatures.HistoryPanel"
        );
        yield return Editor(
            "Image Editor: Everything",
            "EditorFeatures.All: every tool, panel and capability, which is what a full image editor asks for.",
            EditorFeatures.All,
            "EditorFeatures.All"
        );
        yield return ImageEditorSurfacesDemo.Entry();
    }

    private static Entry Editor(string name, string description, EditorFeatures initial, string featuresCode) =>
        new(
            name,
            IconKind.Brush,
            () =>
                Page(
                    name,
                    description,
                    Section("Session", HostCode(featuresCode, initial.HasFlag(EditorFeatures.Develop)), new EditorFrame(initial))
                )
        );

    private static string HostCode(string features, bool develop) =>
        "ImagingProcess.Configure(\"myapp\");\n"
        + "var engine = EngineRuntime.Create(new EngineOptions().UseWindowsImaging());\n"
        + "var session = ImageEditorSession.Create(\n"
        + "    engine,\n"
        + "    EditorHost.ForWindow(window, new InMemoryEditorSettingsStore()),\n"
        + "    new EditorSessionOptions\n"
        + "    {\n"
        + "        Clipboard = ClipboardService.Create(engine, () => window.Handle),\n"
        + (develop ? "        DevelopPresets = new DevelopPresetStore(presetFolder),\n" : "")
        + "        Features = "
        + features
        + ",\n"
        + "    }\n"
        + ");\n"
        + "var documents = new DocumentRegistry();\n"
        + "var workspace = new ImageEditorWorkspace(session, documents);\n"
        + "window.Add(workspace.CreateView());\n"
        + "documents.ActiveChanged += (_, _) => workspace.ActiveDocument = documents.Active;\n"
        + "window.PreviewKeyDown += workspace.TryHandleKey;";

    // Created on the first visit to an editor page and kept until the demo exits: its workers are background
    // threads and, with recovery off, it has nothing to flush.
    private static EngineRuntime Engine()
    {
        if (_engine is not null)
            return _engine;
        ImagingProcess.Configure(ProcessName);
        _engine = EngineRuntime.Create(
            new EngineOptions { Recovery = new RecoveryOptions { Enabled = false } }.UseWindowsImaging()
        );
        return _engine;
    }

    private static EngineDocumentOpenPort OpenPort() =>
        _openPort ??= new EngineDocumentOpenPort(Engine(), MessageLoop.BeginInvoke);

    private static string ScratchFolder() => Path.Combine(Path.GetTempPath(), ProcessName);

    // A preset grid over an empty folder has nothing to show, so a first run gets three starters. Only a folder with no
    // preset file at all is seeded: one the person renamed or deleted in the demo stays as they left it.
    private static DevelopPresetStore DevelopPresets()
    {
        var store = new DevelopPresetStore(Path.Combine(ScratchFolder(), "Presets", "Develop"));
        var scan = store.Scan();
        if (!scan.Presets.IsEmpty || !scan.SkippedFiles.IsEmpty)
            return store;
        try
        {
            foreach (var (name, groups, parameters) in StarterPresets)
                store.Save(DevelopPreset.Capture(parameters, groups, name, DevelopPresetSourceKind.Any));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A temp folder that refuses the write leaves the grid empty, which the panel already says.
        }
        return store;
    }

    // Each captures only the groups it means to change, so applying one leaves the rest of a develop alone.
    private static readonly (string Name, DevelopPresetGroups Groups, DevelopParameters Parameters)[] StarterPresets =
    [
        (
            "Vivid",
            DevelopPresetGroups.Tone | DevelopPresetGroups.Presence,
            DevelopParameters.Defaults with
            {
                Tone = new() { Contrast = 20 },
                Presence = new() { Vibrance = 35, Saturation = 10 },
            }
        ),
        (
            "Soft",
            DevelopPresetGroups.Tone,
            DevelopParameters.Defaults with
            {
                Tone = new()
                {
                    Contrast = -25,
                    Highlights = -30,
                    Shadows = 25,
                },
            }
        ),
        (
            "Mono",
            DevelopPresetGroups.Presence,
            DevelopParameters.Defaults with
            {
                Presence = new() { Saturation = -100 },
            }
        ),
    ];

    // The repository keeps no image assets, so the sample picture is written once per run: a 24-bit bottom-up
    // BMP, a gradient with a disc on it.
    private static string SamplePath()
    {
        if (_samplePath is not null)
            return _samplePath;

        const int Width = 640;
        const int Height = 420;
        const int Header = 54;
        int stride = (Width * 3 + 3) / 4 * 4;
        byte[] file = new byte[Header + stride * Height];
        file[0] = (byte)'B';
        file[1] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(2), file.Length);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(10), Header);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(14), 40);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(18), Width);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(22), Height);
        BinaryPrimitives.WriteInt16LittleEndian(file.AsSpan(26), 1);
        BinaryPrimitives.WriteInt16LittleEndian(file.AsSpan(28), 24);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(34), stride * Height);
        for (int y = 0; y < Height; y++)
        {
            int row = Header + (Height - 1 - y) * stride;
            for (int x = 0; x < Width; x++)
            {
                int dx = x - 440;
                int dy = y - 150;
                bool disc = dx * dx + dy * dy < 90 * 90;
                int p = row + x * 3;
                file[p] = (byte)(disc ? 60 : 96 + 128 * y / Height);
                file[p + 1] = (byte)(disc ? 200 : 64 + 128 * x / Width);
                file[p + 2] = (byte)(disc ? 250 : 200 - 120 * x / Width);
            }
        }

        Directory.CreateDirectory(ScratchFolder());
        string path = Path.Combine(ScratchFolder(), "sample.bmp");
        File.WriteAllBytes(path, file);
        _samplePath = path;
        return path;
    }

    private sealed record FlagRow(
        string Name,
        EditorFeatures Value,
        string? Group = null,
        EditorFeatures Carries = EditorFeatures.None
    );

    /// <summary>
    /// One page's editor: the flag checkboxes, the editor's menus and its view. Changing a checkbox disposes the
    /// workspace and session and builds new ones with the chosen flags; leaving the page disposes them.
    /// </summary>
    private sealed class EditorFrame : LPC.StackPanel, ICaptureReady
    {
        // Tall enough for EditorFeatures.All's full rail and its colour chips, as the Surfaces page's editor is.
        private const int ViewHeight = 760;

        private readonly InMemoryEditorSettingsStore _settings = new();
        private readonly HashSet<EditorFeatures> _selected = [];
        private readonly List<(CheckBox Box, Func<bool> IsOn)> _boxes = [];
        private EditorRun? _running;
        private bool _syncing;

        public EditorFrame(EditorFeatures initial)
        {
            Gap = LPC.StackGap.Sm;
            foreach (var row in Rows)
                if (initial.HasFlag(row.Value))
                    _selected.Add(row.Value);

            var groups = new LPC.WrapPanel { HSpacing = 16, VSpacing = 4 };
            foreach (string group in GroupNames)
                groups.Add(
                    Box(
                        group + " (group)",
                        () => Rows.Where(r => r.Group == group).All(r => _selected.Contains(r.Value)),
                        on =>
                        {
                            foreach (var row in Rows.Where(r => r.Group == group))
                                Set(row, on);
                        }
                    )
                );
            var flags = new LPC.WrapPanel { HSpacing = 16, VSpacing = 4 };
            foreach (var row in Rows)
                flags.Add(Box(row.Name, () => _selected.Contains(row.Value), on => Set(row, on)));

            Add(groups);
            Add(flags);
            SyncBoxes();
            Start();
        }

        private CheckBox Box(string text, Func<bool> isOn, Action<bool> set)
        {
            var box = new CheckBox { Text = text };
            box.CheckedChanged += on =>
            {
                if (_syncing)
                    return;
                set(on);
                SyncBoxes();
                Restart();
            };
            _boxes.Add((box, isOn));
            return box;
        }

        // Turning a flag on turns on what it carries; turning one off turns off every flag that carries it,
        // because their values hold its bit and would bring it straight back.
        private void Set(FlagRow row, bool on)
        {
            if (on)
            {
                _selected.Add(row.Value);
                if (row.Carries != EditorFeatures.None)
                    _selected.Add(row.Carries);
                return;
            }

            _selected.Remove(row.Value);
            foreach (var other in Rows)
                if (other.Carries == row.Value)
                    _selected.Remove(other.Value);
        }

        private void SyncBoxes()
        {
            _syncing = true;
            foreach (var (box, isOn) in _boxes)
                box.IsChecked = isOn();
            _syncing = false;
        }

        private void Start()
        {
            var features = _selected.Aggregate(EditorFeatures.None, (all, flag) => all | flag);
            var run = new EditorRun(features, _settings, ViewHeight);
            _running = run;
            Add(run.Menu);
            Add(run.View);
            _ = ReportOpenFailureAsync(run);
        }

        // The capture harness waits for the running editor's picture before it captures the page.
        public Task WhenReadyAsync() => _running?.WhenShownAsync() ?? Task.CompletedTask;

        private void Stop()
        {
            if (_running is not { } running)
                return;
            _running = null;
            running.Dispose();
        }

        private void Restart()
        {
            var previous = _running;
            Stop();
            if (previous is not null)
            {
                Remove(previous.Menu);
                Remove(previous.View);
            }
            Start();
        }

        private async Task ReportOpenFailureAsync(EditorRun run)
        {
            try
            {
                await run.Opened;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                if (_running == run)
                    Add(
                        new Label
                        {
                            Text = $"The sample picture did not open: {ex.Message}",
                            TextColor = ThemeColor.Muted,
                            Wrap = true,
                        }
                    );
            }
        }

        protected override void OnDisposing()
        {
            Stop();
            base.OnDisposing();
        }
    }

    /// <summary>
    /// One running editor over the shared engine: a session with the given flags, its workspace, the editor's
    /// menus and its view, with the sample picture opening into it. The caller adds <see cref="Menu"/> and
    /// <see cref="View"/> to its tree; disposing unhooks and disposes everything this made.
    /// </summary>
    internal sealed class EditorRun : IDisposable
    {
        private readonly EventHandler _activeChanged;
        private readonly EventHandler _availabilityChanged;
        private readonly Func<KeyChord, bool> _keyHook;
        private bool _disposed;

        public EditorRun(EditorFeatures features, IEditorSettingsStore settings, int viewHeight)
        {
            Window = Window.MainWindow ?? throw new InvalidOperationException("The demo has no main window.");
            var window = Window;
            var engine = Engine();
            Session = ImageEditorSession.Create(
                engine,
                EditorHost.ForWindow(window, settings),
                new EditorSessionOptions
                {
                    Clipboard = ClipboardService.Create(engine, () => window.Handle),
                    DevelopPresets = features.HasFlag(EditorFeatures.Develop) ? DevelopPresets() : null,
                    Features = features,
                }
            );
            Documents = new DocumentRegistry();
            Workspace = new ImageEditorWorkspace(Session, Documents);
            // An offscreen capture cannot draw the canvas's GPU bitmap, so under the capture harness the canvas keeps a
            // copy of the shown frame for it (ECO-8).
            Workspace.KeepPresentedFrameCopy = CaptureHarness.IsActive;
            var workspace = Workspace;

            string? ShortcutText(CommandId command)
            {
                foreach (var shortcut in workspace.Shortcuts.Effective)
                    if (shortcut.Binding.Command == command)
                        return KeyChordText.Format(shortcut.Binding.Chord);
                return null;
            }

            // Menu.Items raises no change notice, so each session gets a menu of its own, refreshed in place.
            Menu = new Menu();
            foreach (var row in EditorMenus.Build(workspace, ShortcutText))
                Menu.Items.Add(EditorMenus.Project(row, workspace.Commands));
            View = workspace.CreateView();
            View.Height = viewHeight;

            _activeChanged = (_, _) => workspace.ActiveDocument = Documents.Active;
            _availabilityChanged = (_, _) =>
            {
                EditorMenus.Refresh(EditorMenus.Build(workspace, ShortcutText), Menu.Items, workspace.Commands);
                Menu.Invalidate();
            };
            _keyHook = workspace.TryHandleKey;
            Documents.ActiveChanged += _activeChanged;
            workspace.AvailabilityChanged += _availabilityChanged;
            window.PreviewKeyDown += _keyHook;
            Opened = OpenSampleAsync();
        }

        public Window Window { get; }
        public ImageEditorSession Session { get; }
        public DocumentRegistry Documents { get; }
        public ImageEditorWorkspace Workspace { get; }
        public Menu Menu { get; }
        public Control View { get; }

        /// <summary>Completes once the sample picture is the active document; cancelled if this run is disposed first.</summary>
        public Task Opened { get; }

        /// <summary>
        /// Completes once the sample picture is open and, when the canvas keeps a frame copy, once that copy exists, so
        /// a capture shows the picture. Throws when no copy arrives within ten seconds.
        /// </summary>
        public async Task WhenShownAsync()
        {
            await Opened;
            for (int i = 0; i < 200 && Workspace.KeepPresentedFrameCopy && !Workspace.HasPresentedFrameCopy; i++)
                await Task.Delay(50);
            if (Workspace.KeepPresentedFrameCopy && !Workspace.HasPresentedFrameCopy)
                throw new InvalidOperationException("The sample picture never reached the canvas.");
        }

        // Started on the UI thread, whose synchronization context brings each continuation back to it.
        private async Task OpenSampleAsync()
        {
            var opened = await OpenPort().OpenAsync(SamplePath(), null, CancellationToken.None);
            if (_disposed)
            {
                await opened.Surface.CloseAsync();
                throw new OperationCanceledException();
            }
            Documents.Add(new EditorDocument(opened.Surface, "Sample", post: MessageLoop.BeginInvoke));
            await opened.Surface.Edit.ExecuteAsync(new AddEmptyLayerCommand("Layer 1"));
        }

        // The documents are closed last, with the ActiveChanged handler already gone, so closing them cannot
        // hand a document to the disposed workspace.
        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            Window.PreviewKeyDown -= _keyHook;
            Workspace.AvailabilityChanged -= _availabilityChanged;
            Documents.ActiveChanged -= _activeChanged;
            Workspace.Dispose();
            Session.Dispose();
            _ = CloseAllAsync(Documents);
        }

        private static async Task CloseAllAsync(DocumentRegistry documents)
        {
            foreach (var document in documents.Workspaces.ToArray())
                await documents.CloseAsync(document);
        }
    }
}
