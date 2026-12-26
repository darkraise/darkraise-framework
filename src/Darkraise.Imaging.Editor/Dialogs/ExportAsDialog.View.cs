using System.ComponentModel;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Editor;
using Darkraise.Imaging.Editor.Controls;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Resampling;
using Darkraise.Imaging.Transforms;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Imaging.Editor.Dialogs;

public static partial class ExportAsDialog
{
    private static readonly ExportResizeMode[] ResizeModes =
    [
        ExportResizeMode.None,
        ExportResizeMode.LongEdge,
        ExportResizeMode.Width,
        ExportResizeMode.Height,
        ExportResizeMode.Percent,
    ];

    private static readonly (ExportResizeMode Mode, string Label)[] ResizeModeLabels =
    [
        (ExportResizeMode.None, "No resize"),
        (ExportResizeMode.LongEdge, "Long edge"),
        (ExportResizeMode.Width, "Width"),
        (ExportResizeMode.Height, "Height"),
        (ExportResizeMode.Percent, "Percent"),
    ];

    private static readonly (ResampleFilter Filter, string Label)[] ResizeFilterLabels =
    [
        (ResampleFilter.Nearest, "Nearest"),
        (ResampleFilter.Bilinear, "Bilinear"),
        (ResampleFilter.Bicubic, "Bicubic"),
        (ResampleFilter.Lanczos3, "Lanczos3"),
    ];

    private static readonly (MetadataPolicy Policy, string Label)[] MetadataLabels =
    [
        (MetadataPolicy.Preserve, "Preserve metadata"),
        (MetadataPolicy.StripLocation, "Remove location"),
        (MetadataPolicy.CopyrightOnly, "Copyright and creator only"),
        (MetadataPolicy.StripAll, "Strip all metadata"),
    ];

    private static readonly (ExportColorMode Mode, string Label)[] ColorModeLabels =
    [
        (ExportColorMode.ConvertToSRgb, "Convert to sRGB"),
        (ExportColorMode.KeepWorkingProfile, "Keep working profile"),
    ];

    /// <summary>
    /// Builds a <see cref="ModalDialog"/> over <paramref name="vm"/> and completes when the file is
    /// written or the dialog is dismissed. Follows the hosting pattern darkfoto's <c>ChoicePromptDialog.AskAsync</c>
    /// established: one dialog instance, one <see cref="ModalDialog.Closed"/> handler that removes the
    /// dialog from <paramref name="host"/> (<see cref="ModalDialog.IsOpen"/> never does) and completes the
    /// task, and a cancellation registration added only after <c>IsOpen = true</c>.
    ///
    /// <para><paramref name="vm"/> is disposed on every close path — it owns the debounced estimate's
    /// cancellation lifetime.</para>
    /// </summary>
    public static Task<bool> ShowAsync(
        ContainerControl host,
        ExportAsViewModel vm,
        Func<string?, CancellationToken, Task<string?>> pickPath,
        Action<string> report,
        OperationTracker? operations = null,
        CancellationToken ct = default
    )
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(vm);

        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        bool captured = false;

        var dialog = new ModalDialog
        {
            Title = "Export As",
            Dismissible = true,
            ScrimCloses = () => false,
            ShowCloseButton = true,
            CardWidth = 440,
        };

        var optionsHost = new Panel();
        var estimateLabel = new Label { FontSizeKind = FontSize.Sm, TextColor = ThemeColor.Muted };
        var estimateButton = new Button { Text = "Estimate size", Visible = false };
        var messageLabel = new Label
        {
            FontSizeKind = FontSize.Sm,
            TextColor = ThemeColor.Muted,
            Wrap = true,
        };

        var presetCombo = new ComboBox();
        var presetNameInput = new TextBox();
        var savePresetButton = new Button { Text = "Save" };
        var deletePresetButton = new Button { Text = "Delete", Enabled = false };

        var formatCombo = new ComboBox();
        foreach (var option in vm.Formats)
            formatCombo.Items.Add(option.Label);

        var resizeModeCombo = new ComboBox();
        foreach (var (_, label) in ResizeModeLabels)
            resizeModeCombo.Items.Add(label);

