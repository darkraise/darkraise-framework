namespace Darkraise.Win32UI.Controls;

/// <summary>One row a <see cref="ICommandPaletteSource"/> offers to the command palette.</summary>
/// <param name="Label">The text the query is matched against and the row shows.</param>
public sealed record CommandPaletteItem(string Label)
{
    /// <summary>A muted second text after the label, such as a folder path.</summary>
    public string? Detail { get; init; }

    /// <summary>The icon shown before the label, or null for none.</summary>
    public IconKind? Icon { get; init; }

    /// <summary>The shortcut text shown right-aligned, such as "Ctrl+S".</summary>
    public string? Shortcut { get; init; }

    /// <summary>The section heading this row sits under.</summary>
    public string? Group { get; init; }

    /// <summary>Runs when the row is chosen.</summary>
    public Action? Invoke { get; init; }

    /// <summary>Caller data carried with the row; the palette never reads it.</summary>
    public object? Tag { get; init; }
}

/// <summary>
/// A list of items the command palette can search. The source with a null or empty <see cref="Prefix"/> is the
/// default; typing another source's prefix switches to it.
/// </summary>
public interface ICommandPaletteSource
{
    /// <summary>The leading text that selects this source, such as "&gt;"; null or empty for the default source.</summary>
    string? Prefix { get; }

    /// <summary>The name of this source, also the heading for items that have no group.</summary>
    string Title { get; }

    /// <summary>The search field's placeholder while this source is active.</summary>
    string Placeholder { get; }

    /// <summary>Loads the items once per opening of the palette.</summary>
    /// <param name="cancellationToken">Cancelled when the palette switches source, closes or is cancelled.</param>
    /// <returns>The items this source offers.</returns>
    Task<IReadOnlyList<CommandPaletteItem>> GetItemsAsync(CancellationToken cancellationToken = default);
}
