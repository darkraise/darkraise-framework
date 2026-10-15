namespace Darkraise.Win32UIDemo.Demos;

using Darkraise.Imaging.Editor;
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
internal static class ImageEditorSurfacesDemo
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

    private sealed class SurfacesFrame : LPC.StackPanel, ICaptureStates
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

        private readonly ImageEditorDemos.EditorRun _run;
        private readonly Label _status;
        private readonly Collapsible[] _groups;
        private readonly bool[] _initiallyOpen;
        private readonly bool _paneInitiallyOpen;
        private bool _addedCurvesLayer;

        public SurfacesFrame()
        {
            Gap = LPC.StackGap.Sm;
            States =
            [
                .. Enum.GetValues<ToolId>().Select(tool => "strip-" + tool),
                .. DialogNames.Select(dialog => "dialog-" + dialog),
                .. PanelNames.Select(panel => "panel-" + panel),
                CurvesProperties,
            ];

            var picker = new ComboBox { Width = 240 };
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

        public async Task EnterAsync(string state)
        {
            await _run.Opened;
            CloseDialogs(_run.Window);
            var workspace = _run.Workspace;
            // The Curves state's layer is taken back out, so every other state shows the sample as it opened.
            if (_addedCurvesLayer)
            {
                _addedCurvesLayer = false;
                await workspace.Commands.InvokeAsync(CommandId.Undo);
            }
            if (state != DevelopPanel && workspace.DevelopSessions.IsInSession)
                await workspace.Commands.InvokeAsync(CommandId.ExitDevelop);
            RestorePanels();
            workspace.Tools.Select(ToolId.Move);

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
                    if (!workspace.Commands.CanExecute(CommandId.EnterDevelop))
                        throw new InvalidOperationException("Enter Develop cannot run on the sample picture.");
                    await workspace.Commands.InvokeAsync(CommandId.EnterDevelop);
                    break;
                case "panel":
                    ShowPanel(parts[1]);
                    break;
                case "properties":
                    await workspace.Commands.InvokeAsync(CommandId.NewAdjustmentCurves);
                    _addedCurvesLayer = true;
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
            try
            {
                await EnterAsync(state);
                _status.Text = "";
            }
            catch (Exception ex)
            {
                _status.Text = ex.Message;
            }
        }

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
            CloseDialogs(_run.Window);
            _run.Dispose();
            base.OnDisposing();
        }
    }
}
