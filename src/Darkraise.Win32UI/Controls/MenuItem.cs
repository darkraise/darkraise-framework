namespace Darkraise.Win32UI.Controls;

using System.Windows.Input;

public class MenuItem
{
    public string Text { get; set; } = "";
    public IconKind? Icon { get; set; }

    /// <summary>Paints the icon column in place of <see cref="Icon"/>; wins over it when both are set.</summary>
    public CustomIconPainter? CustomIcon { get; set; }
    public string? ShortcutText { get; set; }

    /// <summary>Shown while the pointer rests on the enabled row in a <see cref="Menu"/> or <see cref="ContextMenu"/>
    /// opened from a control, for text the row shortens; null shows none.</summary>
    public string? Tooltip { get; set; }
    public ICommand? Command { get; set; }
    public object? CommandParameter { get; set; }
    public List<MenuItem> Children { get; } = [];
    public bool IsSeparator { get; set; }
    public bool IsEnabled { get; set; } = true;

    /// <summary>
    /// Paints a check mark in the icon column in place of <see cref="Icon"/> / <see cref="CustomIcon"/>. The
    /// menu never flips it: the item's command runs and the host sets the new state, typically in
    /// <see cref="Menu.DropdownOpening"/>.
    /// </summary>
    public bool IsChecked { get; set; }

    /// <summary>Semantic color intent for the row (e.g. <see cref="SemanticVariant.Destructive"/> for Delete). Default is neutral.</summary>
    public SemanticVariant Variant { get; set; } = SemanticVariant.Default;

    public bool HasChildren => Children.Count > 0;

    public static MenuItem Separator() => new() { IsSeparator = true };
}
