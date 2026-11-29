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
/// so <c>validate</c> is supplied by the caller rather than re-implemented here — a second,
/// drifting copy of those rules is exactly what this type must not become.
/// </summary>
public sealed class TextPromptDialogViewModel : ObservableObject
{
    private readonly Func<string, string?> _validate;
    private string _text;
    private bool _showError;
    private IReadOnlyList<TextPromptOption> _options = [];

    public TextPromptDialogViewModel(string title, string label, string initial, Func<string, string?> validate)
    {
        ArgumentNullException.ThrowIfNull(validate);
        Title = title;
        Label = label;
        _validate = validate;
        _text = initial ?? "";
        Error = _validate(_text);
        // A pre-filled invalid name reports at once; an empty start stays quiet until the person edits it,
        // though it still cannot be accepted.
        _showError = _text.Length > 0;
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
            _showError = true;
            Raise(nameof(Error));
            Raise(nameof(ShownError));
            Raise(nameof(CanAccept));
        }
    }

    /// <summary>The validator's message, surfaced verbatim; <see langword="null"/> when the text is legal.</summary>
    public string? Error { get; private set; }

    /// <summary>The message the prompt shows: <see cref="Error"/>, held back while an empty starting name is unedited.</summary>
    public string? ShownError => _showError ? Error : null;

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
/// line, and OK/Cancel. Follows darkfoto's <c>ChoicePromptDialog</c>'s construction and view-model split —
/// no other in-tree dialog asks for free-form text, so this is the one place that idiom lives.
/// </summary>
public static class TextPromptDialog
{
    /// <summary>
    /// Shows the prompt over <paramref name="owner"/> and completes with <see langword="true"/> when OK
    /// is pressed, <see langword="false"/> on Cancel or dismissal (Escape, the close button, or a
    /// backdrop click). OK stays disabled while <see cref="TextPromptDialogViewModel.CanAccept"/> is
    /// false, mirroring <c>ChoicePromptDialog</c>'s one-dialog-instance, <c>Closed</c>-driven
    /// completion.
    ///
    /// <para>
    /// Unlike <c>ChoicePromptDialog</c>, <paramref name="vm"/> is caller-owned and outlives the
    /// dialog (its caller reads <c>vm.Options</c> after this awaits), so the view-driving
    /// <c>TextPromptDialogViewModel.PropertyChanged</c> subscription is detached in
    /// <see cref="ModalDialog.Closed"/> rather than left to leak <c>errorLabel</c>/<c>okButton</c> and
    /// everything they pin.
    /// </para>
    /// </summary>
    public static Task<bool> ShowAsync(Window owner, TextPromptDialogViewModel vm)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(vm);

        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        bool captured = false;

        var dialog = new ModalDialog
        {
            Title = vm.Title,
            Dismissible = true,
            ScrimCloses = () => false,
            ShowCloseButton = true,
        };

        var errorLabel = new Label
        {
            FontSizeKind = FontSize.Sm,
            TextColor = ThemeColor.Destructive,
            Wrap = true,
            Text = vm.ShownError ?? "",
        };
        var textBox = new TextBox { Text = vm.Text };
        var okButton = new Button
        {
            Text = "OK",
            Variant = ButtonVariant.Primary,
            Enabled = vm.CanAccept,
        };
        var cancelButton = new Button { Text = "Cancel" };

        var body = new Panel { Layout = new StackLayout(Orientation.Vertical, ThemeManager.Current.SpacingMd) };
        body.Add(new Field { Label = vm.Label, Input = textBox });
        foreach (var option in vm.Options)
        {
            var checkBox = new CheckBox { Text = option.Label, IsChecked = option.Checked };
            checkBox.CheckedChanged += value =>
                vm.SetOptions(vm.Options.Select(o => o.Label == option.Label ? o with { Checked = value } : o).ToList());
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
        dialog.DefaultButton = okButton;

        textBox.TextChanged += text => vm.Text = text;
        void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                case nameof(TextPromptDialogViewModel.ShownError):
                    errorLabel.Text = vm.ShownError ?? "";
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
