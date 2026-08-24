namespace Darkraise.Win32UI.Controls;

/// <summary>A float rectangle in a node's local space. <see cref="Darkraise.Win32UI.Layout.Rectangle"/> is integer, and shape geometry is not.</summary>
public readonly record struct ShapeRect(float X, float Y, float Width, float Height)
{
    public float CenterX => X + Width / 2f;

    public float CenterY => Y + Height / 2f;
}
