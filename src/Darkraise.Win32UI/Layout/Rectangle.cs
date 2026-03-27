namespace Darkraise.Win32UI.Layout;

public readonly record struct Rectangle(int X, int Y, int Width, int Height)
{
    public int Left => X;
    public int Top => Y;
    public int Right => X + Width;
    public int Bottom => Y + Height;
    public static Rectangle Empty => new(0, 0, 0, 0);
}
