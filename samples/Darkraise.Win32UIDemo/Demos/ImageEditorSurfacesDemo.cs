namespace Darkraise.Win32UIDemo.Demos;

using System.Runtime.InteropServices;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Dialogs;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UIDemo.ComponentDemos;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

/// <summary>
/// Every option strip, dialog and panel of the embedded editor, one at a time, over a full session. Each one is
/// a capture state, so <c>tools/capture.sh --size 1800x1300 "Image Editor: Surfaces"</c> writes one picture per
/// surface with room enough to show it.
/// </summary>
internal static partial class ImageEditorSurfacesDemo
{
    private const string Name = "Image Editor: Surfaces";

    public static Entry Entry() =>
        new(
            Name,
            IconKind.Brush,
            () =>
                Page(
                    Name,
                    "EditorFeatures.All, showing one surface at a time: the option strip of every tool, every dialog "
                        + "and every panel. Pick a surface to put it on screen.",
                    Section("Surface", new SurfacesFrame())
                )
        );

    private sealed partial class SurfacesFrame : LPC.StackPanel, ICaptureStates, ICaptureReady
    {
        private const int ViewHeight = 760;
        private const string DevelopPanel = "panel-Develop";
        private const string CurvesProperties = "properties-Curves";

        private static readonly string[] DialogNames =
        [
            "ImageSize",
            "CanvasSize",
            "Fill",
            "RotateCanvas",
            "ExportAs",
            "NewDocument",
            "GradientEditor",
            "TextPrompt",
        ];

        private static readonly string[] PanelNames = ["Layers", "History", "Color", "Properties", "Adjustments", "Develop"];

        // Spec §11: the redesign's own views, each entered through public API or through real input to the window.
        private static readonly string[] ViewStates =
        [
            "rail-flyout",
            "surround-menu",
            "readout-marquee",
            "selection-zoomed",
            "band-rounded",
            "selection-rounded",
            "readout-transform",
            "readout-transform-move",
            "readout-brush",
            "brush-picker",
            "clipping-overlay",
            "clipping-map",
            "command-search",
            "context-bar",
            "layouts-menu",
            "icon-strip",
            "compare-split",
            "compare-side-by-side",
            "operation-progress",
        ];

        private static readonly string[] DevelopStates =
        [
            DevelopPanel,
            "clipping-overlay",
            "clipping-map",
            "compare-split",
            "compare-side-by-side",
        ];

        private const uint WmKeyDown = 0x0100;
        private const uint WmKeyUp = 0x0101;
        private const uint WmMouseMove = 0x0200;
        private const uint WmLButtonDown = 0x0201;
        private const uint WmLButtonUp = 0x0202;
        private const uint WmRButtonDown = 0x0204;
        private const uint WmRButtonUp = 0x0205;
        private const uint WmMouseLeave = 0x02A3;
        private const uint PmRemove = 0x0001;
        private const int MkLButton = 0x0001;
        private const int MkRButton = 0x0002;
        private const int VkEscape = 0x1B;
        private const int VkMenu = 0x12;

        private (int X, int Y, MouseButton Button)? _held;
        private byte[]? _savedKeys;
        private bool _popupOpened;
        private ScreenPoint? _savedCursor;
        private bool _clippingOverlay;
        private bool _whitesDragged;
        private DevelopParameters? _developBaseline;
        private OperationScope? _progress;
        private CancellationTokenSource? _progressCancel;

        private readonly ImageEditorDemos.EditorRun _run;
        private readonly Label _status;
        private readonly Collapsible[] _groups;
        private readonly bool[] _initiallyOpen;
        private readonly bool _paneInitiallyOpen;

        // The history position before the Curves state added its layer; null while that state has added none.
        private int? _beforeCurvesLayer;
        private bool _addedStroke;
        private (CanvasViewState View, bool WasFit)? _viewBaseline;
        private bool _entering;
        private bool _placeCursor;
        private (double Size, double Hardness, double Opacity, double Flow)? _brushBaseline;

