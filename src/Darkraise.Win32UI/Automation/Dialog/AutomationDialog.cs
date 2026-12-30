using System.ComponentModel;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using Darkraise.Win32UI.Core;

namespace Darkraise.Win32UI.Automation.Dialog;

/// <summary>
/// Static helpers for displaying native Win32 dialog boxes in automation scripts.
/// All dialogs are modal and block the calling thread until the user dismisses them.
/// Uses only BCL types and Win32 P/Invoke — zero third-party dependencies.
/// </summary>
public static class AutomationDialog
{
    // -------------------------------------------------------------------------
    // Message dialogs
    // -------------------------------------------------------------------------

    /// <summary>
    /// Displays a Win32 MessageBox and returns the button the user clicked.
    /// </summary>
    /// <param name="text">The message to display.</param>
    /// <param name="title">Caption of the dialog window. Defaults to an empty string.</param>
    /// <param name="buttons">Which buttons to show.</param>
    /// <param name="icon">Which icon to display.</param>
    public static DialogResult Show(
        string text,
        string? title = null,
        DialogButtons buttons = DialogButtons.Ok,
        DialogIcon icon = DialogIcon.None
    )
    {
        ArgumentNullException.ThrowIfNull(text);

        var uType = ToMbButtons(buttons) | ToMbIcon(icon);
        var raw = NativeMethods.MessageBoxW(nint.Zero, text, title, uType);
        return ToDialogResult(raw);
    }

    /// <summary>Displays a message with an OK button in a box that keeps its owner window waiting until it is closed.</summary>
    internal static void ShowOver(nint owner, string text, string title) => NativeMethods.MessageBoxW(owner, text, title, 0);

    // Whether the user chose OK rather than Cancel.
    internal static bool AskOver(nint owner, string text, string title) =>
        NativeMethods.MessageBoxW(owner, text, title, NativeMethods.MB_OKCANCEL) == NativeMethods.IDOK;

    /// <summary>
    /// Displays a Win32 MessageBox on a thread of its own and returns the button the user clicked, or closes the box
    /// when <paramref name="cancellationToken"/> is cancelled. Blocks the calling thread until one of the two happens.
    /// </summary>
    /// <param name="text">The message to display.</param>
    /// <param name="title">Caption of the dialog window; null for none.</param>
    /// <param name="buttons">Which buttons to show.</param>
    /// <param name="icon">Which icon to display.</param>
    /// <param name="cancellationToken">Closes the box when cancelled.</param>
    /// <exception cref="OperationCanceledException">
    /// The token was cancelled, before the box was shown or while it was open.
    /// </exception>
    public static DialogResult Show(
        string text,
        string? title,
        DialogButtons buttons,
        DialogIcon icon,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(text);
        cancellationToken.ThrowIfCancellationRequested();

        var uType = ToMbButtons(buttons) | ToMbIcon(icon);
        var raw = RunOnDialogThread(() => ShowMessageBoxUntilCancelled(text, title, uType, cancellationToken));
        cancellationToken.ThrowIfCancellationRequested();
        return ToDialogResult(raw);
    }

    /// <summary>
    /// Displays an error dialog with an OK button and the error icon.
    /// Returns the user's choice (always <see cref="DialogResult.Ok"/> for a single-button dialog).
    /// </summary>
    public static DialogResult ShowError(string text, string? title = null) =>
        Show(text, title ?? "Error", DialogButtons.Ok, DialogIcon.Error);

    /// <summary>
    /// Displays a warning dialog with an OK button and the warning icon.
    /// </summary>
    public static DialogResult ShowWarning(string text, string? title = null) =>
        Show(text, title ?? "Warning", DialogButtons.Ok, DialogIcon.Warning);

    /// <summary>
    /// Displays an informational dialog with an OK button and the information icon.
    /// </summary>
    public static DialogResult ShowInfo(string text, string? title = null) =>
        Show(text, title ?? "Information", DialogButtons.Ok, DialogIcon.Info);

