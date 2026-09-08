namespace Darkraise.Win32UI.Core;

using System.Buffers;
using System.Text;
using Darkraise.Win32UI.Controls;

internal sealed partial class InputRouter
{
    internal Control? NativeInputTarget =>
        _openOverlays.Count == 0 && FocusedControl is { Enabled: true, IsDisposed: false, CapturesNativeInput: true } target
            ? target
            : null;

    internal bool HandleNativeKey(in NativeKeyEvent key)
    {
        if (NativeInputTarget is not { } target)
            return false;
        _lastInputWasKeyboard = true;
        if (key.EventId <= 0 || key.VirtualKey is < 0 or > 255 || (key.Modifiers & ~255) != 0 || !ValidText(key.AssociatedText))
        {
            target.OnNativeInputRejected();
            return true;
        }
        target.OnNativeKey(in key);
        return true;
    }

    internal bool HandleTextInput(TextInputEvent text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (NativeInputTarget is not { } target)
            return false;
        if (!ValidText(text.Text) || text.CaretOffset < 0 || text.CaretOffset > text.Text.Length)
        {
            target.OnNativeInputRejected();
            return true;
        }
        target.OnTextInput(text);
        return true;
    }

    private static bool ValidText(string? text)
    {
        if (text is null || text.Length > 4096)
            return false;
        var remaining = text.AsSpan();
        while (!remaining.IsEmpty)
        {
            if (Rune.DecodeFromUtf16(remaining, out _, out int consumed) != OperationStatus.Done)
                return false;
            remaining = remaining[consumed..];
        }
        return true;
    }
}