        public SurfacesFrame()
        {
            Gap = LPC.StackGap.Sm;
            States =
            [
                .. Enum.GetValues<ToolId>().Select(tool => "strip-" + tool),
                .. DialogNames.Select(dialog => "dialog-" + dialog),
                .. PanelNames.Select(panel => "panel-" + panel),
                .. ViewStates,
                CurvesProperties,
            ];

            var picker = new ComboBox { Width = 240, Placeholder = "Pick a surface" };
            picker.Items.AddRange(States);
            picker.SelectionChanged += index =>
            {
                if (index >= 0)
                    _ = EnterFromPickerAsync(States[index]);
            };
            _status = new Label { TextColor = ThemeColor.Muted };
            Add(Row(picker, _status));

            _run = new ImageEditorDemos.EditorRun(EditorFeatures.All, new InMemoryEditorSettingsStore(), ViewHeight);
            Add(_run.Menu);
            Add(_run.View);

            var panels = _run.Workspace.Panels;
            _groups =
            [
                panels.LayersGroup,
                panels.HistoryGroup,
                panels.ColorGroup,
                panels.PropertiesGroup,
                panels.AdjustmentsGroup,
            ];
            _initiallyOpen = [.. _groups.Select(group => group.IsOpen)];
            _paneInitiallyOpen = panels.Pane.IsOpen;
        }

        public IReadOnlyList<string> States { get; }

        // The capture harness waits for the editor's picture before it enters the first state.
        public Task WhenReadyAsync() => _run.WhenShownAsync();

        public Task EnterAsync(string state) => EnterAsync(state, placeCursor: true);

        // The capture harness leaves the window unattended, so it may move the real cursor; the picker is a person's.
        private async Task EnterAsync(string state, bool placeCursor)
        {
            _entering = true;
            _placeCursor = placeCursor;
            try
            {
                await EnterCoreAsync(state);
            }
            catch
            {
                RestoreKeyboard();
                RestoreCursor();
                throw;
            }
            finally
            {
                _entering = false;
            }
        }

        private async Task EnterCoreAsync(string state)
        {
            await _run.Opened;
            CloseDialogs(_run.Window);
            var workspace = _run.Workspace;
            _brushBaseline ??= BrushSnapshot();
            // The Curves state's layer is taken back out, so every other state shows the sample as it opened. Edits made
            // on it since (a Reset, a delete with the bin) are undone too: one Undo would only reverse the latest of them.
            if (_beforeCurvesLayer is { } before)
            {
                _beforeCurvesLayer = null;
                await UndoBackToAsync(before);
            }
            await ResetViewStateAsync();
            if (!DevelopStates.Contains(state) && workspace.DevelopSessions.IsInSession)
                await workspace.Commands.InvokeAsync(CommandId.ExitDevelop);
            RestorePanels();
            workspace.Tools.Select(ToolId.Move);

            if (ViewStates.Contains(state))
            {
                await EnterViewAsync(state);
                return;
            }

            string[] parts = state.Split('-', 2);
            switch (parts[0])
            {
                case "strip":
                    workspace.Tools.Select(Enum.Parse<ToolId>(parts[1]));
                    break;
                case "dialog":
                    Observe(OpenDialog(parts[1]));
                    await WaitForDialogAsync(state);
                    break;
                case "panel" when state == DevelopPanel:
                    await EnterDevelopAsync();
                    break;
                case "panel":
                    ShowPanel(parts[1]);
                    break;
                case "properties":
                    _beforeCurvesLayer = HistoryIndex();
                    await workspace.Commands.InvokeAsync(CommandId.NewAdjustmentCurves);
                    ShowOnly(_groups[Array.IndexOf(PanelNames, "Properties")]);
                    break;
                default:
                    throw new ArgumentException($"Unknown state {state}.", nameof(state));
            }
        }

        // A dialog's task completes only when it closes, so it is started, not awaited.
        private Task OpenDialog(string name)
        {
            var workspace = _run.Workspace;
            var window = _run.Window;
            return name switch
            {
                "ImageSize" => workspace.Commands.InvokeAsync(CommandId.ImageSize),
                "CanvasSize" => workspace.Commands.InvokeAsync(CommandId.CanvasSize),
                "Fill" => workspace.Commands.InvokeAsync(CommandId.Fill),
                "RotateCanvas" => workspace.Commands.InvokeAsync(CommandId.RotateCanvasArbitrary),
                "ExportAs" => workspace.ShowExportDialogAsync(),
                "NewDocument" => NewDocumentDialog.ShowAsync(window, new NewDocumentViewModel(null, null)),
                "GradientEditor" => GradientEditorDialog.EditAsync(
                    window,
                    new GradientStopModel(new ColorRgba(0, 0, 0, 255), new ColorRgba(255, 255, 255, 255))
                ),
                "TextPrompt" => TextPromptDialog.ShowAsync(
                    window,
                    new TextPromptDialogViewModel("Save Preset", "Preset name", "My preset", _ => null)
                ),
                _ => throw new ArgumentException($"Unknown dialog {name}.", nameof(name)),
            };
        }

