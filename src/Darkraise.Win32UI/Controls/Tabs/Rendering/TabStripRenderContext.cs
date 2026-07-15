namespace Darkraise.Win32UI.Controls.Tabs.Rendering;

using System.Collections.Generic;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public readonly struct TabStripRenderContext
{
    public TabPosition Position { get; init; }
    public Rectangle StripBounds { get; init; }
    public IReadOnlyList<TabItem> Tabs { get; init; }
    public IReadOnlyList<Rectangle> TabBounds { get; init; }
    public int ActiveIndex { get; init; }
    public int HoverIndex { get; init; }
    public int FocusIndex { get; init; }
    public int PressedCloseIndex { get; init; }
    public int CloseHoverIndex { get; init; }
    public bool HasKeyboardFocus { get; init; }
    public ThemeTokens Tokens { get; init; }
    public ThemeRenderer Renderer { get; init; }

    /// <summary>The owning TabControl's resolved host surface, for host-relative state steps
    /// (§3.1/§6). Defaults to <see cref="SurfaceLevel.None"/> — the page rung.</summary>
    public SurfaceLevel HostSurface { get; init; }
}
