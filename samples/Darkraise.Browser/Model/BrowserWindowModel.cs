using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Browser.Model;

/// <summary>
/// The tabs of the window: their order, the one that is shown, and those closed. It belongs to the window's thread.
/// </summary>
public sealed class BrowserWindowModel
{
    private const int MaxClosed = 25;

    private readonly List<BrowserTab> _tabs = [];
    private readonly List<(string Address, int Index)> _closed = [];

    /// <summary>Raised when a tab came, went or moved, with <see cref="ActiveTab"/> set already.</summary>
    public event EventHandler? TabsChanged;

    /// <summary>Raised when another tab is shown, after <see cref="TabsChanged"/>; not when the last one closed.</summary>
    public event EventHandler? ActiveTabChanged;

    /// <summary>Raised when the last tab closed: the window closes.</summary>
    public event EventHandler? Emptied;

    /// <summary>Gets the tabs in their order.</summary>
    public IReadOnlyList<BrowserTab> Tabs => _tabs;

    /// <summary>Gets the tab that is shown; null only before the first and after the last.</summary>
    public BrowserTab? ActiveTab { get; private set; }

    /// <summary>Gets whether a closed tab can be opened again.</summary>
    public bool CanReopen => _closed.Count > 0;

    /// <summary>
    /// Opens an empty tab: at the end, or right after the page that opened it and the tabs that page opened before.
    /// </summary>
    /// <param name="activate">Whether to show it; the first tab always is.</param>
    /// <param name="opener">The tab whose page opens it; null for the user.</param>
    /// <returns>The tab.</returns>
    public BrowserTab Open(bool activate = true, BrowserTab? opener = null)
    {
        int index = _tabs.Count;
        if (opener is not null && _tabs.IndexOf(opener) is >= 0 and var from)
            for (index = from + 1; index < _tabs.Count && _tabs[index].Opener == opener; )
                index++;
        return Insert(new BrowserTab { Opener = opener }, index, activate);
    }

    /// <summary>
    /// Closes a tab. The caller disposes its web view. When it was shown, the tab that opened it is shown next, or else the one
    /// after it, or else the one before.
    /// </summary>
    /// <param name="tab">The tab; one that is not here does nothing.</param>
    public void Close(BrowserTab tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        int index = _tabs.IndexOf(tab);
        if (index < 0)
            return;
        _tabs.RemoveAt(index);
        tab.Close();
        if (tab.Address.Length > 0)
        {
            _closed.Add((tab.Address, index));
            if (_closed.Count > MaxClosed)
                _closed.RemoveAt(0);
        }
        bool wasActive = tab == ActiveTab;
        if (wasActive)
            ActiveTab =
                tab.Opener is { IsClosed: false } opener ? opener
                : _tabs.Count > 0 ? _tabs[Math.Min(index, _tabs.Count - 1)]
                : null;
        TabsChanged?.Invoke(this, EventArgs.Empty);
        if (_tabs.Count == 0)
            Emptied?.Invoke(this, EventArgs.Empty);
        else if (wasActive)
            ActiveTabChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Opens the tab that closed last where it was, and shows it. The caller goes to its address.</summary>
    /// <param name="tab">The tab, still empty.</param>
    /// <param name="address">The address it had.</param>
    /// <returns>Whether there was one.</returns>
    public bool TryReopen([NotNullWhen(true)] out BrowserTab? tab, [NotNullWhen(true)] out string? address)
    {
        (tab, address) = (null, null);
        if (_closed.Count == 0)
            return false;
        (address, int index) = _closed[^1];
        _closed.RemoveAt(_closed.Count - 1);
        tab = Insert(new BrowserTab(), Math.Min(index, _tabs.Count), activate: true);
        return true;
    }

    /// <summary>Forgets the closed tabs, as "Clear browsing data" does.</summary>
    public void ForgetClosed() => _closed.Clear();

    /// <summary>Shows a tab.</summary>
    /// <param name="tab">The tab; one that is not here does nothing.</param>
    public void Activate(BrowserTab tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        if (tab == ActiveTab || !_tabs.Contains(tab))
            return;
        ActiveTab = tab;
        ActiveTabChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Shows the tab some places after the one shown, around the end: 1 for Ctrl+Tab, -1 for Ctrl+Shift+Tab.</summary>
    /// <param name="by">How many places.</param>
    public void ActivateBy(int by)
    {
        if (ActiveTab is { } active)
            Activate(_tabs[(((_tabs.IndexOf(active) + by) % _tabs.Count) + _tabs.Count) % _tabs.Count]);
    }

    /// <summary>Shows the tab of a number key: 1 to 8 the tab at that place, 9 the last one.</summary>
    /// <param name="digit">1 to 9; a place without a tab does nothing.</param>
    public void ActivateAt(int digit)
    {
        int index = digit == 9 ? _tabs.Count - 1 : digit - 1;
        if (index >= 0 && index < _tabs.Count)
            Activate(_tabs[index]);
    }

    /// <summary>Moves a tab to another place, as the user drags it.</summary>
    /// <param name="tab">The tab; one that is not here does nothing.</param>
    /// <param name="index">Its place among the tabs once it has moved.</param>
    public void Move(BrowserTab tab, int index)
    {
        ArgumentNullException.ThrowIfNull(tab);
        int from = _tabs.IndexOf(tab);
        if (from < 0)
            return;
        index = Math.Clamp(index, 0, _tabs.Count - 1);
        if (index == from)
            return;
        _tabs.RemoveAt(from);
        _tabs.Insert(index, tab);
        TabsChanged?.Invoke(this, EventArgs.Empty);
    }

    private BrowserTab Insert(BrowserTab tab, int index, bool activate)
    {
        _tabs.Insert(index, tab);
        activate |= ActiveTab is null;
        if (activate)
            ActiveTab = tab;
        TabsChanged?.Invoke(this, EventArgs.Empty);
        if (activate)
            ActiveTabChanged?.Invoke(this, EventArgs.Empty);
        return tab;
    }
}