        // Some dialogs open after an await inside their command, so the page waits for the overlay to appear.
        private async Task WaitForDialogAsync(string state)
        {
            for (int i = 0; i < 40; i++)
            {
                if (OpenDialogs(_run.Window).Any())
                    return;
                await Task.Delay(50);
            }
            throw new InvalidOperationException($"{state} opened no dialog.");
        }

        private void ShowOnly(Collapsible shown)
        {
            _run.Workspace.Panels.Pane.IsOpen = true;
            foreach (var group in _groups)
                group.IsOpen = group == shown;
        }

        // History is a tab of the Layers group while both panels are on (spec §5.3), so its state opens that group
        // on the History tab; every other group is collapsed, which is what puts their summaries on screen.
        private void ShowPanel(string name)
        {
            var panels = _run.Workspace.Panels;
            if (name == "History" && panels.LayersTabs is { } tabs)
            {
                ShowOnly(panels.LayersGroup);
                tabs.Select(PanelRegionView.HistoryPanelId);
                return;
            }
            ShowOnly(_groups[Array.IndexOf(PanelNames, name)]);
        }

        private void RestorePanels()
        {
            _run.Workspace.Panels.Pane.IsOpen = _paneInitiallyOpen;
            for (int i = 0; i < _groups.Length; i++)
                _groups[i].IsOpen = _initiallyOpen[i];
            _run.Workspace.Panels.LayersTabs?.Select(PanelRegionView.LayersPanelId);
        }

        private async Task EnterFromPickerAsync(string state)
        {
            if (_entering)
                return;
            try
            {
                await EnterAsync(state, placeCursor: false);
                _status.Text = "";
            }
            catch (Exception ex)
            {
                _status.Text = ex.Message;
            }
        }

        // Drags a marquee with real input, then zooms with the marquee's top-left corner in the middle of the canvas.
        private void SelectThenZoomOnCorner(ToolId tool, double zoom)
        {
            var workspace = _run.Workspace;
            var canvas = workspace.Canvas;
            workspace.Tools.Select(tool);
            Press(canvas, 0.35, 0.35, MouseButton.Left);
            Drag(canvas, 0.6, 0.65);
            Release();
            var document = workspace.ActiveDocument!;
            _viewBaseline = (document.View, document.ViewIsAutoFit);
            double dpi = _run.Window.DpiScale;
            var press = document.View.ScreenToDocument(new PointD(canvas.Width * 0.35 * dpi, canvas.Height * 0.35 * dpi));
            var corner = new PointD(Math.Round(press.X), Math.Round(press.Y));
            var middle = new PointD(canvas.Width * dpi / 2, canvas.Height * dpi / 2);
            canvas.ApplyView(new CanvasViewState(zoom, new PointD(corner.X - (middle.X / zoom), corner.Y - (middle.Y / zoom))));
        }

        private async Task BeginFreeTransformAsync(string state)
        {
            var workspace = _run.Workspace;
            var canvas = workspace.Canvas;
            // A stroke first, so the transform has something to show.
            workspace.Tools.Select(ToolId.Brush);
            Press(canvas, 0.42, 0.42, MouseButton.Left);
            Drag(canvas, 0.58, 0.58);
            Release();
            _addedStroke = true;
            for (int i = 0; i < 40 && !workspace.IsTransformLive; i++)
            {
                await workspace.Commands.InvokeAsync(CommandId.FreeTransform);
                if (!workspace.IsTransformLive)
                    await Task.Delay(50);
            }
            if (!workspace.IsTransformLive)
                throw new InvalidOperationException($"{state}: Free Transform did not start.");
        }