        var resizeValueInput = new ValueField(ValueFormat.Pixels, fill: true)
        {
            ShowStepper = true,
            Min = 1,
            Max = 1_000_000,
        };
        var resizeFilterCombo = new ComboBox();
        foreach (var (_, label) in ResizeFilterLabels)
            resizeFilterCombo.Items.Add(label);
        // Hidden as whole rows, not as inputs: a hidden input inside a visible Field still costs the
        // form a row's gap.
        var resizeValueRow = new Field { Input = resizeValueInput };
        var resizeFilterRow = new Field { Input = resizeFilterCombo };

        var metadataCombo = new ComboBox();
        foreach (var (_, label) in MetadataLabels)
            metadataCombo.Items.Add(label);

        var colorModeCombo = new ComboBox();
        foreach (var (_, label) in ColorModeLabels)
            colorModeCombo.Items.Add(label);

        var cancelButton = new Button { Text = "Cancel" };
        var exportButton = new Button { Text = "Export", Variant = ButtonVariant.Primary };

        void SyncFormat() => formatCombo.SelectedIndex = vm.Formats.IndexOf(vm.Formats.First(f => f.FormatId == vm.Format));

        void SyncResize()
        {
            resizeModeCombo.SelectedIndex = Array.IndexOf(ResizeModes, vm.ResizeMode);
            resizeValueInput.ValueFormat = vm.ResizeMode == ExportResizeMode.Percent ? ValueFormat.Percent : ValueFormat.Pixels;
            resizeValueInput.Value = vm.ResizeValue;
            resizeValueRow.Visible = vm.ResizeMode != ExportResizeMode.None;
            resizeFilterCombo.SelectedIndex = Array.FindIndex(ResizeFilterLabels, x => x.Filter == vm.ResizeFilter);
            resizeFilterRow.Visible = vm.ResizeMode != ExportResizeMode.None;
        }

        void SyncMetadataAndColor()
        {
            metadataCombo.SelectedIndex = Array.FindIndex(MetadataLabels, x => x.Policy == vm.Metadata);
            colorModeCombo.SelectedIndex = Array.FindIndex(ColorModeLabels, x => x.Mode == vm.ColorMode);
        }

        void SyncEstimate()
        {
            estimateLabel.Text = vm.EstimatedBytes is { } bytes
                ? FormatBytes(bytes)
                : vm.FixedEstimateText ?? "Size not estimated";
            estimateButton.Visible = vm.EstimateNeedsConfirmation;
        }

        void SyncMessage() => messageLabel.Text = vm.Message;

        INotifyPropertyChanged? subscribedPane = null;
        void OnOptionsPanePropertyChanged(object? sender, PropertyChangedEventArgs e) => _ = vm.RequestEstimate();

        // The pane's own properties (JPEG quality, PNG alpha, ...) are set directly on the pane
        // view-model, bypassing ExportAsViewModel's setters entirely — Format is the only property
        // whose own setter re-requests an estimate. Without this subscription, editing a pane control
        // would leave EstimatedBytes stale for whatever the pane's ToFormatOptions() now produces.
        // Null until the body below is built; the first pane is aligned there, every later one here.
        Panel? formBody = null;

        void SyncOptionsPane()
        {
            if (subscribedPane is not null)
                subscribedPane.PropertyChanged -= OnOptionsPanePropertyChanged;
            foreach (var child in optionsHost.Children.ToArray())
                optionsHost.Remove(child);
            optionsHost.Add(BuildOptionsPaneView(vm.OptionsPane));
            // A new pane's fields join the dialog's one label column (v0.32, D72).
            if (formBody is not null)
                FormLayout.Apply(formBody);
            if (vm.OptionsPane is INotifyPropertyChanged notifier)
            {
                subscribedPane = notifier;
                notifier.PropertyChanged += OnOptionsPanePropertyChanged;
            }
        }

        void SyncExportButton() => exportButton.Enabled = vm.IsSelectedFormatSupported;

