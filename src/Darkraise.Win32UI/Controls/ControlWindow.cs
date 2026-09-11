namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;

/// <summary>
/// Internal bridge between the internal <see cref="NativeWindow"/> and the public <see cref="Control"/>.
/// Routes WndProc messages from the Win32 window to the owning control.
/// </summary>
internal sealed class ControlWindow(Control owner) : NativeWindow
{
    internal Control Owner => owner;

    protected override IntPtr WndProc(uint msg, IntPtr wParam, IntPtr lParam) => owner.HandleMessage(msg, wParam, lParam);
}