        private async Task EnterViewAsync(string state)
        {
            var workspace = _run.Workspace;
            var canvas = workspace.Canvas;
            switch (state)
            {
                case "rail-flyout":
                {
                    var group = workspace.Tools.Rail.First(g => g.Variants.Length > 1);
                    ClickOn(workspace.Rail.Slots[group.Key], 0.5, 0.5, MouseButton.Right);
                    _popupOpened = true;
                    break;
                }
                case "surround-menu":
                    ClickAt(canvas, 4, 4, MouseButton.Right);
                    _popupOpened = true;
                    break;
                case "readout-marquee":
                    workspace.Tools.Select(ToolId.MarqueeRect);
                    Press(canvas, 0.35, 0.35, MouseButton.Left);
                    Drag(canvas, 0.6, 0.65);
                    break;
                case "selection-zoomed":
                    // 1600%, where a bevelled or half-pixel-shifted outline is plain to see against the pixel grid.
                    SelectThenZoomOnCorner(ToolId.MarqueeRect, 16.0);
                    break;
                case "band-rounded":
                    workspace.Tools.Select(ToolId.MarqueeRoundedRect);
                    Press(canvas, 0.35, 0.35, MouseButton.Left);
                    Drag(canvas, 0.6, 0.65);
                    break;
                case "selection-rounded":
                    // 400%: the default 16 px radius spans 64 screen pixels, the whole arc in view.
                    SelectThenZoomOnCorner(ToolId.MarqueeRoundedRect, 4.0);
                    break;
                case "readout-transform":
                {
                    await BeginFreeTransformAsync(state);
                    // A raster layer's frame is the whole canvas, so the handle is the document's bottom-right corner.
                    var (cornerX, cornerY) = CanvasFraction(workspace, canvas, workspace.ActiveDocument!.Surface.CanvasSize);
                    Press(canvas, cornerX, cornerY, MouseButton.Left);
                    Drag(canvas, cornerX - 0.09, cornerY - 0.09);
                    break;
                }
                case "readout-transform-move":
                {
                    await BeginFreeTransformAsync(state);
                    // Three quarters across and down the frame: inside it, clear of every handle.
                    var size = workspace.ActiveDocument!.Surface.CanvasSize;
                    var (insideX, insideY) = CanvasFraction(
                        workspace,
                        canvas,
                        new SizeI(size.Width * 3 / 4, size.Height * 3 / 4)
                    );
                    Press(canvas, insideX, insideY, MouseButton.Left);
                    Drag(canvas, insideX + 0.06, insideY - 0.04);
                    break;
                }
                case "readout-brush":
                    workspace.Tools.Select(ToolId.Brush);
                    HoldAlt();
                    Press(canvas, 0.5, 0.5, MouseButton.Right);
                    Drag(canvas, 0.56, 0.46);
                    break;
                case "brush-picker":
                    workspace.Tools.Select(ToolId.Brush);
                    ClickOn(canvas, 0.5, 0.5, MouseButton.Right);
                    _popupOpened = true;
                    break;
                case "clipping-overlay":
                    await EnterDevelopAsync();
                    await PushDevelopToClipAsync(state);
                    await workspace.Commands.InvokeAsync(CommandId.ToggleClippingOverlay);
                    _clippingOverlay = true;
                    break;
                case "clipping-map":
                {
                    await EnterDevelopAsync();
                    await WaitUntilAsync(() => Find(workspace.Panels.DevelopHost, "Whites") is not null, state);
                    var whites = Find(workspace.Panels.DevelopHost, "Whites")!;
                    ScrollIntoView(whites);
                    await Task.Delay(50);
                    _whitesDragged = true;
                    HoldAlt();
                    Press(whites, 0.5, 0.5, MouseButton.Left);
                    Drag(whites, 0.62, 0.5);
                    break;
                }
                case "command-search":
                    if (!workspace.Commands.CanExecute(CommandId.CommandSearch))
                        throw new InvalidOperationException($"{state}: the command search cannot open here.");
                    await workspace.Commands.InvokeAsync(CommandId.CommandSearch);
                    workspace.CommandSearch.Query = "cur";
                    break;
                case "context-bar":
                    workspace.Tools.Select(ToolId.MarqueeRect);
                    Press(canvas, 0.3, 0.3, MouseButton.Left);
                    Drag(canvas, 0.55, 0.55);
                    Release();
                    await WaitUntilAsync(() => Find(workspace.CanvasHost.Overlay, "context-bar") is { Visible: true }, state);
                    break;
                case "layouts-menu":
                {
                    var button =
                        Find(workspace.Options.Root, LayoutMenuView.ButtonName)
                        ?? throw new InvalidOperationException($"{state}: the strip has no layout button.");
                    ClickOn(button, 0.5, 0.5, MouseButton.Left);
                    _popupOpened = true;
                    break;
                }
                case "icon-strip":
                    workspace.ScreenMode = EditorScreenMode.PanelsAsIcons;
                    workspace.IconStrip.Toggle(PanelRegionView.LayersPanelId);
                    break;
                case "compare-split":
                    await EnterDevelopAsync();
                    workspace.ActiveDocument!.CompareView = DevelopCompareView.Split;
                    break;
                case "compare-side-by-side":
                    await EnterDevelopAsync();
                    workspace.ActiveDocument!.CompareView = DevelopCompareView.SideBySide;
                    break;
                case "operation-progress":
                    _progressCancel = new CancellationTokenSource();
                    _progress = workspace.Session.Operations.Begin("Export", _progressCancel, longRunning: true);
                    _progress.Report(new OperationProgress(0.42, "Encoding"));
                    await WaitUntilAsync(() => workspace.Session.Operations.Running.LastOrDefault()?.Fraction is not null, state);
                    break;
                default:
                    throw new ArgumentException($"Unknown state {state}.", nameof(state));
            }
        }

