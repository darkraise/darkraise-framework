namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;

/// <summary>
/// A Ctrl+K style overlay that fuzzy-filters items from one or more sources into a grouped,
/// keyboard-driven list. An app holds one, adds its sources, and opens it from its own shortcut.
/// </summary>
public sealed class CommandPalette : IDisposable
{
    private readonly List<ICommandPaletteSource> _sources = [];
    private CommandPaletteOverlay? _overlay;
    private CommandPaletteSession? _session;
    private InputRouter? _router;
    private int _maxResults = 200;

    /// <summary>The sources searched; the one with a null or empty prefix is the default, the others are reached by typing their prefix.</summary>
    public IList<ICommandPaletteSource> Sources => _sources;

    /// <summary>The most rows shown; the status line reports how many matched in all.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is zero or negative.</exception>
    public int MaxResults
    {
        get => _maxResults;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            _maxResults = value;
        }
    }

    /// <summary>Whether the palette is currently showing.</summary>
    public bool IsOpen => _overlay is { IsDisposed: false };

    /// <summary>Raised after a row is chosen, the palette has closed, and its <see cref="CommandPaletteItem.Invoke"/> has run.</summary>
    public event Action<CommandPaletteItem>? ItemInvoked;

    /// <summary>
    /// Raised after the palette has been removed from the window, whether a row was chosen or not. A press
    /// outside the card closes it on the press, as other light-dismiss popups do.
    /// </summary>
    public event Action? Closed;

    internal Action<Action> PostToUi { get; set; } = MessageLoop.BeginInvoke;

    internal CommandPaletteOverlay? OverlayForTest => _overlay;

    /// <summary>
    /// Shows the palette over <paramref name="owner"/>, optionally with the search field pre-filled
    /// (pass "&gt;" to open straight into a prefixed source). The window must have no
    /// <c>Layout</c> assigned, so it gives the overlay its whole client area.
    /// Does nothing when the palette is already open.
    /// </summary>
    /// <param name="owner">The window the overlay covers.</param>
    /// <param name="query">The text to pre-fill the search field with, or null to start empty.</param>
    /// <exception cref="InvalidOperationException"><paramref name="owner"/> has a <c>Layout</c> assigned.</exception>
    public void Open(Window owner, string? query = null)
    {
        ArgumentNullException.ThrowIfNull(owner);
        if (owner.Layout is not null)
            throw new InvalidOperationException("The window has a Layout, so it cannot give the palette its whole client area.");
        if (IsOpen)
            return;
        // A window torn down while the palette was open leaves a disposed overlay behind; clear it.
        Close();
        _session = new CommandPaletteSession([.. _sources], MaxResults, PostToUi);
        _overlay = new CommandPaletteOverlay(_session, Choose, Close);
        owner.Add(_overlay);
        _overlay.ArrangeOverride(new Rectangle(0, 0, owner.Width, owner.Height));
        _router = owner.InputRouter;
        _router?.PushFocusScope(_overlay, _overlay.Search);
        _session.SetQuery(query ?? "");
        if (!string.IsNullOrEmpty(query))
        {
            _overlay.Search.Text = query;
            _overlay.Search.Select(query.Length, 0);
        }
    }

    /// <summary>Removes the palette from its window and gives focus back to the control that held it; does nothing when closed.</summary>
    public void Close()
    {
        if (_overlay is not { } overlay)
            return;
        _overlay = null;
        _session?.Dispose();
        _session = null;
        _router?.PopFocusScope(overlay);
        _router = null;
        (overlay.Parent as ContainerControl)?.Remove(overlay);
        Closed?.Invoke();
    }

    /// <summary>Closes the palette if it is open, as <see cref="Close"/> does, so an open palette raises <see cref="Closed"/>.</summary>
    public void Dispose() => Close();

    private void Choose(CommandPaletteItem item)
    {
        Close();
        item.Invoke?.Invoke();
        ItemInvoked?.Invoke(item);
    }
}
