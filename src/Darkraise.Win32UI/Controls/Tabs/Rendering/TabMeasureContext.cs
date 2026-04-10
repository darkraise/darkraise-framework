namespace Darkraise.Win32UI.Controls.Tabs.Rendering;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

public readonly struct TabMeasureContext
{
    public TabPosition Position { get; init; }
    public ThemeTokens Tokens { get; init; }
    public ThemeRenderer Renderer { get; init; }
}
