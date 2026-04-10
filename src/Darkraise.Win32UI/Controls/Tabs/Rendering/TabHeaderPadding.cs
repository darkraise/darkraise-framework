namespace Darkraise.Win32UI.Controls.Tabs.Rendering;

public readonly struct TabHeaderPadding
{
    public int Left { get; init; }
    public int Top { get; init; }
    public int Right { get; init; }
    public int Bottom { get; init; }

    public TabHeaderPadding(int horizontal, int vertical)
    {
        Left = horizontal;
        Top = vertical;
        Right = horizontal;
        Bottom = vertical;
    }

    public int Horizontal => Left + Right;
    public int Vertical => Top + Bottom;
}
