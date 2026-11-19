namespace Darkraise.Win32UI.Controls.Tabs.Rendering;

using System.Collections.Generic;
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

    /// <summary>The owning TabControl's resolved host surface, for host-relative state steps
    /// (§3.1/§6). Defaults to <see cref="SurfaceLevel.None"/> — the page rung.</summary>
    public SurfaceLevel HostSurface { get; init; }

    /// <summary>Which closable tabs show their close glyph. Defaults to <see cref="CloseGlyphVisibility.Always"/>.</summary>
    public CloseGlyphVisibility CloseGlyph { get; init; }

    /// <summary>The first and last tab the strip draws; null draws every tab.</summary>
    public (int First, int Last)? VisibleRange { get; init; }

    /// <summary>Filled per tab by the renderer: whether the tab's label was drawn cut. Null records nothing.</summary>
    public bool[]? TrimmedHeaders { get; init; }

    public bool IsDrawn(int index) => VisibleRange is not { } range || (index >= range.First && index <= range.Last);

    public void RecordTrimmed(int index, bool trimmed)
    {
        if (TrimmedHeaders is { } recorded && index >= 0 && index < recorded.Length)
            recorded[index] = trimmed;
    }

    /// <summary>Whether the tab at <paramref name="index"/> shows its close glyph under <see cref="CloseGlyph"/>.</summary>
    public bool ShowsClose(int index) =>
        CloseGlyph switch
        {
            CloseGlyphVisibility.ActiveOrHovered => index == ActiveIndex || index == HoverIndex,
            CloseGlyphVisibility.Hovered => index == HoverIndex,
            _ => true,
        };
}
