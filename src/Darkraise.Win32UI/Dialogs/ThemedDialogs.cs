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

    public static void Info(string message, string? title = null) =>
        ShowMessage(message, title ?? "Information", DialogButtons.OK, MessageIcon.Information);

    public static void Warning(string message, string? title = null) =>
        ShowMessage(message, title ?? "Warning", DialogButtons.OK, MessageIcon.Warning);

    public static void Error(string message, string? title = null) =>
        ShowMessage(message, title ?? "Error", DialogButtons.OK, MessageIcon.Error);

    /// <summary>Yes/No confirmation. Returns true when the user chooses Yes.</summary>
    public static bool Confirm(string message, string? title = null) =>
        new MessageDialog().Show(
            DialogModalHost.ActiveOwner(),
            message,
            title ?? "Confirm",
            DialogButtons.YesNo,
            MessageIcon.Question
        ) == DialogResult.Yes;

    /// <summary>Prompt for a single line of text. Returns null if cancelled.</summary>
    public static string? Prompt(string message, string? title = null, string? defaultValue = null) =>
        new InputDialog().Show(DialogModalHost.ActiveOwner(), message, title ?? "Input", defaultValue);

    /// <summary>Pick an existing file to open. Returns null if cancelled.</summary>
    public static string? OpenFile(string? title = null, string? filter = null, string? initialDir = null) =>
        new FileBrowserDialog().Show(
            DialogModalHost.ActiveOwner(),
            FileBrowserMode.Open,
            title ?? "Open file",
            filter,
            initialDir,
            null
        );

    /// <summary>Pick one or more existing files to open. Returns null if cancelled.</summary>
    public static IReadOnlyList<string>? OpenFiles(string? title = null, string? filter = null, string? initialDir = null) =>
        new FileBrowserDialog().ShowMany(DialogModalHost.ActiveOwner(), title ?? "Open files", filter, initialDir);

    /// <summary>Pick a destination path to save to. Returns null if cancelled.</summary>
    public static string? SaveFile(
        string? title = null,
        string? filter = null,
        string? initialDir = null,
        string? defaultName = null
    ) =>
        new FileBrowserDialog().Show(
            DialogModalHost.ActiveOwner(),
            FileBrowserMode.Save,
            title ?? "Save file",
            filter,
            initialDir,
            defaultName
        );

    /// <summary>Pick a folder. Returns null if cancelled.</summary>
    public static string? SelectFolder(string? title = null, string? initialDir = null) =>
        new FileBrowserDialog().Show(
            DialogModalHost.ActiveOwner(),
            FileBrowserMode.Folder,
            title ?? "Select folder",
            null,
            initialDir,
            null
        );

    private static void ShowMessage(string message, string title, DialogButtons buttons, MessageIcon icon) =>
        new MessageDialog().Show(DialogModalHost.ActiveOwner(), message, title, buttons, icon);
}