    /// <summary>
    /// Displays a Yes/No question dialog with the question icon.
    /// Returns <see langword="true"/> if the user clicked Yes.
    /// </summary>
    public static bool ShowYesNo(string text, string? title = null) =>
        Show(text, title ?? "Question", DialogButtons.YesNo, DialogIcon.Question) == DialogResult.Yes;

    // -------------------------------------------------------------------------
    // Input dialog
    // -------------------------------------------------------------------------

    /// <summary>
    /// Shows a simple input prompt and returns the text entered by the user.
    /// Returns <see langword="null"/> if the user cancels or closes the dialog.
    /// </summary>
    /// <remarks>
    /// This implementation creates a minimal Win32 dialog window on a dedicated
    /// STA thread using CreateWindowExW so that it works without WinForms or WPF.
    /// </remarks>
    /// <exception cref="Win32Exception">The dialog could not be created; the message ends with Windows' reason.</exception>
    public static string? ShowInput(string prompt, string? title = null, string? defaultValue = null) =>
        ShowInput(prompt, title, defaultValue, CancellationToken.None);

    /// <summary>
    /// Shows a simple input prompt and returns the text entered by the user, or <see langword="null"/> if the user
    /// cancels or closes the dialog. The dialog closes when <paramref name="cancellationToken"/> is cancelled. Blocks
    /// the calling thread until the dialog is gone.
    /// The text box has the focus with its text selected; Enter accepts, or cancels on the Cancel button, and Escape
    /// cancels. The dialog follows the display scale of the monitor it is on, whatever the DPI awareness of the process.
    /// </summary>
    /// <param name="prompt">The prompt text.</param>
    /// <param name="title">Caption of the dialog window; null for "Input".</param>
    /// <param name="defaultValue">Text the input starts with, selected; null for none.</param>
    /// <param name="cancellationToken">Closes the dialog when cancelled.</param>
    /// <exception cref="OperationCanceledException">
    /// The token was cancelled, before the dialog was shown or while it was open.
    /// </exception>
    /// <exception cref="Win32Exception">The dialog could not be created; the message ends with Windows' reason.</exception>
    public static string? ShowInput(string prompt, string? title, string? defaultValue, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(prompt);
        cancellationToken.ThrowIfCancellationRequested();

        var result = RunOnDialogThread(() =>
            InputDialogHelper.Show(prompt, title ?? "Input", defaultValue ?? "", cancellationToken)
        );
        cancellationToken.ThrowIfCancellationRequested();
        return result;
    }

    // -------------------------------------------------------------------------
    // File dialogs
    // -------------------------------------------------------------------------

    /// <summary>
    /// Displays an Open File dialog and returns the path selected by the user,
    /// or <see langword="null"/> if the dialog was cancelled.
    /// </summary>
    /// <param name="title">Dialog title, or <see langword="null"/> for the default.</param>
    /// <param name="filter">
    /// File type filter in comdlg32 format, e.g. <c>"Text Files (*.txt)|*.txt|All Files (*.*)|*.*"</c>.
    /// Use the pipe character (<c>|</c>) as a separator; the method converts it to the required null
    /// character internally. Pass <see langword="null"/> to show all files.
    /// </param>
    /// <param name="initialDirectory">Initial directory, or <see langword="null"/> for the current directory.</param>
    public static string? ShowOpenFile(string? title = null, string? filter = null, string? initialDirectory = null)
    {
        var fileBuffer = new char[FileBufferSize];
        var ofn = BuildOpenFileName(title, filter, initialDirectory, fileBuffer);
        ofn.Flags |= NativeMethods.OFN_FILEMUSTEXIST | NativeMethods.OFN_PATHMUSTEXIST;

        if (!InvokeFileDialog(NativeMethods.GetOpenFileNameW, ref ofn, fileBuffer))
            return null;

        return new string(fileBuffer).TrimEnd('\0');
    }

