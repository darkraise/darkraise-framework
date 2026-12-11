namespace Darkraise.Imaging.Editor.Dialogs;

using System.ComponentModel;
using Darkraise.Imaging.Editor.Controls;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Resampling;
using Darkraise.Imaging.Transforms;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public static partial class ImageSizeDialog
{
    private static readonly (ResampleFilter Filter, string Label)[] FilterLabels =
    [
        (ResampleFilter.Nearest, "Nearest"),
        (ResampleFilter.Bilinear, "Bilinear"),
        (ResampleFilter.Bicubic, "Bicubic"),
        (ResampleFilter.Lanczos3, "Lanczos3"),
    ];

    /// <summary>
    /// Builds a <see cref="ModalDialog"/> over <paramref name="vm"/> and completes once OK applies every
    /// command <see cref="ApplyAsync"/> runs, or the dialog is dismissed. Follows the hosting pattern
    /// <see cref="ExportAsDialog.ShowAsync"/> established: one dialog instance, one
    /// <see cref="ModalDialog.Closed"/> handler that removes the dialog from <paramref name="host"/> and
    /// completes the task, and a cancellation registration added only after <c>IsOpen = true</c>.
    ///
    /// <para>Every field re-syncs from <paramref name="vm"/> on EVERY one of its PropertyChanged
    /// notifications, not just the property the edit targeted: <see cref="ImageSizeViewModel"/> raises
    /// its full property set from every setter — including a rejected or quantised edit that leaves the
    /// underlying pixels unchanged (its own remarks on <c>Ppi</c>) — specifically so a bound field can
    /// never keep showing a value the model does not hold. Typing "5.301" into a 300 PPI document's
    /// width field, which rounds to the same pixel count as "5.3", is exactly this case: the setter
    /// still raises, and this still overwrites the box with the canonical 5.3 rather than leaving the
    /// typed text sitting there.</para>
    /// </summary>
    public static Task<bool> ShowAsync(
        ContainerControl host,
        ImageSizeViewModel vm,
        ILayerEditPort edit,
        Action<string> report,
        CancellationToken ct = default
    )
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(vm);
        ArgumentNullException.ThrowIfNull(edit);

        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        bool captured = false;

        var dialog = new ModalDialog
        {
            Title = "Image Size",
            Dismissible = true,
            ScrimCloses = () => false,
            ShowCloseButton = true,
            CardWidth = 480,
        };

        var pixelWidthInput = new ValueField(ValueFormat.Pixels)
        {
            Name = "widthPx",
            ShowStepper = true,
            Min = 1,
            Width = EditorMetrics.DialogNumberWidth,
        };
        var pixelHeightInput = new ValueField(ValueFormat.Pixels)
        {
            Name = "heightPx",
            ShowStepper = true,
            Min = 1,
            Width = EditorMetrics.DialogNumberWidth,
        };
        // A link toggle between the two pixel fields (v0.32, §3.4), as the size dialogs of other editors
        // show it, rather than a check box on a row of its own.
        var constrainToggle = new Toggle { Name = "constrain", Icon = IconKind.Link };
        // Kept alive by the toggle itself: setting Target subscribes the tip to its hover events.
        _ = new Tooltip { Target = constrainToggle, Text = "Constrain proportions" };

        var unitCombo = new ComboBox { Width = EditorMetrics.DialogUnitWidth };
        unitCombo.Items.Add("Inches");
        unitCombo.Items.Add("Centimeters");

        // Two decimals shown, full precision kept (D73, B16): tabbing through never writes the rounding
        // back. Min 0.01 rather than 1, so a small print size is not clamped up; the view-model
        // validates ranges itself.
        var widthPhysicalInput = new ValueField(new ValueFormat("", 2))
        {
            Name = "widthPhysical",
            ShowStepper = true,
            Min = 0.01,
            Width = EditorMetrics.DialogNumberWidth,
        };
        var heightPhysicalInput = new ValueField(new ValueFormat("", 2))
        {
            Name = "heightPhysical",
            ShowStepper = true,
            Min = 0.01,
            Width = EditorMetrics.DialogNumberWidth,
        };
        var ppiInput = new ValueField(new ValueFormat("PPI", 0), fill: true)
        {
            Name = "ppi",
            ShowStepper = true,
            Min = 1,
        };
        var resampleCheckbox = new CheckBox { Text = "Resample image" };

        var filterCombo = new ComboBox();
        foreach (var (_, label) in FilterLabels)
            filterCombo.Items.Add(label);

        var messageLabel = new Label
        {
            FontSizeKind = FontSize.Sm,
            TextColor = ThemeColor.Destructive,
            Wrap = true,
        };

        var cancelButton = new Button { Text = "Cancel" };
        var okButton = new Button { Text = "OK", Variant = ButtonVariant.Primary };

        // View-local: which unit the two physical fields currently read/write. Not part of
        // ImageSizeViewModel — it exposes both WidthInches/HeightInches and WidthCentimetres/
        // HeightCentimetres as parallel projections over the same pixel-and-PPI state, and which one is
        // on screen is purely a display choice, so nothing here ever touches vm.
        bool useCentimetres = false;

        void SyncFields()
        {
            pixelWidthInput.Value = vm.PixelWidth;
            pixelHeightInput.Value = vm.PixelHeight;
            // The view-model already refuses a pixel edit while resampling is off (and reverts one made
            // before it was switched off) — this does not duplicate that guard, it just keeps the
            // refusal from being silent by disabling the fields it would refuse to move.
            pixelWidthInput.Enabled = vm.Resample;
            pixelHeightInput.Enabled = vm.Resample;

            constrainToggle.IsOn = vm.ConstrainProportions;

            widthPhysicalInput.Value = useCentimetres ? vm.WidthCentimetres : vm.WidthInches;
            heightPhysicalInput.Value = useCentimetres ? vm.HeightCentimetres : vm.HeightInches;

            ppiInput.Value = vm.Ppi;

            resampleCheckbox.IsChecked = vm.Resample;
            filterCombo.SelectedIndex = Array.FindIndex(FilterLabels, x => x.Filter == vm.Filter);
            // A filter only ever matters when a resize actually runs, which cannot happen with
            // resampling off — de-emphasise it alongside the pixel fields for the same reason.
            filterCombo.Enabled = vm.Resample;

            messageLabel.Text = vm.ValidationMessage ?? "";
            messageLabel.Visible = vm.ValidationMessage is not null;
            okButton.Enabled = vm.CanApply;
        }

        unitCombo.SelectedIndex = 0;
        SyncFields();

        vm.PropertyChanged += OnViewModelChanged;
        void OnViewModelChanged(object? sender, PropertyChangedEventArgs e) => SyncFields();

        // AwayFromZero matches ImageSizeViewModel's own ToPixels helper — a NumberInput commit is the
        // one other place (besides the physical-unit round-trip) a fractional value reaches a pixel
        // setter, and it should round the same way the model itself does.
        pixelWidthInput.ValueChanged += value => vm.PixelWidth = (int)Math.Round(value, MidpointRounding.AwayFromZero);
        pixelHeightInput.ValueChanged += value => vm.PixelHeight = (int)Math.Round(value, MidpointRounding.AwayFromZero);
        constrainToggle.IsOnChanged += value => vm.ConstrainProportions = value;
        unitCombo.SelectionChanged += index =>
        {
            // A display-only switch: nothing on vm changes, so nothing would call SyncFields for us.
            useCentimetres = index == 1;
            SyncFields();
        };
        widthPhysicalInput.ValueChanged += value =>
        {
            if (useCentimetres)
                vm.WidthCentimetres = value;
            else
                vm.WidthInches = value;
        };
        heightPhysicalInput.ValueChanged += value =>
        {
            if (useCentimetres)
                vm.HeightCentimetres = value;
            else
                vm.HeightInches = value;
        };
        ppiInput.ValueChanged += value => vm.Ppi = value;
        resampleCheckbox.CheckedChanged += value => vm.Resample = value;
        filterCombo.SelectionChanged += index =>
        {
            if (index >= 0)
                vm.Filter = FilterLabels[index].Filter;
        };

        var body = new Panel { Layout = new StackLayout(Orientation.Vertical, ThemeManager.Current.SpacingMd) };
        body.Add(
            new Field { Label = "Pixels", Input = FormLayout.Pair(pixelWidthInput, "×", pixelHeightInput, constrainToggle) }
        );
        body.Add(
            new Field { Label = "Print size", Input = FormLayout.Pair(widthPhysicalInput, "×", heightPhysicalInput, unitCombo) }
        );
        body.Add(new Field { Label = "Resolution", Input = ppiInput });
        body.Add(new Field { Input = resampleCheckbox });
        body.Add(new Field { Label = "Resample", Input = filterCombo });
        body.Add(new Field { Input = messageLabel });
        FormLayout.Apply(body);
        // ModalDialog sizes its card to the body and then caps it — 600 DIPs, and the host region less
        // a margin — but leaves ClipChildren false, so a body taller than that cap is arranged and
        // hit-tested PAST the card, beneath a footer that is a later sibling and therefore wins the hit
        // test. Nine rows exceed the cap in the region the shell leaves this dialog at ordinary window
        // sizes, which put "Resample image" and the filter combo it governs out of reach of both mouse
        // and keyboard. A scroll viewport scrolls the capped height instead of overflowing it, and
        // HugContent keeps it as short as its rows when they fit, rather than filling the window.
        var viewport = new ScrollViewer { HugContent = true };
        viewport.Add(body);
        dialog.Content = viewport;

        var footer = new Panel
        {
            Layout = new StackLayout(Orientation.Horizontal, ThemeManager.Current.SpacingSm)
            {
                Justify = StackJustify.End,
                Align = StackAlign.Center,
            },
        };
        footer.Add(cancelButton);
        footer.Add(okButton);
        dialog.Footer = footer;

        cancelButton.Click += () => dialog.IsOpen = false;
        okButton.Click += async () =>
        {
            dialog.IsBusy = true;
            okButton.IsBusy = true;
            cancelButton.Enabled = false;
            await ApplyAsync(vm, edit, report, ct).ConfigureAwait(true);
            // ApplyAsync never throws (every failure path reports and continues), so there is no
            // "keep the dialog open to retry" branch the way ExportAsDialog's exportButton.Click has —
            // OK always closes. IsOpen = false can fire Closed synchronously (ModalDialog's own
            // contract, see ExportAsDialog.View.cs's own remark), which disposes this whole subtree, so
            // nothing below may touch dialog/okButton/cancelButton again.
            captured = true;
            dialog.IsOpen = false;
        };

        CancellationTokenRegistration reg = default;
        dialog.Closed += () =>
        {
            reg.Dispose();
            vm.PropertyChanged -= OnViewModelChanged;
            host.Remove(dialog); // one-shot: drop the overlay from the host's tree, disposing its subtree.
            tcs.TrySetResult(captured);
        };

        host.Add(dialog);
        dialog.IsOpen = true;
        // Registered only after IsOpen flips true: an already-cancelled ct fires its callback
        // synchronously inside Register, and the IsOpen setter's equal-value no-op would otherwise
        // swallow it if this ran first — the same already-cancelled-token ordering
        // FileDialogs.ShowOverlay and ExportAsDialog.ShowAsync both document.
        if (ct.CanBeCanceled)
            reg = ct.Register(() => dialog.IsOpen = false);

        return tcs.Task;
    }
}
