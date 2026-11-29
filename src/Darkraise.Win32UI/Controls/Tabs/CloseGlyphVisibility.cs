namespace Darkraise.Win32UI.Controls.Tabs;

/// <summary>Which closable tabs show their close glyph. The glyph's hit area is the same in every mode.</summary>
public enum CloseGlyphVisibility
{
    /// <summary>Every closable tab shows it.</summary>
    Always,

    /// <summary>The active tab and the hovered tab show it.</summary>
    ActiveOrHovered,

    /// <summary>Only the hovered tab shows it.</summary>
    Hovered,
}
