namespace Darkraise.Win32UI.Dialogs;

using Darkraise.Dialogs;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;

/// <summary>A file browser hosted in a <see cref="WindowDialog"/>, and what the user chose in it.</summary>
internal sealed class FilePicker(WindowDialog dialog, FileBrowserView view)
{
    public WindowDialog Dialog { get; } = dialog;

    public FileBrowserView View { get; } = view;

    /// <summary>Every chosen path, or null when the picker was cancelled or closed. Never empty.</summary>
    public IReadOnlyList<string>? Paths { get; set; }

    public string? Path => Paths is { Count: > 0 } paths ? paths[0] : null;
}

/// <summary>
/// Builds the window-hosted file picker. The async <see cref="FileDialogs"/> and the blocking
/// <see cref="ThemedDialogs"/> both use it, so the two presentations cannot drift apart.
/// </summary>
internal static class FilePickerFactory
{
    public static FilePicker Create(
        FileBrowserMode mode,
        string title,
        string? filter,
        string? initialDir,
        string? defaultName,
        bool multiSelect
    )
    {
        var view = new FileBrowserView(mode, filter, initialDir, defaultName, multiSelect);
        bool wide = mode != FileBrowserMode.Folder;
        view.Width = wide ? 1040 : 680; // wide enough (>= 640) for the three-pane preview layout
        view.Height = wide ? 660 : 540;

        var dialog = new WindowDialog
        {
            Title = title,
            Content = view,
            Buttons = null,
            Size = DialogSize.Auto,
            Resizable = true, // user-resizable; the minimum is pinned to this default size
            ContentPadding = new Padding(0), // edge-to-edge; the regions supply their own internal padding
            ShowFooterDivider = false, // FileBrowserView paints its own hairlines; a second one would double up
        };

        // The name first, as Windows' own file dialog does: a path can be typed at once. Without one, the first field.
        dialog.InitialFocusField = () => view.NameBox;

        var picker = new FilePicker(dialog, view);
        view.Confirmed += path =>
        {
            picker.Paths = [path];
            dialog.Close(DialogResult.OK);
        };
        // Both are wired on purpose: a multiSelect view confirms a highlighted set through ConfirmedMany
        // (never with an empty list), while activation and a typed path still raise Confirmed.
        view.ConfirmedMany += paths =>
        {
            picker.Paths = paths;
            dialog.Close(DialogResult.OK);
        };
        view.Cancelled += () =>
        {
            picker.Paths = null;
            dialog.Close(DialogResult.Cancel);
        };
        return picker;
    }
}
