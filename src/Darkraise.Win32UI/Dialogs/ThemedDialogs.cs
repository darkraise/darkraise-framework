namespace Darkraise.Win32UI.Dialogs;

using Darkraise.Dialogs;
using Darkraise.Win32UI.Controls;

/// <summary>
/// Public entry point for the framework's built-in themed dialogs (rendered with Win32UI
/// controls, matching the app theme) — message boxes, a text-input prompt, and file/folder
/// browsers. A synchronous, blocking-modal API mirroring the native dialog helpers, so it
/// drops into the same call sites. The dialog is modal to the current foreground window.
/// For the async, presentation-aware file dialogs (separate WindowDialog vs in-window overlay),
/// see <see cref="FileDialogs"/>.
/// </summary>
public static class ThemedDialogs
{
    /// <summary>
    /// Raised on the UI thread right after a blocking themed dialog is shown, before the user can answer.
    /// The argument is the dialog's window. Meant for automation and screenshots; a handler must not
    /// block.
    /// </summary>
    public static event Action<Window>? Shown;

    internal static void RaiseShown(Window dialog) => Shown?.Invoke(dialog);

    /// <summary>The four message entry points, so each one's defaults are testable without showing it.</summary>
    internal enum ThemedMessage
    {
        Info,
        Warning,
        Error,
        Confirm,
    }

    internal static WindowDialog BuildMessage(ThemedMessage kind, string message, string? title) =>
        kind switch
        {
            ThemedMessage.Info => MessageDialog.Build(message, title ?? "Information", DialogButtons.OK, MessageIcon.Information),
            ThemedMessage.Warning => MessageDialog.Build(message, title ?? "Warning", DialogButtons.OK, MessageIcon.Warning),
            ThemedMessage.Error => MessageDialog.Build(message, title ?? "Error", DialogButtons.OK, MessageIcon.Error),
            _ => MessageDialog.Build(message, title ?? "Confirm", DialogButtons.YesNo, MessageIcon.Question),
        };

    public static void Info(string message, string? title = null) => ShowMessage(ThemedMessage.Info, message, title);

    public static void Warning(string message, string? title = null) => ShowMessage(ThemedMessage.Warning, message, title);

    public static void Error(string message, string? title = null) => ShowMessage(ThemedMessage.Error, message, title);

    /// <summary>Yes/No confirmation. Returns true when the user chooses Yes.</summary>
    public static bool Confirm(string message, string? title = null) =>
        MessageDialog.IsYes(ShowMessage(ThemedMessage.Confirm, message, title));

    /// <summary>A confirmation whose buttons name the action, such as Replace and Cancel. Returns true when the user
    /// chooses <paramref name="confirmText"/>; Esc and the title-bar close answer false.</summary>
    public static bool Confirm(string message, string? title, string confirmText, string cancelText = "Cancel") =>
        DialogModalHost.Run(BuildConfirm(message, title, confirmText, cancelText), DialogModalHost.ActiveOwnerWindow())
            == DialogResult.OK;

    /// <summary>Shows a caller-built dialog as a blocking modal over the active window, as the built-in dialogs are
    /// shown, and returns its result once it closes.</summary>
    public static DialogResult ShowModal(WindowDialog dialog) => DialogModalHost.Run(dialog, DialogModalHost.ActiveOwnerWindow());

    internal static WindowDialog BuildConfirm(string message, string? title, string confirmText, string cancelText) =>
        new()
        {
            Title = title ?? "Confirm",
            Message = message,
            Buttons = DialogButtons.OKCancel,
            ConfirmText = confirmText,
            CancelText = cancelText,
        };

    /// <summary>Prompt for a single line of text. Returns null if cancelled.</summary>
    public static string? Prompt(string message, string? title = null, string? defaultValue = null) =>
        InputDialog.Show(message, title ?? "Input", defaultValue);

    /// <summary>Pick an existing file to open. Returns null if cancelled.</summary>
    public static string? OpenFile(string? title = null, string? filter = null, string? initialDir = null) =>
        RunPicker(FileBrowserMode.Open, title ?? "Open file", filter, initialDir, null, multiSelect: false).Path;

    /// <summary>Pick one or more existing files to open. Returns null if cancelled.</summary>
    public static IReadOnlyList<string>? OpenFiles(string? title = null, string? filter = null, string? initialDir = null) =>
        RunPicker(FileBrowserMode.Open, title ?? "Open files", filter, initialDir, null, multiSelect: true).Paths;

    /// <summary>Pick a destination path to save to. Returns null if cancelled.</summary>
    public static string? SaveFile(
        string? title = null,
        string? filter = null,
        string? initialDir = null,
        string? defaultName = null
    ) => RunPicker(FileBrowserMode.Save, title ?? "Save file", filter, initialDir, defaultName, multiSelect: false).Path;

    /// <summary>Pick a folder. Returns null if cancelled.</summary>
    public static string? SelectFolder(string? title = null, string? initialDir = null) =>
        RunPicker(FileBrowserMode.Folder, title ?? "Select folder", null, initialDir, null, multiSelect: false).Path;

    private static FilePicker RunPicker(
        FileBrowserMode mode,
        string title,
        string? filter,
        string? initialDir,
        string? defaultName,
        bool multiSelect
    )
    {
        var picker = FilePickerFactory.Create(mode, title, filter, initialDir, defaultName, multiSelect);
        DialogModalHost.Run(picker.Dialog, DialogModalHost.ActiveOwnerWindow(), picker.View.FocusList);
        return picker;
    }

    private static DialogResult ShowMessage(ThemedMessage kind, string message, string? title) =>
        DialogModalHost.Run(BuildMessage(kind, message, title), DialogModalHost.ActiveOwnerWindow());
}
