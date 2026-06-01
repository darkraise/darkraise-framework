namespace Darkraise.Win32UI.Layout;

public readonly record struct Padding(int Left, int Top, int Right, int Bottom)
{
    public Padding(int all)
        : this(all, all, all, all) { }

    public Padding(int horizontal, int vertical)
        : this(horizontal, vertical, horizontal, vertical) { }

    public int Horizontal => Left + Right;
    public int Vertical => Top + Bottom;
    public static Padding Zero => new(0);
}
