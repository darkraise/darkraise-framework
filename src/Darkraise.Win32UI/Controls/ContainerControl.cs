namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public class ContainerControl : Control
{
    private readonly List<Control> _children = [];
    public IReadOnlyList<Control> Children => _children;

    public void Add(Control child)
    {
        _children.Add(child);
        child.Parent = this;

        if (Handle != IntPtr.Zero)
            child.CreateHandle(Handle);

        PerformLayout();
    }

    public void Remove(Control child)
    {
        child.DestroyHandle();
        child.Parent = null;
        _children.Remove(child);
        PerformLayout();
    }

    public void PerformLayout()
    {
        if (Layout is null || Handle == IntPtr.Zero)
            return;

        NativeMethods.GetClientRect(Handle, out var rect);
        var bounds = new Rectangle(0, 0, rect.Width, rect.Height);
        Layout.Arrange(_children, bounds, Padding);
    }

    protected override void OnResize()
    {
        base.OnResize();
        PerformLayout();
    }

    protected override void OnHandleCreated()
    {
        base.OnHandleCreated();

        foreach (var child in _children)
        {
            if (!child.Handle.Equals(IntPtr.Zero))
                continue;

            child.CreateHandle(Handle);
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        GdiPlusRenderer.FillRectangle(
            e.Graphics, 0, 0, e.ClipBounds.Width, e.ClipBounds.Height,
            Tokens.Background);
    }

    protected override void OnHandleDestroyed()
    {
        foreach (var child in _children)
            child.DestroyHandle();

        base.OnHandleDestroyed();
    }
}
