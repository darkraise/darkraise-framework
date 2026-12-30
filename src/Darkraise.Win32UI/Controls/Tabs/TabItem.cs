namespace Darkraise.Win32UI.Controls.Tabs;

using Darkraise.Win32UI.Controls;

public sealed class TabItem
{
    public string Header { get; set; } = "";

    /// <summary>Settable, like <see cref="Header"/>; call <see cref="TabControl.RefreshTab"/> after a change.</summary>
    public IconKind? Icon { get; set; }

    /// <summary>Paints the icon's place instead of <see cref="Icon"/>, such as a site's own picture (<see cref="MenuImage"/>).</summary>
    public CustomIconPainter? CustomIcon { get; set; }

    /// <summary>
    /// Whether what the tab holds is under way: a turning arc then stands in the icon's place. Call
    /// <see cref="TabControl.RefreshTab"/> after a change.
    /// </summary>
    public bool IsBusy { get; set; }

    internal bool HasIcon => IsBusy || CustomIcon is not null || Icon is not null;

    // How far the arc has turned, in degrees; the strip turns it.
    internal float BusyDegrees { get; set; }

    /// <summary>Settable, like <see cref="Header"/>: a badge usually counts or classifies something
    /// that changes while the tab is open, and an init-only one could only ever show its opening
    /// value.</summary>
    public string? Badge { get; set; }

    /// <summary>
    /// How <see cref="Badge"/> paints. <see cref="TabBadgeStyle.Pill"/> shows its text in a pill;
    /// <see cref="TabBadgeStyle.Dot"/> shows only a small dot (an unsaved marker), ignoring the text.
    /// </summary>
    public TabBadgeStyle BadgeStyle { get; set; } = TabBadgeStyle.Pill;

    /// <summary>Shown while the pointer rests on the tab. Settable, like <see cref="Header"/>, so it can
    /// follow a header that changes; it is read each time a tab comes under the pointer.</summary>
    public string? Tooltip { get; set; }

    /// <summary>Draws the header in italics, the convention for a tab holding something the user has
    /// only glanced at — an editor's preview tab, replaced by the next thing opened the same way.
    /// <para>Settable, like <see cref="Header"/>: such a tab is promoted in place rather than rebuilt,
    /// and an init-only flag could only ever show the state it opened in.</para></summary>
    public bool IsPreview { get; set; }

    public bool IsClosable { get; init; }
    public bool IsEnabled { get; init; } = true;

    public Control? Content { get; init; }
    public Func<Control>? ContentFactory { get; init; }

    public Func<TabItem, Control>? HeaderTemplate { get; init; }

    public TabItem() { }

    public TabItem(string header)
    {
        Header = header;
    }

    public TabItem(string header, Control content)
    {
        Header = header;
        Content = content;
    }

    public TabItem(string header, Func<Control> contentFactory)
    {
        Header = header;
        ContentFactory = contentFactory;
    }
}
