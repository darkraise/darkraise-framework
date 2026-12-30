using Darkraise.Browser.Model;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

namespace Darkraise.Browser.Views;

/// <summary>The address with its security mark, the suggestions while the user types, and the star.</summary>
internal sealed class AddressBar : LPC.DockPanel
{
    private const int MaxBookmarks = 4;
    private const int MaxVisits = 6;
    private const int VkUp = 0x26;
    private const int VkDown = 0x28;

    private readonly BrowserSession _session;
    private readonly List<string> _addresses = [];
    private readonly Popover _aboutMark;
    private string _shown = "";
    private bool _isSyncing;

    public AddressBar(BrowserSession session)
    {
        _session = session;
        LastChildFill = true;
        ShowBorder = true;
        Surface = SurfaceLevel.Base;
        Height = 34;
        CornerRadius = 8;
        Mark = Tool(IconKind.Search, "No page");
        _aboutMark = new Popover { Target = Mark, MaxWidth = 320 };
        Star = Tool(IconKind.Star, "Bookmark this page", "Ctrl+D");
        Issues = Tool(IconKind.CircleAlert, "What this page could not show");
        Box = new TextBox
        {
            Flat = true,
            Placeholder = "Search or enter an address",
            AutomationName = "Address and search bar",
            KeyInterceptor = OnKey,
            CancelConsumesEscape = true,
        };
        Box.TextChanged += OnTyped;
        Box.Submitted += Submit;
        Box.Cancelled += Restore;
        Box.FocusGained += () => _session.Host.Post(SelectWhenUntouched);
        Box.FocusLost += CloseSuggestions;
        List = new RecordList("Suggestions", isCompact: true);
        // A click on it leaves the focus in the text box.
        List.List.Focusable = false;
        List.Activated += Choose;
        Suggestions = new Popover
        {
            Target = Box,
            AttachTriggerEvents = false,
            Placement = PopoverPlacement.BottomStart,
            ContentPadding = 4,
            Content = List,
        };
        Dock(Mark, DockPosition.Left);
        Dock(Star, DockPosition.Right);
        Dock(Issues, DockPosition.Right);
        Add(Box);
    }

    /// <summary>Raised when the user goes somewhere from here, after the page was told.</summary>
    public event Action? Left;

    internal TextBox Box { get; }

    internal ToolButton Mark { get; }

    internal ToolButton Star { get; }

    internal ToolButton Issues { get; }

    internal RecordList List { get; }

    internal Popover Suggestions { get; }

    public void Sync()
    {
        if (_session.Active is not { } page)
            return;
        string text = page.BarText;
        if (Box.Text != text && !(page.Tab.Draft is null && Box.IsFocused && Suggestions.IsOpen))
        {
            _isSyncing = true;
            Box.Text = text;
            _isSyncing = false;
        }
        _shown = text;
        ShowMark(page.Security);
        bool canKeep = page.ShowsPage && page.Tab.Address.Length > 0;
        bool isKept = canKeep && _session.Profile.Bookmarks.Find(page.Tab.Address) is not null;
        Star.Visible = canKeep;
        Star.IconColor = isKept ? ThemeManager.Current.Primary.Base : null;
        Star.Describe(isKept ? "Edit this bookmark" : "Bookmark this page", "Ctrl+D");
        int issues = page.ShowsPage ? page.Issues?.Issues.Count ?? 0 : 0;
        Issues.Visible = issues > 0;
        Issues.Describe($"What this page could not show: {issues}");
    }

    /// <summary>Puts the focus here with the address selected.</summary>
    public void Enter(Window? window)
    {
        window?.SetFocus(Box, focusVisible: true);
        Box.SelectAll();
    }

    public void CloseSuggestions() => Suggestions.IsOpen = false;

    protected override void OnDisposing()
    {
        Suggestions.Dispose();
        _aboutMark.Dispose();
        base.OnDisposing();
    }

    private static ToolButton Tool(IconKind icon, string name, string? keys = null) =>
        new(icon, name, keys) { Size = ButtonSize.Sm, Margin = new(4) };

    private void Dock(Control child, DockPosition position)
    {
        Add(child);
        SetDock(child, position);
    }

