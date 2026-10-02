namespace Darkraise.Win32UI.Controls;

/// <summary>How tall a <see cref="Collapsible"/>'s header row is.</summary>
public enum CollapsibleHeaderSize
{
    /// <summary><c>Tokens.Cell</c> — a standalone pane.</summary>
    Default,

    /// <summary><c>Tokens.CellSm</c> — a sidebar section, which is a navigation row rather than
    /// something to read, and sits at the density the rows beneath it do.</summary>
    Compact,

    /// <summary><c>Tokens.CellLg</c> — what <see cref="Accordion.AddPane"/> gives its panes
    /// (containers.md: "Pane header: height CellLg (40) for the default reading-oriented
    /// accordion").</summary>
    Large,
}
