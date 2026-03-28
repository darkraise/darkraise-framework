namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

/// <summary>
/// Event args for Control.OnPaint. Contains the drawing context and clip bounds.
/// </summary>
public class PaintEventArgs(IDrawingContext context, Rectangle clipBounds)
{
    public IDrawingContext Context { get; } = context;
    public Rectangle ClipBounds { get; } = clipBounds;

    /// <summary>Raw GDI+ graphics handle. Use <see cref="Context"/> instead.</summary>
    [Obsolete("Use Context instead of Graphics. Will be removed after migration.")]
    public IntPtr Graphics => Context is GdiPlusDrawingContext gdi ? gdi.GraphicsHandle : IntPtr.Zero;
}
