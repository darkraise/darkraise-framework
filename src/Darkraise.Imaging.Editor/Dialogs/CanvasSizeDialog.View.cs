namespace Darkraise.Imaging.Editor.Dialogs;

using System.ComponentModel;
using Darkraise.Imaging.Editor.Controls;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Transforms.Commands;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public static partial class CanvasSizeDialog
{
    private static readonly (CanvasAnchor Anchor, string Label)[] AnchorLabels =
    [
        (CanvasAnchor.TopLeft, "Top left"),
        (CanvasAnchor.Top, "Top"),
        (CanvasAnchor.TopRight, "Top right"),
        (CanvasAnchor.Left, "Left"),
        (CanvasAnchor.Center, "Center"),
        (CanvasAnchor.Right, "Right"),
        (CanvasAnchor.BottomLeft, "Bottom left"),
        (CanvasAnchor.Bottom, "Bottom"),
        (CanvasAnchor.BottomRight, "Bottom right"),
    ];

    /// <summary>
    /// Builds a <see cref="ModalDialog"/> over <paramref name="vm"/> and completes once OK applies the
    /// command <see cref="ApplyAsync"/> runs, or the dialog is dismissed. Follows the hosting pattern
    /// <see cref="ImageSizeDialog.ShowAsync"/> established: one dialog instance, one
    /// <see cref="ModalDialog.Closed"/> handler that removes the dialog from <paramref name="host"/> and
    /// completes the task, and a cancellation registration added only after <c>IsOpen = true</c>.
    ///
    /// <para>Every field re-syncs from <paramref name="vm"/> on EVERY one of its PropertyChanged
    /// notifications, mirroring <see cref="ImageSizeDialog.ShowAsync"/>'s own remarks: a bound field must
    /// never keep showing a value the model does not hold.</para>
    /// </summary>
    public static Task<bool> ShowAsync(
        ContainerControl host,
        CanvasSizeViewModel vm,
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
            Title = "Canvas Size",
            Dismissible = true,
            ScrimCloses = () => false,
            ShowCloseButton = true,
            CardWidth = 480,
        };

        var widthInput = new ValueField(ValueFormat.Pixels)
        {
            Name = "width",
            ShowStepper = true,
            Min = 1,
            Width = EditorMetrics.DialogNumberWidth,
        };
        var heightInput = new ValueField(ValueFormat.Pixels)
        {
            Name = "height",
            ShowStepper = true,
            Min = 1,
            Width = EditorMetrics.DialogNumberWidth,
        };

        var anchorCombo = new ComboBox { Name = "anchor" };
        foreach (var (_, label) in AnchorLabels)
            anchorCombo.Items.Add(label);

        var fillExtensionCheckbox = new CheckBox { Name = "fillExtension", Text = "Fill extension with color" };
        var extensionColor = new ColorPicker { Name = "extensionColor" };

        var messageLabel = new Label
        {
            FontSizeKind = FontSize.Sm,
            TextColor = ThemeColor.Destructive,
            Wrap = true,
        };

        var cancelButton = new Button { Text = "Cancel" };
        var okButton = new Button { Text = "OK", Variant = ButtonVariant.Primary };

        void SyncFields()
        {
            widthInput.Value = vm.Width;
            heightInput.Value = vm.Height;
            anchorCombo.SelectedIndex = Array.FindIndex(AnchorLabels, x => x.Anchor == vm.Anchor);

            fillExtensionCheckbox.IsChecked = vm.FillExtension;
            // Shown whether or not the extension is filled, so the picker never opens blank; disabled
            // while it is not, because vm.ExtensionColor then reaches no command.
            extensionColor.Value = new Color(vm.ExtensionColor.R, vm.ExtensionColor.G, vm.ExtensionColor.B);
            extensionColor.Disabled = !vm.FillExtension;

            messageLabel.Text = vm.ValidationMessage ?? "";
            messageLabel.Visible = vm.ValidationMessage is not null;
            okButton.Enabled = vm.CanApply;
        }

        SyncFields();

        vm.PropertyChanged += OnViewModelChanged;
        void OnViewModelChanged(object? sender, PropertyChangedEventArgs e) => SyncFields();

        // AwayFromZero matches CanvasSizeViewModel's own pixel fields: a NumberInput commit is the one
        // place a fractional value reaches them.
        widthInput.ValueChanged += value => vm.Width = (int)Math.Round(value, MidpointRounding.AwayFromZero);
        heightInput.ValueChanged += value => vm.Height = (int)Math.Round(value, MidpointRounding.AwayFromZero);
        anchorCombo.SelectionChanged += index =>
        {
            if (index >= 0)
                vm.Anchor = AnchorLabels[index].Anchor;
        };
        fillExtensionCheckbox.CheckedChanged += value => vm.FillExtension = value;
        extensionColor.ValueChanged += c => vm.ExtensionColor = new ColorRgba(c.R, c.G, c.B, 255);

        var body = new Panel { Layout = new StackLayout(Orientation.Vertical, ThemeManager.Current.SpacingMd) };
        body.Add(new Field { Label = "Size", Input = FormLayout.Pair(widthInput, "×", heightInput) });
        body.Add(new Field { Label = "Anchor", Input = anchorCombo });
        body.Add(new Field { Input = fillExtensionCheckbox });
        body.Add(new Field { Label = "Extension color", Input = extensionColor });
        body.Add(new Field { Input = messageLabel });
        FormLayout.Apply(body);
        // Mirrors ImageSizeDialog's and NewDocumentDialog's own fix for the same defect: ModalDialog caps
        // its card height but leaves ClipChildren false, so a body taller than the cap is arranged and
        // hit-tested past the card, under the footer. HugContent keeps the card as short as its rows.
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
            // "keep the dialog open to retry" branch — OK always closes. IsOpen = false can fire Closed
            // synchronously (ModalDialog's own contract), so nothing below may touch
            // dialog/okButton/cancelButton again.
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
        // swallow it if this ran first — the same already-cancelled-token ordering ImageSizeDialog and
        // NewDocumentDialog both document.
        if (ct.CanBeCanceled)
            reg = ct.Register(() => dialog.IsOpen = false);

        return tcs.Task;
    }
}