    /// <summary>
    /// Displays a Save As File dialog and returns the path chosen by the user,
    /// or <see langword="null"/> if the dialog was cancelled.
    /// </summary>
    /// <param name="title">Dialog title, or <see langword="null"/> for the default.</param>
    /// <param name="filter">
    /// File type filter in comdlg32 format, e.g. <c>"Text Files (*.txt)|*.txt|All Files (*.*)|*.*"</c>.
    /// </param>
    /// <param name="initialDirectory">Initial directory, or <see langword="null"/>.</param>
    /// <param name="defaultFileName">Pre-filled file name in the dialog's name field, or <see langword="null"/>.</param>
    public static string? ShowSaveFile(
        string? title = null,
        string? filter = null,
        string? initialDirectory = null,
        string? defaultFileName = null
    )
    {
        return ShowSaveFileOver(0, title, filter, initialDirectory, defaultFileName);
    }

    /// <summary>The same over an owner window, which it keeps waiting until it is closed.</summary>
    internal static string? ShowSaveFileOver(
        nint owner,
        string? title,
        string? filter,
        string? initialDirectory,
        string? defaultFileName
    )
    {
        var fileBuffer = new char[FileBufferSize];

        // Pre-fill the buffer with the default file name so the dialog shows it.
        if (defaultFileName is { Length: > 0 })
        {
            var len = Math.Min(defaultFileName.Length, FileBufferSize - 1);
            defaultFileName.CopyTo(0, fileBuffer, 0, len);
        }

        var ofn = BuildOpenFileName(title, filter, initialDirectory, fileBuffer);
        ofn.HwndOwner = owner;
        ofn.Flags |= NativeMethods.OFN_OVERWRITEPROMPT | NativeMethods.OFN_PATHMUSTEXIST;

        if (!InvokeFileDialog(NativeMethods.GetSaveFileNameW, ref ofn, fileBuffer))
            return null;

        // A shorter path leaves the end of the suggested name behind it.
        return new string(fileBuffer, 0, Array.IndexOf(fileBuffer, '\0'));
    }

    /// <summary>
    /// Displays a folder browser dialog (SHBrowseForFolder) and returns the path
    /// of the folder selected by the user, or <see langword="null"/> if cancelled.
    /// </summary>
    /// <param name="title">Descriptive text shown above the folder tree.</param>
    /// <param name="initialDirectory">
    /// Path of the folder to be initially selected, or <see langword="null"/>.
    /// Note: the classic SHBrowseForFolder API does not support setting an initial
    /// directory directly; this parameter is stored but has no effect in the basic
    /// implementation. For a pre-selected folder, consider hooking BFFM_SETSELECTION.
    /// </param>
    public static string? ShowSelectFolder(string? title = null, string? initialDirectory = null)
    {
        var displayNameBuffer = new char[MaxPathLength];

        var bi = new BROWSEINFO
        {
            HwndOwner = nint.Zero,
            PidlRoot = nint.Zero,
            PszDisplayName = new string(displayNameBuffer),
            LpszTitle = title,
            UlFlags = NativeMethods.BIF_RETURNONLYFSDIRS | NativeMethods.BIF_NEWDIALOGSTYLE | NativeMethods.BIF_EDITBOX,
            LpfnCallback = nint.Zero,
            LParam = nint.Zero,
        };

        var pidl = NativeMethods.SHBrowseForFolderW(ref bi);
        if (pidl == nint.Zero)
            return null;

        try
        {
            var pathBuffer = new char[MaxPathLength];
            if (!NativeMethods.SHGetPathFromIDListW(pidl, pathBuffer))
                return null;

            return new string(pathBuffer).TrimEnd('\0');
        }
        finally
        {
            NativeMethods.CoTaskMemFree(pidl);
        }
    }

    // -------------------------------------------------------------------------
    // Multi-file open dialog
    // -------------------------------------------------------------------------

