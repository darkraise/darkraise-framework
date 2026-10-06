namespace Darkraise.Imaging.Editor.Dialogs;

using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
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
        var tcs = new TaskCompletionSource<GradientStopModel?>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        GradientStopModel? captured = null;

        Button? cancelButton = null;
        var dialog = new PromptDialog(() => cancelButton)
        {
            Title = "Gradient Editor",
            Dismissible = true,
            ShowCloseButton = true,
            CardWidth = 420,
        };

        var strip = new GradientStopStrip { Model = working, Width = 380 };

        var positionInput = new NumberInput
        {
            Name = "position",
            Min = 0,
            Max = 100,
            Value = 0,
        };
        var midpointInput = new NumberInput
        {
            Name = "midpoint",
            Min = 1,
            Max = 99,
            Value = 50,
        };
        var colorHex = new TextBox { Name = "colorHex", Width = 100 };
        var alphaInput = new NumberInput
        {
            Name = "alpha",
            Min = 0,
            Max = 100,
            Value = 100,
        };

        var body = new Panel
        {
            Layout = new StackLayout(Orientation.Vertical, ThemeManager.Current.SpacingSm),
        };
        body.Add(strip);
        body.Add(new Field { Label = "Position (%)", Input = positionInput });
        body.Add(new Field { Label = "Midpoint (%)", Input = midpointInput });
        body.Add(new Field { Label = "Colour (RRGGBB)", Input = colorHex });
        body.Add(new Field { Label = "Opacity (%)", Input = alphaInput });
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
                        colorHex.Text = $"{stop.Value.R:X2}{stop.Value.G:X2}{stop.Value.B:X2}";
                    }
            }
        }

        strip.SelectionChanged += SyncFields;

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
                if (TryParseHex(colorHex.Text, out var parsed))
                    working.Colors.SetValue(id, parsed);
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
        var apply = new Button { Text = "Apply to stop" };
        var cancel = new Button { Text = "Cancel" };
        var ok = new Button { Text = "OK", Variant = ButtonVariant.Primary };
        apply.Click += ApplyFields;
        cancel.Click += () => dialog.IsOpen = false;
        ok.Click += () =>
        {
            captured = working;
            dialog.IsOpen = false;
        };
        footer.Add(apply);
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

    internal static bool TryParseHex(string? text, out ColorRgba color)
    {
        color = default;
        if (text is null)
            return false;
        string trimmed = text.Trim().TrimStart('#');
        if (trimmed.Length != 6)
            return false;
        if (
            !byte.TryParse(
                trimmed.AsSpan(0, 2),
                System.Globalization.NumberStyles.HexNumber,
                System.Globalization.CultureInfo.InvariantCulture,
                out byte r
            )
            || !byte.TryParse(
                trimmed.AsSpan(2, 2),
                System.Globalization.NumberStyles.HexNumber,
                System.Globalization.CultureInfo.InvariantCulture,
                out byte g
            )
            || !byte.TryParse(
                trimmed.AsSpan(4, 2),
                System.Globalization.NumberStyles.HexNumber,
                System.Globalization.CultureInfo.InvariantCulture,
                out byte b
            )
        )
            return false;
        color = new ColorRgba(r, g, b, 255);
        return true;
    }

    /// <inheritdoc cref="RotateArbitraryDialog"/>
    private sealed class PromptDialog(Func<Button?> getCancelButton) : ModalDialog
    {
        protected override Control? GetInitialFocus() => getCancelButton();
    }
}
