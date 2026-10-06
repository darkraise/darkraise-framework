namespace Darkraise.Imaging.Editor.Dialogs;

using System.ComponentModel;
using Darkraise.Imaging.Editor.Mvvm;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>One capture tick-box: a label and whether it starts checked.</summary>
public sealed record TextPromptOption(string Label, bool Checked);

/// <summary>
/// Headless state for <see cref="TextPromptDialog"/>. Rename and "Save current as..." both need to ask
/// for a name; the preset store already owns what makes a name legal (illegal characters, duplicates),
/// so <paramref name="validate"/> is supplied by the caller rather than re-implemented here — a second,
/// drifting copy of those rules is exactly what this type must not become.
/// </summary>
public sealed class TextPromptDialogViewModel : ObservableObject
{
    private readonly Func<string, string?> _validate;
    private string _text;
    private IReadOnlyList<TextPromptOption> _options = [];

    public TextPromptDialogViewModel(
        string title,
        string label,
        string initial,
        Func<string, string?> validate
    )
    {
        ArgumentNullException.ThrowIfNull(validate);
        Title = title;
        Label = label;
        _validate = validate;
        _text = initial ?? "";
        // Computed eagerly so a dialog opened with a pre-filled but invalid name (or the empty initial
        // Rename/Save-as both start from) already reports its error before the user types anything.
        Error = _validate(_text);
    }

    public string Title { get; }

    public string Label { get; }

    public string Text
    {
        get => _text;
        set
        {
            if (!Set(ref _text, value))
                return;
            Error = _validate(_text);
            Raise(nameof(Error));
            Raise(nameof(CanAccept));
        }
    }

    /// <summary>The validator's message, surfaced verbatim; <see langword="null"/> when the text is legal.</summary>
    public string? Error { get; private set; }

    public bool CanAccept => Error is null;

    public IReadOnlyList<TextPromptOption> Options => _options;

    public void SetOptions(IReadOnlyList<TextPromptOption> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
        Raise(nameof(Options));
    }
}

/// <summary>
/// A general-purpose name prompt: a label, a text box, an optional row of capture tick-boxes, an error
/// line, and OK/Cancel. Follows <see cref="ChoicePromptDialog"/>'s construction and view-model split —
/// no other in-tree dialog asks for free-form text, so this is the one place that idiom lives.
/// </summary>
public static class TextPromptDialog
{
    /// <summary>
    /// Shows the prompt over <paramref name="owner"/> and completes with <see langword="true"/> when OK
    /// is pressed, <see langword="false"/> on Cancel or dismissal (Escape, the close button, or a
    /// backdrop click). OK stays disabled while <see cref="TextPromptDialogViewModel.CanAccept"/> is
    /// false, mirroring <see cref="ChoicePromptDialog"/>'s one-dialog-instance, <c>Closed</c>-driven
    /// completion.
    ///
    /// <para>
    /// Unlike <see cref="ChoicePromptDialog"/>, <paramref name="vm"/> is caller-owned and outlives the
    /// dialog (Task 9 reads <c>vm.Options</c> after this awaits), so the view-driving
    /// <see cref="TextPromptDialogViewModel.PropertyChanged"/> subscription is detached in
    /// <see cref="ModalDialog.Closed"/> rather than left to leak <c>errorLabel</c>/<c>okButton</c> and
    /// everything they pin.
    /// </para>
    /// </summary>
    public static Task<bool> ShowAsync(Window owner, TextPromptDialogViewModel vm)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(vm);

        var tcs = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        bool captured = false;

        var dialog = new ModalDialog
        {
            Title = vm.Title,
            Dismissible = true,
            ShowCloseButton = true,
        };

        var errorLabel = new Label
        {
            FontSizeKind = FontSize.Sm,
            TextColor = ThemeColor.Destructive,
            Wrap = true,
            Text = vm.Error ?? "",
        };
        var textBox = new TextBox { Text = vm.Text };
        var okButton = new Button
        {
            Text = "OK",
            Variant = ButtonVariant.Primary,
            Enabled = vm.CanAccept,
        };
        var cancelButton = new Button { Text = "Cancel" };

        var body = new Panel
        {
            Layout = new StackLayout(Orientation.Vertical, ThemeManager.Current.SpacingMd),
        };
        body.Add(new Field { Label = vm.Label, Input = textBox });
        foreach (var option in vm.Options)
        {
            var checkBox = new CheckBox { Text = option.Label, IsChecked = option.Checked };
            checkBox.CheckedChanged += value =>
                vm.SetOptions(
                    vm.Options.Select(o => o.Label == option.Label ? o with { Checked = value } : o)
                        .ToList()
                );
            body.Add(new Field { Input = checkBox });
        }
        body.Add(new Field { Input = errorLabel });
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
        footer.Add(cancelButton);
        footer.Add(okButton);
        dialog.Footer = footer;

        textBox.TextChanged += text => vm.Text = text;
        void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                case nameof(TextPromptDialogViewModel.Error):
                    errorLabel.Text = vm.Error ?? "";
                    break;
                case nameof(TextPromptDialogViewModel.CanAccept):
                    okButton.Enabled = vm.CanAccept;
                    break;
            }
        }
        vm.PropertyChanged += OnViewModelChanged;

        cancelButton.Click += () => dialog.IsOpen = false;
        okButton.Click += () =>
        {
            if (!vm.CanAccept)
                return;
            captured = true;
            dialog.IsOpen = false;
        };

        dialog.Closed += () =>
        {
            vm.PropertyChanged -= OnViewModelChanged;
            owner.Remove(dialog); // one-shot: drop the overlay from the host's tree, disposing its subtree.
            tcs.TrySetResult(captured);
        };

        owner.Add(dialog);
        dialog.IsOpen = true;

        return tcs.Task;
    }
}