    /// <summary>
    /// Displays an Open File dialog that allows selecting multiple files.
    /// Returns an array of selected file paths, or null if cancelled.
    /// </summary>
    /// <param name="title">Dialog title.</param>
    /// <param name="filter">File type filter (pipe-separated).</param>
    /// <param name="initialDirectory">Initial directory.</param>
    public static string[]? ShowOpenFiles(string? title = null, string? filter = null, string? initialDirectory = null)
    {
        var fileBuffer = new char[FileBufferSize];
        var ofn = BuildOpenFileName(title, filter, initialDirectory, fileBuffer);
        ofn.Flags |= NativeMethods.OFN_FILEMUSTEXIST | NativeMethods.OFN_PATHMUSTEXIST | NativeMethods.OFN_ALLOWMULTISELECT;

        if (!InvokeFileDialog(NativeMethods.GetOpenFileNameW, ref ofn, fileBuffer))
            return null;

        var raw = new string(fileBuffer).TrimEnd('\0');

        // Multi-select: directory + null-separated file names
        // Single select: just the full path
        var parts = raw.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
            return null;
        if (parts.Length == 1)
            return parts; // single file selected

        // First part is the directory, rest are file names
        var directory = parts[0];
        var result = new string[parts.Length - 1];
        for (int i = 1; i < parts.Length; i++)
            result[i - 1] = Path.Combine(directory, parts[i]);

        return result;
    }

    // -------------------------------------------------------------------------
    // Color picker dialog
    // -------------------------------------------------------------------------

    /// <summary>
    /// Shows a color picker dialog.
    /// </summary>
    /// <param name="initialColor">Initial color as a BGR value.</param>
    /// <returns>Selected BGR color, or null if cancelled.</returns>
    public static uint? ShowColorPicker(uint initialColor = 0x000000)
    {
        var customColors = new int[16];
        var handle = GCHandle.Alloc(customColors, GCHandleType.Pinned);
        try
        {
            var cc = new CHOOSECOLOR
            {
                LStructSize = (uint)Marshal.SizeOf<CHOOSECOLOR>(),
                HwndOwner = nint.Zero,
                RgbResult = initialColor,
                LpCustColors = handle.AddrOfPinnedObject(),
                Flags = NativeMethods.CC_RGBINIT | NativeMethods.CC_FULLOPEN,
            };

            if (!NativeMethods.ChooseColorW(ref cc))
                return null;

            return cc.RgbResult;
        }
        finally
        {
            handle.Free();
        }
    }

    // -------------------------------------------------------------------------
    // Font chooser dialog
    // -------------------------------------------------------------------------

    /// <summary>
    /// Shows a font chooser dialog.
    /// </summary>
    /// <param name="initialFontName">Initial font name.</param>
    /// <param name="initialSize">Initial font size in points.</param>
    /// <returns>A <see cref="FontInfo"/> describing the chosen font, or null if cancelled.</returns>
    public static FontInfo? ShowFontChooser(string? initialFontName = null, int initialSize = 12)
    {
        var logFont = CreateInitialLogFont(initialFontName, initialSize);

        var handle = GCHandle.Alloc(logFont, GCHandleType.Pinned);
        try
        {
            var cf = new CHOOSEFONT
            {
                LStructSize = (uint)Marshal.SizeOf<CHOOSEFONT>(),
                HwndOwner = nint.Zero,
                LpLogFont = handle.AddrOfPinnedObject(),
                Flags = NativeMethods.CF_INITTOLOGFONTSTRUCT | NativeMethods.CF_SCREENFONTS | NativeMethods.CF_EFFECTS,
            };

            if (!NativeMethods.ChooseFontW(ref cf))
                return null;

            var chosen = Marshal.PtrToStructure<LOGFONT>(cf.LpLogFont);
            return new FontInfo(
                FaceNameOf(chosen),
                cf.IPointSize / 10,
                chosen.lfWeight >= 700,
                chosen.lfItalic != 0,
                cf.RgbColors
            );
        }
        finally
        {
            handle.Free();
        }
    }

    internal static unsafe LOGFONT CreateInitialLogFont(string? initialFontName, int initialSize)
    {
        var logFont = new LOGFONT { lfHeight = -initialSize }; // negative for point size
        var face = (initialFontName ?? "Segoe UI").AsSpan();
        // The face name buffer holds 31 characters and a terminator, as the ByValTStr field it replaced did.
        face[..Math.Min(face.Length, 31)].CopyTo(new Span<char>(logFont.lfFaceName, 32));
        return logFont;
    }

