namespace Darkraise.Imaging.Editor.Dialogs;

using Darkraise.Imaging.Editor.Controls;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// The numeric prompt Image ▸ Rotate Canvas ▸ Arbitrary… needs (doc 08 §Rotate &amp; flip, arbitrary
/// angle). One field, no view-model — mirrors darkfoto's <c>ChoicePromptDialog</c>'s single-file shape
/// rather than <see cref="ImageSizeDialog"/>'s split workflow/view/view-model family, which a single
/// number does not need.
/// </summary>
public static class RotateArbitraryDialog
{
    /// <summary>
    /// Shows the prompt over <paramref name="host"/> and completes with the typed angle in degrees, or
    /// null if the dialog was cancelled (Escape, the close button, a backdrop click, or Cancel).
    ///
    /// <para>
    /// One dialog instance per call, closed and removed from <paramref name="host"/> the same way
    /// <c>ChoicePromptDialog.AskAsync</c> does, with the cancellation registration added only
    /// after <c>IsOpen = true</c> for the same already-cancelled-token ordering reason.
    /// </para>
    /// </summary>
    public static Task<double?> AskAsync(ContainerControl host, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(host);

        var tcs = new TaskCompletionSource<double?>(TaskCreationOptions.RunContinuationsAsynchronously);
        double? captured = null;

        Button? cancelButton = null;
        var dialog = new PromptDialog(() => cancelButton)
        {
            Title = "Rotate Canvas",
            Dismissible = true,
            ScrimCloses = () => false,
            ShowCloseButton = true,
        };

        var angleDial = new AngleSlider { Name = "angleDial", Compact = true };
        var angleInput = new ValueField(ValueFormat.Degrees, fill: true)
        {
            Name = "angle",
            ShowStepper = true,
            Value = 0,
        };
        // The dial normalises to [0, 360) and the field does not, so each echo is guarded: a typed -45
        // must stay -45 rather than come back from the dial as 315.
        bool syncing = false;
        angleDial.ValueChanged += degrees =>
        {
            if (syncing)
                return;
            syncing = true;
            try
            {
                angleInput.Value = degrees;
            }
            finally
            {
                syncing = false;
            }
        };
        angleInput.ValueChanged += value =>
        {
            if (syncing)
                return;
            syncing = true;
            try
            {
                angleDial.ValueDegrees = (float)value;
            }
            finally
            {
                syncing = false;
            }
        };
        // The field sits in a vertically centred column of its own: as a direct child of the row it would be
        // stretched to the dial's height.
        var fieldColumn = new Panel
        {
            Layout = new StackLayout(Orientation.Vertical, 0) { Justify = StackJustify.Center },
            Padding = new Padding(ThemeManager.Current.SpacingSm, 0, 0, 0),
        };
        fieldColumn.Add(angleInput);
        var angleRow = new DockPanel { LastChildFill = true };
        angleRow.Add(angleDial);
        angleRow.SetDock(angleDial, DockPosition.Left);
        angleRow.Add(fieldColumn);
        var angleField = new Field { Label = "Angle", Input = angleRow };
        FormLayout.Apply(angleField);
        dialog.Content = angleField;

        var footer = new Panel
        {
            Layout = new StackLayout(Orientation.Horizontal, ThemeManager.Current.SpacingSm)
            {
                Justify = StackJustify.End,
                Align = StackAlign.Center,
            },
        };
        var cancel = new Button { Text = "Cancel" };
        var ok = new Button { Text = "OK", Variant = ButtonVariant.Primary };
        cancel.Click += () => dialog.IsOpen = false;
        ok.Click += () =>
        {
            captured = angleInput.Value;
            dialog.IsOpen = false;
        };
        footer.Add(cancel);
        footer.Add(ok);
        dialog.Footer = footer;
        cancelButton = cancel;

        // The token closes via IsOpen=false (never Dispose), so Closed always fires and the task always
        // completes — mirroring ChoicePromptDialog.AskAsync's own remarks for the same shape.
        CancellationTokenRegistration reg = default;
        dialog.Closed += () =>
        {
            reg.Dispose();
            host.Remove(dialog); // one-shot: drop the overlay from the host's tree, disposing its subtree.
            tcs.TrySetResult(captured);
        };

        host.Add(dialog);
        dialog.IsOpen = true;
        // Registered only after IsOpen flips true: an already-cancelled ct fires its callback synchronously
        // inside Register, and the IsOpen setter's equal-value no-op would otherwise swallow it if this ran
        // first — the same already-cancelled-token ordering ChoicePromptDialog.AskAsync documents.
        if (ct.CanBeCanceled)
            reg = ct.Register(() => dialog.IsOpen = false);
        return tcs.Task;
    }

    /// <summary>Initial focus lands on Cancel, mirroring <c>ChoicePromptDialog</c>'s own prompt.</summary>
    private sealed class PromptDialog(Func<Button?> getCancelButton) : ModalDialog
    {
        protected override Control? GetInitialFocus() => getCancelButton();
    }
}