        // Every state starts from the same place, whichever ran before it.
        private async Task ResetViewStateAsync()
        {
            var workspace = _run.Workspace;
            Release();
            RestoreKeyboard();
            RestoreCursor();
            ReleaseProgress();
            if (_popupOpened)
            {
                SendKey(VkEscape);
                _popupOpened = false;
            }
            workspace.CommandSearch.Close();
            if (workspace.IconStrip.Flyout.IsOpen)
                workspace.IconStrip.Flyout.IsOpen = false;
            workspace.ScreenMode = EditorScreenMode.Standard;
            if (workspace.IsTransformLive)
                workspace.EndLiveTransform();
            if (_addedStroke)
            {
                _addedStroke = false;
                await workspace.Commands.InvokeAsync(CommandId.Undo);
            }
            RestoreBrush();
            if (_clippingOverlay && workspace.DevelopSessions.IsInSession)
                await workspace.Commands.InvokeAsync(CommandId.ToggleClippingOverlay);
            _clippingOverlay = false;
            await RestoreDevelopAsync();
            if (workspace.ActiveDocument is { } document)
                document.CompareView = DevelopCompareView.Single;
            if (workspace.Commands.CanExecute(CommandId.Deselect))
                await workspace.Commands.InvokeAsync(CommandId.Deselect);
            if (_viewBaseline is { } baseline)
            {
                if (baseline.WasFit)
                    workspace.Canvas.FitToWindow();
                else
                    workspace.Canvas.ApplyView(baseline.View);
            }
            _viewBaseline = null;
            SelectTopLayer();
        }

        private int HistoryIndex() => _run.Workspace.ActiveDocument!.Surface.History.Snapshot.CurrentIndex;

        private async Task UndoBackToAsync(int index)
        {
            for (int at = HistoryIndex(); at > index; at = HistoryIndex())
            {
                await _run.Workspace.Commands.InvokeAsync(CommandId.Undo);
                if (HistoryIndex() >= at)
                    break;
            }
        }

        // Undoing the Curves layer empties the layer selection, and only a document activation would restore it.
        private void SelectTopLayer()
        {
            var tree = _run.Workspace.Panels.LayersHost.Children.OfType<TreeView>().FirstOrDefault();
            if (tree is { SelectedNodes.Count: not 1, Nodes: [var top, ..] })
                tree.SelectedNode = top;
        }

        private BrushOptionsViewModel? BrushOptions => _run.Workspace.Tools.OptionsFor(ToolId.Brush) as BrushOptionsViewModel;

        private (double Size, double Hardness, double Opacity, double Flow)? BrushSnapshot() =>
            BrushOptions is { } brush ? (brush.Size, brush.Hardness, brush.Opacity, brush.Flow) : null;

        private void RestoreBrush()
        {
            if (_brushBaseline is not { } baseline || BrushOptions is not { } brush)
                return;
            brush.Size = baseline.Size;
            brush.Hardness = baseline.Hardness;
            brush.Opacity = baseline.Opacity;
            brush.Flow = baseline.Flow;
        }