    internal static unsafe string FaceNameOf(LOGFONT logFont)
    {
        var name = new ReadOnlySpan<char>(logFont.lfFaceName, 32);
        var end = name.IndexOf('\0');
        return (end < 0 ? name : name[..end]).ToString();
    }

    // -------------------------------------------------------------------------
    // Private helpers
    // -------------------------------------------------------------------------

    /// <summary>How often an open token-aware dialog checks its token.</summary>
    internal const uint CancelPollMilliseconds = 50;

    static T RunOnDialogThread<T>(Func<T> show)
    {
        T result = default!;
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                result = show();
            }
            catch (Exception exception)
            {
                failure = ExceptionDispatchInfo.Capture(exception);
            }
        })
        {
            IsBackground = true,
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        failure?.Throw();
        return result;
    }

    // MessageBox offers no handle to close it by, and a box without a Cancel button ignores WM_CLOSE. A thread timer
    // runs inside the box's own modal loop instead, and WM_QUIT ends that loop whatever the buttons are; the box has
    // this thread to itself, so the quit ends nothing else.
    static int ShowMessageBoxUntilCancelled(string text, string? title, uint type, CancellationToken cancellationToken)
    {
        TimerProc poll = (_, _, _, _) =>
        {
            if (cancellationToken.IsCancellationRequested)
                NativeMethods.PostQuitMessage(0);
        };
        var timer = NativeMethods.SetTimer(0, 0, CancelPollMilliseconds, Marshal.GetFunctionPointerForDelegate(poll));
        if (timer == 0)
            throw new InvalidOperationException("SetTimer failed, so the message box could not be made cancellable.");
        try
        {
            return NativeMethods.MessageBoxW(nint.Zero, text, title, type);
        }
        finally
        {
            NativeMethods.KillTimer(0, timer);
            GC.KeepAlive(poll);
        }
    }

    const int FileBufferSize = 8192;
    const int MaxPathLength = 260;

    static OPENFILENAME BuildOpenFileName(string? title, string? filter, string? initialDirectory, char[] fileBuffer)
    {
        return new OPENFILENAME
        {
            StructSize = (uint)Marshal.SizeOf<OPENFILENAME>(),
            HwndOwner = nint.Zero,
            Filter = ConvertFilter(filter),
            FilterIndex = 1,
            MaxFile = (uint)fileBuffer.Length,
            InitialDir = initialDirectory,
            Title = title,
            Flags =
                NativeMethods.OFN_EXPLORER
                | NativeMethods.OFN_ENABLESIZING
                | NativeMethods.OFN_HIDEREADONLY
                | NativeMethods.OFN_NOCHANGEDIR,
        };
    }

    private delegate bool FileDialogInvoker(ref OPENFILENAME lpofn);

    /// <summary>
    /// The system writes the selected path into the native buffer behind
    /// <c>lpofn.File</c>, so the managed array must stay pinned for the whole call.
    /// </summary>
    private static bool InvokeFileDialog(FileDialogInvoker invoker, ref OPENFILENAME ofn, char[] fileBuffer)
    {
        var handle = GCHandle.Alloc(fileBuffer, GCHandleType.Pinned);
        try
        {
            ofn.File = handle.AddrOfPinnedObject();
            return invoker(ref ofn);
        }
        finally
        {
            handle.Free();
        }
    }

    /// <summary>
    /// Converts a pipe-separated filter string (e.g. "Text|*.txt|All|*.*")
    /// into the null-character-separated format required by comdlg32.
    /// Returns <see langword="null"/> when <paramref name="filter"/> is null or empty.
    /// </summary>
    static string? ConvertFilter(string? filter)
    {
        if (string.IsNullOrWhiteSpace(filter))
            return null;

        // Replace pipe separators with null chars; append a double-null terminator.
        return filter.Replace('|', '\0') + '\0';
    }

    static uint ToMbButtons(DialogButtons buttons) =>
        buttons switch
        {
            DialogButtons.Ok => NativeMethods.MB_OK,
            DialogButtons.OkCancel => NativeMethods.MB_OKCANCEL,
            DialogButtons.YesNo => NativeMethods.MB_YESNO,
            DialogButtons.YesNoCancel => NativeMethods.MB_YESNOCANCEL,
            DialogButtons.RetryCancel => NativeMethods.MB_RETRYCANCEL,
            DialogButtons.AbortRetryIgnore => NativeMethods.MB_ABORTRETRYIGNORE,
            _ => NativeMethods.MB_OK,
        };

    static uint ToMbIcon(DialogIcon icon) =>
        icon switch
        {
            DialogIcon.Info => NativeMethods.MB_ICONINFORMATION,
            DialogIcon.Warning => NativeMethods.MB_ICONWARNING,
            DialogIcon.Error => NativeMethods.MB_ICONERROR,
            DialogIcon.Question => NativeMethods.MB_ICONQUESTION,
            _ => 0u,
        };

    static DialogResult ToDialogResult(int raw) =>
        raw switch
        {
            NativeMethods.IDOK => DialogResult.Ok,
            NativeMethods.IDCANCEL => DialogResult.Cancel,
            NativeMethods.IDYES => DialogResult.Yes,
            NativeMethods.IDNO => DialogResult.No,
            NativeMethods.IDRETRY => DialogResult.Retry,
            NativeMethods.IDABORT => DialogResult.Abort,
            NativeMethods.IDIGNORE => DialogResult.Ignore,
            _ => DialogResult.None,
        };
}

