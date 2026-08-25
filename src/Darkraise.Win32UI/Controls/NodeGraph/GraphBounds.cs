namespace Darkraise.Win32UI.Controls;

/// <summary>A float rectangle in graph units. <see cref="Darkraise.Win32UI.Layout.Rectangle"/> is integer and screen-space.</summary>
public readonly record struct GraphBounds(float X, float Y, float Width, float Height)
{
    public float Right => X + Width;

    public float Bottom => Y + Height;
}