        // The sample's channels span only 62..250, so nothing clips until the tone is pushed to both ends.
        private async Task PushDevelopToClipAsync(string state)
        {
            var workspace = _run.Workspace;
            await WaitUntilAsync(() => workspace.DevelopSessions.SessionFor(workspace.ActiveDocument!) is not null, state);
            var port = workspace.DevelopSessions.SessionFor(workspace.ActiveDocument!)!;
            _developBaseline = port.Current;
            await port.UpdateAsync(
                _developBaseline with
                {
                    Tone = _developBaseline.Tone with
                    {
                        ExposureEv = -0.4,
                        Contrast = 100,
                        Highlights = 100,
                        Shadows = -100,
                        Whites = 100,
                        Blacks = -100,
                    },
                    Presence = _developBaseline.Presence with { Dehaze = 100 },
                }
            );
        }

        private async Task RestoreDevelopAsync()
        {
            var workspace = _run.Workspace;
            if (!workspace.DevelopSessions.IsInSession)
            {
                _developBaseline = null;
                _whitesDragged = false;
                return;
            }
            if (_developBaseline is { } baseline && workspace.DevelopSessions.SessionFor(workspace.ActiveDocument!) is { } port)
                await port.UpdateAsync(baseline);
            if (_whitesDragged)
                workspace.DevelopSessions.ResetActive();
            _developBaseline = null;
            _whitesDragged = false;
        }

        private static void ScrollIntoView(Control target)
        {
            double y = 0;
            Control? node = target;
            for (; node is not null and not ScrollViewer; node = node.Parent)
                y += node.Y;
            if (node is ScrollViewer viewer)
                viewer.ScrollTo((int)Math.Round(y + viewer.ScrollY - 40));
        }

        private async Task EnterDevelopAsync()
        {
            var workspace = _run.Workspace;
            if (workspace.DevelopSessions.IsInSession)
                return;
            if (!workspace.Commands.CanExecute(CommandId.EnterDevelop))
                throw new InvalidOperationException("Enter Develop cannot run on the sample picture.");
            await workspace.Commands.InvokeAsync(CommandId.EnterDevelop);
        }

        private void ReleaseProgress()
        {
            _progress?.Dispose();
            _progress = null;
            _progressCancel?.Dispose();
            _progressCancel = null;
        }

        // ── Real input: window messages at a control's client position, routed as a person's pointer ──

        private void Press(Control target, double fx, double fy, MouseButton button)
        {
            var (x, y) = ClientPoint(target, target.Width * fx, target.Height * fy);
            Send(button == MouseButton.Right ? WmRButtonDown : WmLButtonDown, Flag(button), x, y);
            _held = (x, y, button);
        }

        // Two moves, so a gesture that waits for the system drag threshold sees it crossed.
        private void Drag(Control target, double fx, double fy)
        {
            if (_held is not { } held)
                return;
            var (x, y) = ClientPoint(target, target.Width * fx, target.Height * fy);
            Send(WmMouseMove, Flag(held.Button), (x + held.X) / 2, (y + held.Y) / 2);
            Send(WmMouseMove, Flag(held.Button), x, y);
            _held = (x, y, held.Button);
        }

        private void Release()
        {
            if (_held is not { } held)
                return;
            _held = null;
            Send(held.Button == MouseButton.Right ? WmRButtonUp : WmLButtonUp, 0, held.X, held.Y);
        }

        private void ClickOn(Control target, double fx, double fy, MouseButton button)
        {
            Press(target, fx, fy, button);
            Release();
        }

        private void ClickAt(Control target, int x, int y, MouseButton button)
        {
            var (cx, cy) = ClientPoint(target, x, y);
            Send(button == MouseButton.Right ? WmRButtonDown : WmLButtonDown, Flag(button), cx, cy);
            Send(button == MouseButton.Right ? WmRButtonUp : WmLButtonUp, 0, cx, cy);
        }

        // A document corner as fractions of the canvas control: the view maps to canvas pixels, which are DIPs times the scale.
        private (double X, double Y) CanvasFraction(ImageEditorWorkspace workspace, Control canvas, SizeI corner)
        {
            var physical = workspace.ActiveDocument!.View.DocumentToScreen(new PointD(corner.Width, corner.Height));
            double scale = _run.Window.DpiScale;
            return (physical.X / scale / canvas.Width, physical.Y / scale / canvas.Height);
        }

        // Control positions are relative to their parent, in DIPs; window messages take client pixels.
        private (int X, int Y) ClientPoint(Control target, double localX, double localY)
        {
            double x = localX;
            double y = localY;
            for (Control? node = target; node is not null and not Window; node = node.Parent)
            {
                x += node.X;
                y += node.Y;
            }
            double scale = _run.Window.DpiScale;
            return ((int)Math.Round(x * scale), (int)Math.Round(y * scale));
        }

