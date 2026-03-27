namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public class Window : ContainerControl
{
    private const int CW_USEDEFAULT = unchecked((int)0x80000000);

    public string Title { get; set; } = "";
    public int MinWidth { get; set; }
    public int MinHeight { get; set; }

    protected override string GetWindowClassName() => "DarkraiseWindow";
    protected override string? GetWindowText() => Title;

    protected override uint GetWindowStyle() =>
        NativeConstants.WS_OVERLAPPEDWINDOW | NativeConstants.WS_CLIPCHILDREN | NativeConstants.WS_CLIPSIBLINGS;

    protected override uint GetWindowExStyle() => 0;

    public void Show()
    {
        if (Handle == IntPtr.Zero)
        {
            int x = X != 0 ? X : CW_USEDEFAULT;
            int y = Y != 0 ? Y : CW_USEDEFAULT;
            int w = Width != 0 ? Width : CW_USEDEFAULT;
            int h = Height != 0 ? Height : CW_USEDEFAULT;

            CreateHandleCore(IntPtr.Zero, x, y, w, h);
        }

        NativeMethods.ShowWindow(Handle, NativeConstants.SW_SHOWNORMAL);
        NativeMethods.UpdateWindow(Handle);

        // Ensure children are sized after the window is shown
        FillChildren();
    }

    /// <summary>
    /// When no layout manager is set, size all children to fill the client area.
    /// This is the default Window behavior — children fill the window.
    /// </summary>
    protected override void OnResize()
    {
        base.OnResize();
        if (Layout is null)
            FillChildren();
    }

    private void FillChildren()
    {
        if (Handle == IntPtr.Zero || Children.Count == 0) return;

        NativeMethods.GetClientRect(Handle, out var rect);
        var bounds = new Rectangle(0, 0, rect.Width, rect.Height);

        foreach (var child in Children)
            child.ArrangeOverride(bounds);
    }

    public void Close()
    {
        if (Handle != IntPtr.Zero)
            NativeMethods.PostMessage(Handle, NativeConstants.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        GdiPlusRenderer.FillRectangle(e.Graphics, 0, 0, e.ClipBounds.Width, e.ClipBounds.Height, Tokens.Background);
    }

    internal override IntPtr HandleMessage(uint msg, IntPtr wParam, IntPtr lParam)
    {

        if (msg == NativeConstants.WM_CLOSE)
        {
            DestroyHandle();
            return IntPtr.Zero;
        }

        if (msg == NativeConstants.WM_DESTROY)
        {
            NativeMethods.PostQuitMessage(0);
            return IntPtr.Zero;
        }

        return base.HandleMessage(msg, wParam, lParam);
    }
}
