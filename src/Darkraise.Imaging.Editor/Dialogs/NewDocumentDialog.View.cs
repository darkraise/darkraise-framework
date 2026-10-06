using Darkraise.Imaging.Color;

namespace Darkraise.Imaging.Editor.Dialogs;

using System.ComponentModel;
using Darkraise.Imaging.Editor.Controls;
using Darkraise.Imaging.Documents;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public static partial class NewDocumentDialog
{
    private static readonly (SizeUnit Unit, string Label)[] UnitLabels =
    [
        (SizeUnit.Pixels, "Pixels"),
        (SizeUnit.Inches, "Inches"),
        (SizeUnit.Centimeters, "Centimeters"),
    ];

    private static readonly (ColorDepth Depth, string Label)[] DepthLabels =
    [
        (ColorDepth.Bpc8, "8-bit"),
        (ColorDepth.Bpc16, "16-bit"),
    ];

    private static readonly ValueFormat PhysicalSize = new("", 2);

    private static readonly (BackgroundFillKind Kind, string Label)[] BackgroundLabels =
    [
        (BackgroundFillKind.White, "White"),
        (BackgroundFillKind.Transparent, "Transparent"),
        (BackgroundFillKind.Color, "Custom"),
    ];

    /// <summary>
    /// Builds a <see cref="ModalDialog"/> over <paramref name="vm"/> and completes once OK captures its
    /// current field values, or the dialog is dismissed. Follows the hosting pattern
    /// <see cref="ExportAsDialog.ShowAsync"/> and <see cref="ImageSizeDialog.ShowAsync"/> established: one
    /// dialog instance, one <see cref="ModalDialog.Closed"/> handler that removes the dialog from
    /// <paramref name="host"/> and completes the task, and a cancellation registration added only after
    /// <c>IsOpen = true</c>.
    ///
    /// <para>Unlike those two, OK here issues no command of its own — there is no existing document to
    /// act on. Accepting the dialog only reports <see langword="true"/>; the caller reads the entered
    /// values back off <paramref name="vm"/> through <see cref="NewDocumentViewModel.CreateSpec"/> and
    /// decides what to do with them, exactly as <c>RotateArbitraryDialog.AskAsync</c> hands its captured
    /// value back rather than acting on it itself.</para>
    ///
    /// <para>Every field re-syncs from <paramref name="vm"/> on EVERY one of its PropertyChanged
    /// notifications, mirroring <see cref="ImageSizeDialog.ShowAsync"/>'s own remarks: a bound field must
    /// never keep showing a value the model does not hold, including a rejected edit that leaves the
    /// underlying state unchanged.</para>
    /// </summary>
    public static Task<bool> ShowAsync(
        ContainerControl host,
        NewDocumentViewModel vm,
        CancellationToken ct = default
    )
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(vm);

        var tcs = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        bool captured = false;

        var dialog = new ModalDialog
        {
            Title = "New Document",
            Dismissible = true,
            ShowCloseButton = true,
            CardWidth = 480,
        };

        var presetCombo = new ComboBox { Name = "preset" };
        presetCombo.Items.Add("Select preset...");
        foreach (var preset in vm.Presets)
            presetCombo.Items.Add(preset.Name);

        var widthInput = new ValueField(ValueFormat.Plain)
        {
            Name = "width",
            Min = 1,
            Width = 96,
        };
        var heightInput = new ValueField(ValueFormat.Plain)
        {
            Name = "height",
            Min = 1,
            Width = 96,
        };
        var unitCombo = new ComboBox { Name = "unit", Width = 120 };
        foreach (var (_, label) in UnitLabels)
            unitCombo.Items.Add(label);
        var ppiInput = new ValueField(new ValueFormat("PPI"))
        {
            Name = "ppi",
            Min = 1,
            Width = 96,
        };

        var depthCombo = new ComboBox { Name = "depth" };
        foreach (var (_, label) in DepthLabels)
            depthCombo.Items.Add(label);

        var profileCombo = new ComboBox { Name = "profile" };
        foreach (var id in vm.Profiles)
            profileCombo.Items.Add(id.Name);
        // CanLoadIccProfile is permanently false this version (the dialog offers no .icc file, per
        // NewDocumentViewModel's own remarks) — set once rather than re-read every SyncFields, since
        // it can never change across this dialog's lifetime.
        var loadIccButton = new Button
        {
            Text = "Load .icc profile...",
            Enabled = vm.CanLoadIccProfile,
        };

        var backgroundCombo = new ComboBox { Name = "background" };
        foreach (var (_, label) in BackgroundLabels)
            backgroundCombo.Items.Add(label);
        var backgroundHex = new TextBox { Name = "backgroundHex", Width = 100 };

        var messageLabel = new Label
        {
            FontSizeKind = FontSize.Sm,
            TextColor = ThemeColor.Destructive,
            Wrap = true,
        };

        var cancelButton = new Button { Text = "Cancel" };
        var okButton = new Button { Text = "OK", Variant = ButtonVariant.Primary };

        // The hex field only ever reflects vm.Background when its Kind is already Custom — while White
        // or Transparent is selected, vm.Background.ColorBgra is meaningless (both are always 0) so the
        // box is left showing whatever custom colour was last chosen instead of decoding that zero.
        void SyncBackgroundHex()
        {
            bool custom = vm.Background.Kind == BackgroundFillKind.Color;
            backgroundHex.Enabled = custom;
            if (custom)
                backgroundHex.Text = ColorMath.ToHex(
                    DecomposeBackgroundColor(vm.Background.ColorBgra)
                );
        }

        void SyncFields()
        {
            // Whole pixels, or two decimals of a physical unit: 8.5 in must not read "9".
            var sizeFormat = vm.Unit == SizeUnit.Pixels ? ValueFormat.Plain : PhysicalSize;
            widthInput.ValueFormat = sizeFormat;
            heightInput.ValueFormat = sizeFormat;
            widthInput.Value = vm.Width;
            heightInput.Value = vm.Height;
            unitCombo.SelectedIndex = Array.FindIndex(UnitLabels, x => x.Unit == vm.Unit);
            ppiInput.Value = vm.Ppi;
            depthCombo.SelectedIndex = Array.FindIndex(DepthLabels, x => x.Depth == vm.Depth);
            profileCombo.SelectedIndex = vm.Profiles.IndexOf(vm.Profile);
            backgroundCombo.SelectedIndex = Array.FindIndex(
                BackgroundLabels,
                x => x.Kind == vm.Background.Kind
            );
            SyncBackgroundHex();
            // A preset is a one-shot action, not a persisted current choice — NewDocumentViewModel keeps
            // no "which preset" state, so nothing here would ever un-apply this snap-back correctly if it
            // tried to remember one instead.
            presetCombo.SelectedIndex = 0;

            messageLabel.Text = vm.ValidationMessage ?? "";
            messageLabel.Visible = vm.ValidationMessage is not null;
            okButton.Enabled = vm.CanCreate;
        }

        SyncFields();

        vm.PropertyChanged += OnViewModelChanged;
        void OnViewModelChanged(object? sender, PropertyChangedEventArgs e) => SyncFields();

        presetCombo.SelectionChanged += index =>
        {
            if (index > 0)
                vm.SelectPreset(vm.Presets[index - 1]);
        };
        widthInput.ValueChanged += value => vm.Width = value;
        heightInput.ValueChanged += value => vm.Height = value;
        unitCombo.SelectionChanged += index => vm.Unit = UnitLabels[index].Unit;
        ppiInput.ValueChanged += value => vm.Ppi = value;
        depthCombo.SelectionChanged += index => vm.Depth = DepthLabels[index].Depth;
        profileCombo.SelectionChanged += index => vm.Profile = vm.Profiles[index];
        backgroundCombo.SelectionChanged += index =>
        {
            vm.Background = BackgroundLabels[index].Kind switch
            {
                BackgroundFillKind.White => BackgroundFill.White,
                BackgroundFillKind.Transparent => BackgroundFill.Transparent,
                // Selecting Custom for the first time has no prior colour to keep, so this seeds opaque
                // white — a concrete, visible starting point rather than black falling out of a default.
                _ => vm.Background.Kind == BackgroundFillKind.Color
                    ? vm.Background
                    : BackgroundFill.Color(ComposeBackgroundColor(0xFF, 0xFF, 0xFF)),
            };
        };
        void CommitBackgroundHex()
        {
            if (
                ColorMath.NormalizeHex(backgroundHex.Text) is { } normalized
                && ColorMath.HexToColor(normalized) is { } color
            )
                vm.Background = BackgroundFill.Color(
                    ComposeBackgroundColor(color.R, color.G, color.B)
                );
            else
                SyncBackgroundHex(); // rejected edit: revert the box rather than leave garbage showing
        }
        backgroundHex.Submitted += CommitBackgroundHex;
        backgroundHex.FocusLost += CommitBackgroundHex;

        var body = new Panel
        {
            Layout = new StackLayout(Orientation.Vertical, ThemeManager.Current.SpacingMd),
        };
        body.Add(new Field { Label = "Preset", Input = presetCombo });
        body.Add(
            new Field
            {
                Label = "Size",
                Input = FormLayout.Pair(widthInput, "×", heightInput, unitCombo),
            }
        );
        body.Add(new Field { Label = "Resolution", Input = ppiInput });
        body.Add(new Field { Label = "Depth", Input = depthCombo });
        body.Add(new Field { Label = "Color profile", Input = profileCombo });
        body.Add(new Field { Input = loadIccButton });
        body.Add(new Field { Label = "Background", Input = backgroundCombo });
        body.Add(new Field { Label = "Custom color", Input = backgroundHex });
        body.Add(new Field { Input = messageLabel });
        FormLayout.Apply(body);
        // Mirrors ImageSizeDialog's own fix for the same defect: ModalDialog caps its card height but
        // leaves ClipChildren false, so a body taller than the cap is arranged and hit-tested past the
        // card, under the footer. Ten rows is enough to hit that at ordinary window sizes.
        var viewport = new ScrollViewer();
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
        okButton.Click += () =>
        {
            captured = true;
            dialog.IsOpen = false;
        };

        CancellationTokenRegistration reg = default;
        dialog.Closed += () =>
        {
            reg.Dispose();
            vm.PropertyChanged -= OnViewModelChanged;
            backgroundHex.Submitted -= CommitBackgroundHex;
            backgroundHex.FocusLost -= CommitBackgroundHex;
            host.Remove(dialog); // one-shot: drop the overlay from the host's tree, disposing its subtree.
            tcs.TrySetResult(captured);
        };

        host.Add(dialog);
        dialog.IsOpen = true;
        // Registered only after IsOpen flips true: an already-cancelled ct fires its callback
        // synchronously inside Register, and the IsOpen setter's equal-value no-op would otherwise
        // swallow it if this ran first — the same already-cancelled-token ordering ImageSizeDialog and
        // ExportAsDialog both document.
        if (ct.CanBeCanceled)
            reg = ct.Register(() => dialog.IsOpen = false);

        return tcs.Task;
    }
}
