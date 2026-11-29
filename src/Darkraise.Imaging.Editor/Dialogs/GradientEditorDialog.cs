namespace Darkraise.Imaging.Editor.Dialogs;

using Darkraise.Imaging.Editor.Controls;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// The gradient stop editor (FR-TOOL-06): the ramp, its two tracks of draggable stops, and fields for
/// whichever stop is selected.
///
/// <para><b>It edits a VALUE.</b> Nothing here issues a document command or touches a port — the dialog
/// hands back a <c>GradientStopModel</c> and the options strip stores it, so a gradient drag still
/// spends exactly the one undo step its commit already spends. That is also what lets every rule in
/// <see cref="GradientStopModel"/> be tested headlessly while this file stays chrome.</para>
/// </summary>
public static class GradientEditorDialog
{
    /// <summary>
    /// Shows the editor over <paramref name="host"/>, seeded with <paramref name="seed"/>, and completes
    /// with the edited model or null if it was cancelled.
    ///
    /// <para>The model is edited IN PLACE and only returned on OK, so a cancel has to hand back a
    /// discardable copy rather than the caller's own object — which is why the seed is cloned on the way
    /// in through its stop lists rather than aliased.</para>
    /// </summary>
    public static Task<GradientStopModel?> EditAsync(
        ContainerControl host,
        GradientStopModel seed,
        CancellationToken ct = default
    )
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(seed);

        var working = Clone(seed);
        var tcs = new TaskCompletionSource<GradientStopModel?>(TaskCreationOptions.RunContinuationsAsynchronously);
        GradientStopModel? captured = null;

        Button? cancelButton = null;
        var dialog = new PromptDialog(() => cancelButton)
        {
            Title = "Gradient Editor",
            Dismissible = true,
            ScrimCloses = () => false,
            ShowCloseButton = true,
            CardWidth = 420,
        };

        var strip = new GradientStopStrip { Model = working, Width = EditorMetrics.GradientStripWidth };

        var positionInput = new ValueField(ValueFormat.Percent, fill: true)
        {
            Name = "position",
            ShowStepper = true,
            Min = 0,
            Max = 100,
            Value = 0,
        };
        var midpointInput = new ValueField(ValueFormat.Percent, fill: true)
        {
            Name = "midpoint",
            ShowStepper = true,
            Min = 1,
            Max = 99,
            Value = 50,
        };
        var colorPicker = new ColorPicker { Name = "stopColor" };
        var alphaInput = new ValueField(ValueFormat.Percent, fill: true)
        {
            Name = "alpha",
            ShowStepper = true,
            Min = 0,
            Max = 100,
            Value = 100,
        };

        // With the fields it applies rather than in the footer, whose buttons close the dialog.
        var apply = new Button { Text = "Apply to stop" };
        var applyRow = new Panel
        {
            Layout = new StackLayout(Orientation.Horizontal, ThemeManager.Current.SpacingSm) { Justify = StackJustify.End },
        };
        applyRow.Add(apply);

        var body = new Panel { Layout = new StackLayout(Orientation.Vertical, ThemeManager.Current.SpacingSm) };
        body.Add(strip);
        body.Add(new Field { Label = "Position", Input = positionInput });
        body.Add(new Field { Label = "Midpoint", Input = midpointInput });
        body.Add(new Field { Label = "Color", Input = colorPicker });
        body.Add(new Field { Label = "Opacity", Input = alphaInput });
        body.Add(applyRow);
        FormLayout.Apply(body);
        dialog.Content = body;

        // Fields follow the selection rather than the selection following the fields: the strip is the
        // primary way to work, and the numbers exist for the cases a drag cannot express exactly.
        void SyncFields()
        {
            if (strip.Selection is not { } id)
                return;
            if (strip.SelectionIsAlpha)
            {
                foreach (var stop in working.Alphas.Stops)
                    if (stop.Id == id)
                    {
                        positionInput.Value = stop.Position * 100;
                        midpointInput.Value = stop.Midpoint * 100;
                        alphaInput.Value = stop.Value * 100;
                    }
            }
            else
            {
                foreach (var stop in working.Colors.Stops)
                    if (stop.Id == id)
                    {
                        positionInput.Value = stop.Position * 100;
                        midpointInput.Value = stop.Midpoint * 100;
                        colorPicker.Value = new Color(stop.Value.R, stop.Value.G, stop.Value.B);
                    }
            }
        }

        strip.SelectionChanged += SyncFields;
        // A stop selected from the start, so every field opens filled rather than blank.
        strip.Select(working.Colors.Stops[0].Id);

        void ApplyFields()
        {
            if (strip.Selection is not { } id)
                return;
            if (strip.SelectionIsAlpha)
            {
                working.Alphas.Move(id, positionInput.Value / 100.0);
                working.Alphas.SetMidpoint(id, midpointInput.Value / 100.0);
                working.Alphas.SetValue(id, alphaInput.Value / 100.0);
            }
            else
            {
                working.Colors.Move(id, positionInput.Value / 100.0);
                working.Colors.SetMidpoint(id, midpointInput.Value / 100.0);
                var picked = colorPicker.Value;
                working.Colors.SetValue(id, new ColorRgba(picked.R, picked.G, picked.B, 255));
            }
            strip.Invalidate();
        }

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
        apply.Click += ApplyFields;
        cancel.Click += () => dialog.IsOpen = false;
        ok.Click += () =>
        {
            captured = working;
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

    /// <summary>
    /// A working copy, so Cancel really does discard. The tracks are rebuilt through
    /// <c>Reset</c> rather than the object being shared, which is the difference between a cancel that
    /// abandons an edit and one that has already applied it.
    /// </summary>
    internal static GradientStopModel Clone(GradientStopModel source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var first = source.Colors.Stops[0].Value;
        var last = source.Colors.Stops[^1].Value;
        var copy = new GradientStopModel(first, last);
        copy.Colors.Reset(source.Colors.Stops.Select(s => (s.Position, s.Value, s.Midpoint)));
        copy.Alphas.Reset(source.Alphas.Stops.Select(s => (s.Position, s.Value, s.Midpoint)));
        return copy;
    }

    /// <inheritdoc cref="RotateArbitraryDialog"/>
    private sealed class PromptDialog(Func<Button?> getCancelButton) : ModalDialog
    {
        protected override Control? GetInitialFocus() => getCancelButton();
    }
}
