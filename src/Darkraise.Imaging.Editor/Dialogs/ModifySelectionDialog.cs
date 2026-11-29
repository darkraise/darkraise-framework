namespace Darkraise.Imaging.Editor.Dialogs;

using Darkraise.Imaging.Editor.Controls;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Selections;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>One Select ▸ Modify field: its dialog title, its label, its unit and the engine's range (ModifyOps).</summary>
public sealed record ModifyField(string Title, string Label, ValueFormat Format, double Min, double Max, double Initial);

/// <summary>Select ▸ Modify's one-field prompt, in <see cref="RotateArbitraryDialog"/>'s shape.</summary>
public static class ModifySelectionDialog
{
    public static ModifyField FieldFor(CommandId id) =>
        id switch
        {
            CommandId.FeatherSelection => new("Feather Selection", "Feather Radius", new ValueFormat("px", 1), 0.1, 1000, 2),
            CommandId.ExpandSelection => new("Expand Selection", "Expand By", ValueFormat.Pixels, 1, 500, 1),
            CommandId.ContractSelection => new("Contract Selection", "Contract By", ValueFormat.Pixels, 1, 500, 1),
            CommandId.BorderSelection => new("Border Selection", "Width", ValueFormat.Pixels, 1, 200, 10),
            CommandId.SmoothSelection => new("Smooth Selection", "Sample Radius", ValueFormat.Pixels, 1, 100, 2),
            _ => throw new ArgumentOutOfRangeException(nameof(id), id, "Not a Select ▸ Modify command."),
        };

    public static SelectionModification ModificationFor(CommandId id, double value) =>
        id switch
        {
            CommandId.FeatherSelection => new FeatherModification(value),
            CommandId.ExpandSelection => new ExpandModification((int)Math.Round(value)),
            CommandId.ContractSelection => new ContractModification((int)Math.Round(value)),
            CommandId.BorderSelection => new BorderModification((int)Math.Round(value)),
            CommandId.SmoothSelection => new SmoothModification((int)Math.Round(value)),
            _ => throw new ArgumentOutOfRangeException(nameof(id), id, "Not a Select ▸ Modify command."),
        };

    /// <summary>Completes with the typed value, or null for Cancel, Escape, the close button, a backdrop click or the token.</summary>
    public static Task<double?> AskAsync(ContainerControl host, ModifyField field, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(field);
        var tcs = new TaskCompletionSource<double?>(TaskCreationOptions.RunContinuationsAsynchronously);
        double? captured = null;

        Button? cancelButton = null;
        var dialog = new PromptDialog(() => cancelButton)
        {
            Title = field.Title,
            Dismissible = true,
            ScrimCloses = () => false,
            ShowCloseButton = true,
        };
        var input = new ValueField(field.Format, fill: true)
        {
            Name = "value",
            ShowStepper = true,
            Min = field.Min,
            Max = field.Max,
            Value = field.Initial,
        };
        var row = new Field { Label = field.Label, Input = input };
        FormLayout.Apply(row);
        dialog.Content = row;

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
            captured = input.Value;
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
        // After IsOpen, for the already-cancelled-token ordering RotateArbitraryDialog.AskAsync documents.
        if (ct.CanBeCanceled)
            reg = ct.Register(() => dialog.IsOpen = false);
        return tcs.Task;
    }

    private sealed class PromptDialog(Func<Button?> getCancelButton) : ModalDialog
    {
        protected override Control? GetInitialFocus() => getCancelButton();
    }
}