        private static int Flag(MouseButton button) => button == MouseButton.Right ? MkRButton : MkLButton;

        // The window also re-reads the live cursor, so a drag is only stable with the cursor where the messages say.
        private void Send(uint message, int flags, int x, int y)
        {
            if (_placeCursor)
                PlaceCursor(x, y);
            SendMessageW(_run.Window.Handle, message, flags, (y << 16) | (x & 0xFFFF));
            // The capture window is hidden, so it is never under the cursor: the leave tracking the first move arms
            // is posted at once and would clear the canvas's pointer, and with it every readout plate.
            if (_placeCursor && message == WmMouseMove)
                while (PeekMessageW(out _, _run.Window.Handle, WmMouseLeave, WmMouseLeave, PmRemove)) { }
        }

        private void PlaceCursor(int x, int y)
        {
            var point = new ScreenPoint(x, y);
            if (!ClientToScreen(_run.Window.Handle, ref point))
                return;
            if (_savedCursor is null && GetCursorPos(out var original))
                _savedCursor = original;
            SetCursorPos(point.X, point.Y);
        }

        private void RestoreCursor()
        {
            if (_savedCursor is { } saved)
                SetCursorPos(saved.X, saved.Y);
            _savedCursor = null;
        }

        private void SendKey(int virtualKey)
        {
            SendMessageW(_run.Window.Handle, WmKeyDown, virtualKey, 1);
            SendMessageW(_run.Window.Handle, WmKeyUp, virtualKey, unchecked((int)0xC0000001));
        }

        // GetKeyState reads the thread's key state, so this is what every modifier probe on the UI thread sees.
        private void HoldAlt()
        {
            var keys = new byte[256];
            if (!GetKeyboardState(keys))
                return;
            _savedKeys = (byte[])keys.Clone();
            keys[VkMenu] = 0x80;
            SetKeyboardState(keys);
        }

        private void RestoreKeyboard()
        {
            if (_savedKeys is { } saved)
                SetKeyboardState(saved);
            _savedKeys = null;
        }

        private static Control? Find(Control root, string name)
        {
            if (root.Name == name)
                return root;
            if (root is ContainerControl container)
                foreach (var child in container.Children)
                    if (Find(child, name) is { } found)
                        return found;
            return null;
        }

        private static async Task WaitUntilAsync(Func<bool> condition, string state)
        {
            for (int i = 0; i < 40; i++)
            {
                if (condition())
                    return;
                await Task.Delay(50);
            }
            throw new InvalidOperationException($"{state} did not appear.");
        }

        [LibraryImport("user32.dll")]
        private static partial nint SendMessageW(nint hWnd, uint msg, nint wParam, nint lParam);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool GetKeyboardState([Out] byte[] keys);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool SetKeyboardState(byte[] keys);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool ClientToScreen(nint hWnd, ref ScreenPoint point);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool GetCursorPos(out ScreenPoint point);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool SetCursorPos(int x, int y);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool PeekMessageW(
            out NativeMessage message,
            nint hWnd,
            uint filterMin,
            uint filterMax,
            uint remove
        );

        [StructLayout(LayoutKind.Sequential)]
        private record struct ScreenPoint(int X, int Y);

        [StructLayout(LayoutKind.Sequential)]
        private record struct NativeMessage(
            nint Hwnd,
            uint Message,
            nint WParam,
            nint LParam,
            uint Time,
            ScreenPoint Point,
            uint Private
        );

        private static void Observe(Task task) =>
            task.ContinueWith(
                t => _ = t.Exception,
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted,
                TaskScheduler.Default
            );

        private static void CloseDialogs(Control root)
        {
            foreach (var dialog in OpenDialogs(root).ToArray())
                dialog.IsOpen = false;
        }

        private static IEnumerable<ModalDialog> OpenDialogs(Control control)
        {
            if (control is ModalDialog { IsOpen: true } dialog)
                yield return dialog;
            if (control is ContainerControl container)
                foreach (var child in container.Children)
                foreach (var found in OpenDialogs(child))
                    yield return found;
        }

        protected override void OnDisposing()
        {
            Release();
            RestoreKeyboard();
            RestoreCursor();
            ReleaseProgress();
            CloseDialogs(_run.Window);
            _run.Dispose();
            base.OnDisposing();
        }
    }
}
