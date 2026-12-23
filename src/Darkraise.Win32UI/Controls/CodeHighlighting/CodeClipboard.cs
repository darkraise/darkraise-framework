namespace Darkraise.Win32UI.Controls.CodeHighlighting;

using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Core;

/// <summary>The clipboard's text for the controls that copy or paste it themselves, through <see cref="Clipboard"/>.</summary>
internal static class CodeClipboard
{
    private const uint CF_UNICODETEXT = 13;

    /// <summary>Read Unicode text from the clipboard, or <c>null</c> when it holds no text or cannot be read.</summary>
    public static string? GetText() => HasText() && Clipboard.TryGetText(out var text) ? text : null;

    /// <summary>
    /// Whether the clipboard holds Unicode text. Asks for the format without opening the clipboard, so
    /// it takes no machine-global lock and is cheap enough to ask each time a menu opens. Text that is
    /// present but empty still answers true.
    /// </summary>
    public static bool HasText() => NativeMethods.IsClipboardFormatAvailable(CF_UNICODETEXT);

    /// <summary>Place <paramref name="text"/> on the clipboard as Unicode text. Returns true on success.</summary>
    /// <param name="text">The text to publish.</param>
    /// <param name="window">
    /// The window the control is in. With none (<see cref="IntPtr.Zero"/>) nothing is written, so a detached
    /// control never replaces the user's clipboard as a side effect.
    /// </param>
    public static bool SetText(string text, IntPtr window) => window != IntPtr.Zero && Clipboard.TrySetText(text ?? "");
}
