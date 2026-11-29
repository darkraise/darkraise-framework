namespace Darkraise.Imaging.Editor.Dialogs;

using Darkraise.Imaging.Editor.Controls;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// <c>Edit ▸ Fill…</c> (FR-SEL-01): pick a source and an opacity, and the selection fills.
///
/// <para>One file, no view/view-model split, following <see cref="RotateArbitraryDialog"/> rather than
/// <see cref="CanvasSizeDialog"/>'s three-file family — and for the reason that dialog's own remarks
/// give: the split earns its keep when there is layout logic worth testing apart from the workflow, and
/// two inputs do not have any. <see cref="FillViewModel"/> exists anyway, because the part that IS worth
/// testing is which of three sources a colour resolves from, and a dialog cannot be tested
/// headlessly.</para>
/// </summary>
public static class FillDialog
{
    private static readonly (FillSource Source, string Label)[] Sources =
    [
        (FillSource.Foreground, "Foreground color"),
        (FillSource.Background, "Background color"),
        (FillSource.Custom, "Black"),
        (FillSource.ContentAware, "Content-Aware"),
    ];

    /// <summary>
    /// Shows the dialog over <paramref name="host"/> and completes with what to fill, or null if it was
    /// cancelled (Escape, the close button, a backdrop click, or Cancel).
    ///
    /// <para>The lifetime dance — one instance per call, removed from the host on Closed, and the
    /// cancellation registration added only AFTER <c>IsOpen = true</c> so an already-cancelled token is
    /// not swallowed by the setter's equal-value no-op — is <see cref="RotateArbitraryDialog"/>'s,
    /// unchanged.</para>
    /// </summary>
    public static Task<FillViewModel?> AskAsync(
        ContainerControl host,
        bool allowContentAware,
        bool lastSampleAllLayers,
        CancellationToken ct = default
    )
    {
        ArgumentNullException.ThrowIfNull(host);

        var tcs = new TaskCompletionSource<FillViewModel?>(TaskCreationOptions.RunContinuationsAsynchronously);
        FillViewModel? captured = null;

        Button? cancelButton = null;
        var dialog = new PromptDialog(() => cancelButton)
        {
            Title = "Fill",
            Dismissible = true,
            ScrimCloses = () => false,
            ShowCloseButton = true,
        };

        // Content-Aware is left out rather than greyed where it cannot run (in Develop); the row would
        // otherwise be a choice that only refuses after OK.
        var sources = allowContentAware ? Sources : Array.FindAll(Sources, s => s.Source != FillSource.ContentAware);
        var sourceCombo = new ComboBox { Name = "source" };
        foreach (var (_, label) in sources)
            sourceCombo.Items.Add(label);
        sourceCombo.SelectedIndex = 0;
        var sampleAll = new CheckBox
        {
            Name = "sampleAll",
            Text = "Sample All Layers",
            IsChecked = lastSampleAllLayers,
            Visible = false,
        };
        sourceCombo.SelectionChanged += i =>
            sampleAll.Visible = i >= 0 && i < sources.Length && sources[i].Source == FillSource.ContentAware;

        var opacityInput = new ValueField(ValueFormat.Percent, fill: true)
        {
            Name = "opacity",
            ShowStepper = true,
            Min = 0,
            Max = 100,
            Value = 100,
        };

        var body = new Panel { Layout = new StackLayout(Orientation.Vertical, ThemeManager.Current.SpacingSm) };
        body.Add(new Field { Label = "Use", Input = sourceCombo });
        body.Add(new Field { Input = sampleAll });
        body.Add(new Field { Label = "Opacity", Input = opacityInput });
        FormLayout.Apply(body);
        dialog.Content = body;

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
            int index = Math.Clamp(sourceCombo.SelectedIndex, 0, sources.Length - 1);
            captured = new FillViewModel
            {
                Source = sources[index].Source,
                Opacity = opacityInput.Value / 100.0,
                SampleAllLayers = sampleAll.IsChecked,
            };
            dialog.IsOpen = false;
        };
        footer.Add(cancel);
        footer.Add(ok);
        dialog.Footer = footer;
        cancelButton = cancel;

        CancellationTokenRegistration reg = default;
        dialog.Closed += () =>
        {
            reg.Dispose();
            host.Remove(dialog);
            tcs.TrySetResult(captured);
        };

        host.Add(dialog);
        dialog.IsOpen = true;
        if (ct.CanBeCanceled)
            reg = ct.Register(() => dialog.IsOpen = false);
        return tcs.Task;
    }

    /// <inheritdoc cref="RotateArbitraryDialog"/>
    private sealed class PromptDialog(Func<Button?> getCancelButton) : ModalDialog
    {
        protected override Control? GetInitialFocus() => getCancelButton();
    }
}