    private void ShowMark(SecurityMark mark)
    {
        (IconKind icon, string text, string about) = mark switch
        {
            SecurityMark.Secure => (
                IconKind.Lock,
                "",
                "The connection to this site is encrypted and its certificate is trusted. That says nothing about who runs the site."
            ),
            SecurityMark.NotSecure => (
                IconKind.TriangleAlert,
                "Not secure",
                "The connection to this site is not encrypted. Others on the way can read and change what is sent."
            ),
            SecurityMark.File => (IconKind.File, "File", "This page is a file of this computer."),
            SecurityMark.NotTrusted => (
                IconKind.ShieldAlert,
                "Not secure",
                "The certificate of this site is not trusted, so its page was not loaded."
            ),
            _ => (IconKind.Search, "", ""),
        };
        Mark.Icon = icon;
        Mark.Text = text;
        Mark.TextColor = mark == SecurityMark.NotTrusted ? ThemeColor.Destructive : ThemeColor.Muted;
        Mark.IconColor = mark == SecurityMark.NotTrusted ? ThemeManager.Current.Destructive.Base : null;
        Mark.Enabled = about.Length > 0;
        Mark.Describe(
            mark switch
            {
                SecurityMark.None => "No page",
                SecurityMark.Secure => "Secure connection",
                _ => text,
            }
        );
        _aboutMark.Text = about;
    }

    private void SelectWhenUntouched()
    {
        if (Box.IsFocused && _session.Active?.Tab.Draft is null)
            Box.SelectAll();
    }

    private void OnTyped(string text)
    {
        // The text box tells of a text that was set here too, perhaps later.
        if (_isSyncing || text == _shown || _session.Active is not { } page)
            return;
        _shown = text;
        page.Tab.Draft = text;
        Suggest(text);
    }

    private void Suggest(string text)
    {
        _addresses.Clear();
        List<Record> records = [];
        SettingsValues settings = _session.Profile.Settings.Values;
        if (AddressText.Read(text, settings) is not { } target)
        {
            List.Show([]);
            CloseSuggestions();
            return;
        }
        records.Add(
            target.Kind switch
            {
                AddressKind.Search => new Record(IconKind.Search, DisplayText.Line(text), $"Search with {NameOf(settings)}"),
                AddressKind.File => new Record(IconKind.File, DisplayText.Address(target.Address), "Open file"),
                _ => new Record(IconKind.Globe, DisplayText.Address(target.Address), "Open address"),
            }
        );
        _addresses.Add("");
        void Offer(IconKind icon, string address, string title)
        {
            if (_addresses.Contains(address))
                return;
            _addresses.Add(address);
            string shown = DisplayText.Address(address);
            records.Add(new Record(icon, DisplayText.Line(title) is { Length: > 0 } name ? name : shown, shown));
        }
        string[] words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool Has(string part) => words.All(word => part.Contains(word, StringComparison.OrdinalIgnoreCase));
        IEnumerable<Bookmark> bookmarks = _session.Profile.Bookmarks.Items.Where(item => Has($"{item.Title} {item.Address}"));
        foreach (Bookmark bookmark in bookmarks.Take(MaxBookmarks))
            Offer(IconKind.Star, bookmark.Address, bookmark.Title);
        foreach (Visit visit in _session.Profile.History.Search(text, MaxVisits))
            Offer(IconKind.Clock, visit.Address, visit.Title);
        List.Show(records);
        List.SelectedIndex = -1;
        List.Width = Math.Max(Width - 8, 200);
        List.Height = List.HeightOf(records.Count);
        if (Suggestions.IsOpen)
            Suggestions.SyncContentSize();
        else
            Suggestions.IsOpen = true;
    }

    internal static string NameOf(SettingsValues settings) =>
        settings.Search switch
        {
            SearchEngine.Google => "Google",
            SearchEngine.Bing => "Bing",
            SearchEngine.DuckDuckGo => "DuckDuckGo",
            _ => DisplayText.Host(settings.SearchAddress) is { Length: > 0 } host ? host : "DuckDuckGo",
        };

    private bool OnKey(int key)
    {
        if (key is not (VkUp or VkDown) || !Suggestions.IsOpen)
            return false;
        int count = List.Records.Count;
        // One more place than rows: none chosen, which is the text as it was typed.
        List.SelectedIndex = (List.SelectedIndex + 1 + (key == VkDown ? 1 : count) + count + 1) % (count + 1) - 1;
        return true;
    }

    private void Submit()
    {
        if (Suggestions.IsOpen && List.SelectedIndex > 0)
        {
            Choose(List.SelectedIndex);
            return;
        }
        CloseSuggestions();
        _session.GoTo(Box.Text, inNewTab: false);
        Left?.Invoke();
    }

    private void Choose(int index)
    {
        string address = index < _addresses.Count ? _addresses[index] : "";
        CloseSuggestions();
        if (address.Length == 0)
            _session.GoTo(Box.Text, inNewTab: false);
        else
            _session.Active?.Go(address);
        Left?.Invoke();
    }

    private void Restore()
    {
        CloseSuggestions();
        if (_session.Active is not { } page)
            return;
        page.Tab.Draft = null;
        Sync();
        Box.SelectAll();
    }
}
