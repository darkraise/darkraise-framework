using Darkraise.Imaging.Editor.Mvvm;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Editor.Tools;

/// <summary>Foreground/background pair shared by every painting tool. X swaps, D resets (FR-UI-04).</summary>
public sealed class ToolColorState : ObservableObject
{
    public static ColorRgba DefaultForeground => new(0, 0, 0, 255);
    public static ColorRgba DefaultBackground => new(255, 255, 255, 255);

    private ColorRgba _foreground = DefaultForeground;
    private ColorRgba _background = DefaultBackground;

    public ColorRgba Foreground
    {
        get => _foreground;
        set => Set(ref _foreground, value);
    }

    public ColorRgba Background
    {
        get => _background;
        set => Set(ref _background, value);
    }

    public void Swap()
    {
        var previousForeground = _foreground;
        Foreground = _background;
        Background = previousForeground;
    }

    public void ResetDefault()
    {
        Foreground = DefaultForeground;
        Background = DefaultBackground;
    }
}
