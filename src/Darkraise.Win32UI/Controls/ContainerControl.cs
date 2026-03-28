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
        {
            child.CreateHandle(Handle);

            // Immediately fill the new HWND with the correct background
            // to prevent black flash before first WM_PAINT
            if (child.Handle != IntPtr.Zero)
            {
                var hdc = NativeMethods.GetDC(child.Handle);
                if (hdc != IntPtr.Zero)
                {
                    NativeMethods.GetClientRect(child.Handle, out var childRect);
                    var bg = child.GetInheritedBackground();
                    var brush = NativeMethods.CreateSolidBrush((uint)bg.ToColorRef());
                    NativeMethods.FillRect(hdc, in childRect, brush);
                    NativeMethods.DeleteObject(brush);
                    NativeMethods.ReleaseDC(child.Handle, hdc);
                }
            }
        }

        PerformLayout();
    }

    public void Remove(Control child)
    {
        child.DestroyHandle();
        child.Parent = null;
        _children.Remove(child);
        PerformLayout();
    }

    public virtual void PerformLayout()
    {
        if (Handle == IntPtr.Zero) return;

        NativeMethods.GetClientRect(Handle, out var rect);
        var bounds = new Rectangle(0, 0, rect.Width, rect.Height);

        if (Layout is not null)
        {
            Layout.Arrange(_children, bounds, Padding);
        }
        else
        {
            // No layout — fill all children to the container bounds
            foreach (var child in _children)
                child.ArrangeOverride(bounds);
        }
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

    public override Size MeasureOverride(Size available)
    {
        // If explicit size is set, use it
        if (Width > 0 && Height > 0)
            return new Size(Width, Height);

        // Delegate to layout manager if available
        if (Layout is not null)
            return Layout.Measure(_children, available, Padding);

        // No layout — measure as the union of all children
        int maxW = 0, maxH = 0;
        foreach (var child in _children)
        {
            if (!child.Visible) continue;
            var childSize = child.MeasureOverride(available);
            var m = child.Margin;
            maxW = Math.Max(maxW, childSize.Width + m.Horizontal);
            maxH = Math.Max(maxH, childSize.Height + m.Vertical);
        }

        return new Size(
            Width > 0 ? Width : maxW + Padding.Horizontal,
            Height > 0 ? Height : maxH + Padding.Vertical);
    }

    public override Color GetPaintedBackground() => Tokens.Background;

    protected override void OnPaint(PaintEventArgs e)
    {
        GdiPlusRenderer.FillRectangle(
            e.Graphics, 0, 0, e.ClipBounds.Width, e.ClipBounds.Height,
            GetPaintedBackground());
    }

    protected override void OnHandleDestroyed()
    {
        foreach (var child in _children)
            child.DestroyHandle();

        base.OnHandleDestroyed();
    }
}
