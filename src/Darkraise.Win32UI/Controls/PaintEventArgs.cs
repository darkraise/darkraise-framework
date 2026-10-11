namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

/// <summary>
/// Event args for Control.OnPaint. Contains the drawing context and clip bounds.
/// </summary>
public class PaintEventArgs(IDrawingContext context, Rectangle clipBounds) : EventArgs
{
    public IDrawingContext Context { get; } = context;
    public Rectangle ClipBounds { get; } = clipBounds;
}