        // Rebuilds the whole item list rather than diffing it: Presets only changes on an explicit
        // Save/Delete click, never per keystroke, so a full rebuild costs nothing worth avoiding.
        void SyncPresets()
        {
            presetCombo.Items.Clear();
            presetCombo.Items.Add("Select preset...");
            foreach (var preset in vm.Presets)
                presetCombo.Items.Add(preset.Name);
            presetCombo.SelectedIndex = vm.SelectedPreset is { } selected ? vm.Presets.IndexOf(selected) + 1 : 0;
            deletePresetButton.Enabled = vm.SelectedPreset is not null;
        }

        // ApplyPreset changes Metadata, ColorMode and the resize trio directly, none of which the
        // format/resize/metadata combos re-sync from vm.PropertyChanged today (they are, up to this
        // point, mutated only by their own SelectionChanged handlers below) — so applying a preset must
        // re-run every Sync* by hand rather than rely on that subscription to catch up.
        void SyncAll()
        {
            SyncFormat();
            SyncResize();
            SyncMetadataAndColor();
            SyncEstimate();
            SyncMessage();
            SyncOptionsPane();
            SyncExportButton();
            SyncPresets();
        }

        SyncAll();

        vm.PropertyChanged += OnViewModelChanged;
        void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                case nameof(ExportAsViewModel.Format):
                    SyncFormat();
                    SyncExportButton();
                    break;
                case nameof(ExportAsViewModel.OptionsPane):
                    SyncOptionsPane();
                    break;
                case nameof(ExportAsViewModel.EstimatedBytes):
                case nameof(ExportAsViewModel.EstimateNeedsConfirmation):
                    SyncEstimate();
                    break;
                case nameof(ExportAsViewModel.Message):
                    SyncMessage();
                    break;
            }
        }

        formatCombo.SelectionChanged += index =>
        {
            if (index >= 0)
                vm.Format = vm.Formats[index].FormatId;
        };
        resizeModeCombo.SelectionChanged += index =>
        {
            if (index >= 0)
            {
                vm.ResizeMode = ResizeModes[index];
                SyncResize();
                _ = vm.RequestEstimate();
            }
        };
        resizeValueInput.ValueChanged += value =>
        {
            vm.ResizeValue = value;
            _ = vm.RequestEstimate();
        };
        resizeFilterCombo.SelectionChanged += index =>
        {
            if (index >= 0)
            {
                vm.ResizeFilter = ResizeFilterLabels[index].Filter;
                _ = vm.RequestEstimate();
            }
        };
        metadataCombo.SelectionChanged += index =>
        {
            if (index >= 0)
            {
                vm.Metadata = MetadataLabels[index].Policy;
                _ = vm.RequestEstimate();
            }
        };
        colorModeCombo.SelectionChanged += index =>
        {
            if (index >= 0)
            {
                vm.ColorMode = ColorModeLabels[index].Mode;
                _ = vm.RequestEstimate();
            }
        };
        estimateButton.Click += () => _ = vm.ForceEstimateAsync();

        presetCombo.SelectionChanged += index =>
        {
            if (index <= 0)
            {
                vm.SelectedPreset = null;
                deletePresetButton.Enabled = false;
                return;
            }
            var preset = vm.Presets[index - 1];
            vm.ApplyPreset(preset);
            presetNameInput.Text = preset.Name;
            SyncAll();
        };
        savePresetButton.Click += async () =>
        {
            string name = presetNameInput.Text.Trim();
            if (name.Length == 0)
                return;
            await vm.SavePresetAsync(name).ConfigureAwait(true);
            SyncAll();
        };
        deletePresetButton.Click += async () =>
        {
            if (vm.SelectedPreset is not { } selected)
                return;
            await vm.DeletePresetAsync(selected.Name).ConfigureAwait(true);
            presetNameInput.Text = "";
            SyncAll();
        };

        var body = new Panel { Layout = new StackLayout(Orientation.Vertical, ThemeManager.Current.SpacingSm) };
        body.Add(new Field { Label = "Preset", Input = presetCombo });
        // Labelled since v0.32: the tour found an unlabelled box here. A name prompt over this dialog
        // (spec §3.4) would be the first modal over a modal in darkfoto; recorded as a finding.
        // The name box takes what the two buttons leave, so it needs no width of its own.
        var presetButtons = new Inline { Gap = StackGap.Sm, Padding = new Padding(ThemeManager.Current.SpacingSm, 0, 0, 0) };
        presetButtons.Add(savePresetButton);
        presetButtons.Add(deletePresetButton);
        // The name box is added first so Tab reaches it before Save.
        var presetActions = new GridPanel();
        presetActions.AddRow(GridDefinition.Auto);
        presetActions.AddColumn(GridDefinition.Star());
        presetActions.AddColumn(GridDefinition.Auto);
        presetActions.Add(presetNameInput);
        presetActions.SetCell(presetNameInput, 0, 0);
        presetActions.Add(presetButtons);
        presetActions.SetCell(presetButtons, 0, 1);
        body.Add(new Field { Label = "Preset name", Input = presetActions });
        body.Add(new Field { Label = "Format", Input = formatCombo });
        body.Add(optionsHost);
        body.Add(new Field { Label = "Resize", Input = resizeModeCombo });
        body.Add(resizeValueRow);
        body.Add(resizeFilterRow);
        body.Add(new Field { Label = "Metadata", Input = metadataCombo });
        body.Add(new Field { Label = "Color", Input = colorModeCombo });
        body.Add(new Field { Input = messageLabel });
        FormLayout.Apply(body);
        formBody = body;
        // A scroll viewport, like Image Size's: a tall options pane must never be arranged under the
        // footer, which is the overlap the tour captured. HugContent keeps the card as short as its rows.
        var viewport = new ScrollViewer { HugContent = true };
        viewport.Add(body);
        dialog.Content = viewport;

        // The size estimate on the left of the footer, the buttons on the right (v0.32, §3.4).
        var buttons = new Inline { Gap = StackGap.Sm };
        buttons.Add(cancelButton);
        buttons.Add(exportButton);
        var estimate = new Inline { Gap = StackGap.Sm };
        estimate.Add(estimateLabel);
        estimate.Add(estimateButton);
        var footer = new DockPanel { LastChildFill = false };
        footer.Add(estimate);
        footer.SetDock(estimate, DockPosition.Left);
        footer.Add(buttons);
        footer.SetDock(buttons, DockPosition.Right);
        dialog.Footer = footer;

        cancelButton.Click += () => dialog.IsOpen = false;
        exportButton.Click += async () =>
        {
            dialog.IsBusy = true;
            exportButton.IsBusy = true;
            cancelButton.Enabled = false;
            bool wrote = await ExportAsync(vm, pickPath, report, operations, ct).ConfigureAwait(true);
            if (wrote)
            {
                // IsOpen = false can fire Closed synchronously (no live FrameScheduler yet, or
                // already invisible), which disposes this whole subtree — dialog, exportButton and
                // cancelButton included. Nothing may touch them after this point.
                captured = true;
                dialog.IsOpen = false;
                return;
            }
            dialog.IsBusy = false;
            exportButton.IsBusy = false;
            cancelButton.Enabled = true;
        };

        CancellationTokenRegistration reg = default;
        dialog.Closed += () =>
        {
            reg.Dispose();
            vm.PropertyChanged -= OnViewModelChanged;
            if (subscribedPane is not null)
                subscribedPane.PropertyChanged -= OnOptionsPanePropertyChanged;
            vm.Dispose();
            host.Remove(dialog); // one-shot: drop the overlay from the host's tree, disposing its subtree.
            tcs.TrySetResult(captured);
        };

        host.Add(dialog);
        dialog.IsOpen = true;
        // Registered only after IsOpen flips true: an already-cancelled ct fires its callback synchronously
        // inside Register, and the IsOpen setter's equal-value no-op would otherwise swallow it if this ran
        // first — the same already-cancelled-token ordering FileDialogs.ShowOverlay documents.
        if (ct.CanBeCanceled)
            reg = ct.Register(() => dialog.IsOpen = false);

        return tcs.Task;
    }

    private static string FormatBytes(long bytes)
    {
        const double Kb = 1024;
        const double Mb = Kb * 1024;
        return bytes switch
        {
            < (long)Kb => $"{bytes} B",
            < (long)Mb => $"{bytes / Kb:0.#} KB",
            _ => $"{bytes / Mb:0.#} MB",
        };
    }
}