// ---------------------------------------------------------------------------
// Enumerations
// ---------------------------------------------------------------------------

/// <summary>Identifies the button clicked by the user in a dialog.</summary>
public enum DialogResult
{
    /// <summary>No result (dialog closed programmatically or an error occurred).</summary>
    None,

    /// <summary>The user clicked the OK button.</summary>
    Ok,

    /// <summary>The user clicked the Cancel button.</summary>
    Cancel,

    /// <summary>The user clicked the Yes button.</summary>
    Yes,

    /// <summary>The user clicked the No button.</summary>
    No,

    /// <summary>The user clicked the Retry button.</summary>
    Retry,

    /// <summary>The user clicked the Abort button.</summary>
    Abort,

    /// <summary>The user clicked the Ignore button.</summary>
    Ignore,
}

/// <summary>
/// Button sets for the native MessageBox, converted to MB_* flags by <c>ToMbButtons</c>.
/// <para>Not to be confused with <c>Darkraise.Dialogs.DialogButtons</c>, the themed-dialog preset.
/// This one has members the themed dialogs cannot render, and its members do NOT share the native
/// MB_* ordering — the conversion is an explicit switch for exactly that reason.</para>
/// </summary>
public enum DialogButtons
{
    /// <summary>OK button only.</summary>
    Ok,

    /// <summary>OK and Cancel buttons.</summary>
    OkCancel,

    /// <summary>Yes and No buttons.</summary>
    YesNo,

    /// <summary>Yes, No, and Cancel buttons.</summary>
    YesNoCancel,

    /// <summary>Retry and Cancel buttons.</summary>
    RetryCancel,

    /// <summary>Abort, Retry, and Ignore buttons.</summary>
    AbortRetryIgnore,
}

/// <summary>Specifies the icon displayed in a message dialog.</summary>
public enum DialogIcon
{
    /// <summary>No icon.</summary>
    None,

    /// <summary>Information icon (blue circle with an 'i').</summary>
    Info,

    /// <summary>Warning icon (yellow triangle with an exclamation mark).</summary>
    Warning,

    /// <summary>Error icon (red circle with an 'X').</summary>
    Error,

    /// <summary>Question icon (blue circle with a '?').</summary>
    Question,
}

/// <summary>Describes a font selected by the font chooser dialog.</summary>
/// <param name="Name">Font family name.</param>
/// <param name="Size">Font size in points.</param>
/// <param name="Bold">Whether the font is bold.</param>
/// <param name="Italic">Whether the font is italic.</param>
/// <param name="Color">Font color as a BGR value.</param>
public record FontInfo(string Name, int Size, bool Bold, bool Italic, uint Color);
