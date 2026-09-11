namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;

public abstract partial class Control
{
    protected internal virtual bool CapturesNativeInput => false;

    protected internal virtual void OnNativeKey(in NativeKeyEvent key) { }

    protected internal virtual void OnTextInput(TextInputEvent text) { }

    protected internal virtual void OnNativeInputRejected() { }
}
