namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;

public partial class Window
{
    private IntPtr _deadKeyLayout;

    internal bool TryDispatchNativeKey(in MSG message)
    {
        if (message.message is not (0x100 or 0x101 or 0x104 or 0x105) || _inputRouter?.NativeInputTarget is not { } target)
            return false;

        // Packet input and IME processing carry committed text without a physical key identity.
        if ((int)message.wParam is 0xe5 or 0xe7)
        {
            NativeMethods.TranslateMessage(in message);
            return true;
        }
        long epoch = _nativeInputEpoch;
        if (!NativeKeyboardTranslation.TryResolve(in message, out var key))
        {
            target.OnNativeInputRejected();
            return true;
        }
        if (
            !key.Release
            && PreviewKeyDown?.Invoke(
                new KeyChord(key.VirtualKey, (key.Modifiers & 4) != 0, (key.Modifiers & 1) != 0, (key.Modifiers & 2) != 0)
            ) == true
        )
            return true;
        if (epoch != _nativeInputEpoch || !ReferenceEquals(target, _inputRouter.NativeInputTarget))
            return true;

        int repetitions = key.Release ? 1 : (int)(message.lParam.ToInt64() & 65535);
        if (repetitions is < 1 or > NativeInputBatch.MaximumMessages)
        {
            ResetNativeInput();
            target.OnNativeInputRejected();
            return true;
        }
        var batch = new NativeInputBatch(key, repetitions);
        if (
            !NativeKeyboardTranslation.TranslateCommitted(in message, batch)
            || !batch.TryComplete(out key, out repetitions)
            || epoch != _nativeInputEpoch
            || !ReferenceEquals(target, _inputRouter.NativeInputTarget)
        )
        {
            NativeKeyboardTranslation.ClearDeadKey(NativeMethods.GetKeyboardLayout(0));
            _deadKeyLayout = IntPtr.Zero;
            target.OnNativeInputRejected();
            return true;
        }
        string releasedText = key.Release ? key.AssociatedText : "";
        if (key.IsDeadKey)
            _deadKeyLayout = NativeMethods.GetKeyboardLayout(0);
        else if (key.AssociatedText.Length != 0)
            _deadKeyLayout = IntPtr.Zero;
        if (key.Release)
            key = key with { AssociatedText = "" };
        for (int index = 0; index < repetitions; index++)
        {
            if (epoch != _nativeInputEpoch || !ReferenceEquals(target, _inputRouter.NativeInputTarget))
                break;
            if (index != 0)
                key = key with { EventId = NativeKeyboardTranslation.NextEventId(), Repeat = true };
            _inputRouter.HandleNativeKey(in key);
        }
        if (releasedText.Length != 0 && epoch == _nativeInputEpoch && ReferenceEquals(target, _inputRouter.NativeInputTarget))
            _inputRouter.HandleTextInput(new TextInputEvent(releasedText, false, releasedText.Length, null));
        return true;
    }
}
