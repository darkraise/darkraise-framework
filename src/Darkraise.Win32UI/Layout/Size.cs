namespace Darkraise.Win32UI.Layout;

public readonly record struct Size(int Width, int Height)
{
    public static Size Empty => new(0, 0);
}
