namespace Darkraise.Win32UI.Layout;

public readonly record struct Margin(int Left, int Top, int Right, int Bottom)
{
    public Margin(int all)
        : this(all, all, all, all) { }

    public Margin(int horizontal, int vertical)
        : this(horizontal, vertical, horizontal, vertical) { }

    public int Horizontal => Left + Right;
    public int Vertical => Top + Bottom;
    public static Margin Zero => new(0);
}
