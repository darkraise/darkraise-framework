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
    private const int VkUp = 0x26;
    private const int VkDown = 0x28;

    // What the magnifying glass says that stands there without a page.
    private const string NoMark = "Search or enter an address";

    private readonly BrowserSession _session;
    private readonly TimeProvider _clock;
    private IReadOnlyList<Suggestion> _suggestions = [];
    private readonly Popover _aboutMark;
    private string _shown = "";
    private bool _isSyncing;

    public AddressBar(BrowserSession session, TimeProvider clock)
    {
        (_session, _clock) = (session, clock);
        LastChildFill = true;
        ShowBorder = true;
        Surface = SurfaceLevel.Base;
        Height = 34;
        CornerRadius = 8;
        Mark = Tool(IconKind.Search, NoMark);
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
                "The connection to this site is not encrypted. Others on the network can read and change what is sent."
            ),
            SecurityMark.File => (IconKind.File, "File", "This page is a file on this computer."),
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
                SecurityMark.None => NoMark,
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
        _suggestions = AddressSuggestions.For(text, _session.Profile, _session.Tabs, _clock);
        List.Show([.. _suggestions.Select(RecordOf)], selected: -1);
        if (_suggestions.Count == 0)
        {
            CloseSuggestions();
            return;
        }
        List.Width = Math.Max(Width - 8, 200);
        List.Height = List.HeightOf(_suggestions.Count);
        if (Suggestions.IsOpen)
            Suggestions.SyncContentSize();
        else
            Suggestions.IsOpen = true;
    }

    private Record RecordOf(Suggestion suggestion)
    {
        bool isFile = suggestion.Target.Kind == AddressKind.File;
        IconKind page = isFile ? IconKind.File : IconKind.Globe;
        string title = suggestion.Title.Length > 0 ? suggestion.Title : suggestion.Text;
        string detail = suggestion.Title.Length > 0 ? suggestion.Text : "";
        return suggestion.Kind switch
        {
            SuggestionKind.Search => new(IconKind.Search, title, $"Search with {NameOf(_session.Profile.Settings.Values)}"),
            SuggestionKind.Address => new(page, title, isFile ? "Open file" : "Open address"),
            SuggestionKind.Tab => new(IconKind.AppWindow, title, detail, "Switch to tab"),
            SuggestionKind.Bookmark => new(IconKind.Star, title, detail),
            _ => new(IconKind.Clock, title, detail),
        };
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
        // The focus stays in the box.
        Box.Announce(List.SelectedIndex < 0 ? Box.Text : List.Records[List.SelectedIndex].Spoken, interrupts: true);
        return true;
    }

    private void Submit()
    {
        if (Suggestions.IsOpen && List.SelectedIndex > 0)
        {
            Choose(List.SelectedIndex);
            return;
        }
        if (_session.Active is not { } page)
            return;
        if (string.IsNullOrWhiteSpace(Box.Text))
        {
            Restore();
            return;
        }
        CloseSuggestions();
        // The address as it is, and not the text that shows it.
        if (page.Tab.Draft is null && Box.Text == page.BarText)
            page.GoAgain();
        else if (!_session.GoTo(Box.Text))
            return;
        Left?.Invoke();
    }

    private void Choose(int index)
    {
        if (index >= _suggestions.Count)
            return;
        Suggestion chosen = _suggestions[index];
        CloseSuggestions();
        if (chosen.Tab is { IsClosed: false } tab)
            _session.SwitchTo(tab);
        else
            _session.Active?.Go(chosen.Target);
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
