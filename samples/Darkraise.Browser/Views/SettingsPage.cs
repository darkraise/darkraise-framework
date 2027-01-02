using Darkraise.Browser.Model;
using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

namespace Darkraise.Browser.Views;

/// <summary>The settings, each of which counts at once.</summary>
internal sealed class SettingsPage : Panel
{
    private const int ContentWidth = 720;

    private readonly BrowserSession _session;
    private readonly SettingRow _addressRow;
    private bool _isSyncing;

    public SettingsPage(BrowserSession session, Button clear)
    {
        _session = session;
        Surface = SurfaceLevel.Base;
        AutomationName = "Settings";
        Search = Choice("Search engine", ["DuckDuckGo", "Google", "Bing", "Another"]);
        Search.SelectionChanged += index => Change(now => now with { Search = (SearchEngine)index });
        SearchAddress = new TextBox
        {
            Placeholder = "https://search.example/?q=%s",
            AutomationName = "Address of the search",
            Width = 280,
        };
        SearchAddress.TextChanged += OnSearchAddress;
        Theme = Choice("Theme", ["Like Windows", "Light", "Dark"]);
        Theme.SelectionChanged += index => Change(now => now with { Theme = (BrowserTheme)index });
        Asks = Switch("Ask where to save each file", on => Change(now => now with { AsksWhereToSave = on }));
        Scripts = Switch("Run scripts", on => Change(now => now with { RunsScripts = on }));
        DoNotTrack = Switch("Ask sites not to track me", on => Change(now => now with { SendsDoNotTrack = on }));
        Revocation = Switch("Check for revoked certificates", on => Change(now => now with { ChecksRevocation = on }));
        LastTabs = Switch("Reopen tabs from last time", on => Change(now => now with { OpensLastTabs = on }));
        ClearsOnExit = Switch("Clear when the browser closes", on => Change(now => now with { ClearsOnExit = on }));
        Folder = new Button { Text = "Change...", Variant = ButtonVariant.Outline };
        Folder.Click += () => _ = PickFolderAsync();
        var forget = new Button { Text = "Clear list", Variant = ButtonVariant.Outline };
        forget.Click += () => session.Profile.Recent.Clear();
        _addressRow = Row("Address of the search", "The address of its results, with %s where your words go.", SearchAddress);

        var content = new LPC.StackPanel
        {
            Gap = LPC.StackGap.Xl,
            MaxWidth = ContentWidth,
            Padding = new(24, 24, 24, 48),
        };
        content.Add(View.Label("Settings").FontSize(FontSize.Heading).Build());
        content.Add(
            Section(
                "Search",
                Row("Search engine", "Words typed into the address bar go there, and nowhere else.", Search),
                _addressRow
            )
        );
        content.Add(
            Section("Start", Row("Reopen tabs from last time", "Otherwise the browser starts with one empty tab.", LastTabs))
        );
        FolderRow = Row("Downloads folder", "", Folder);
        content.Add(
            Section("Downloads", FolderRow, Row("Ask where to save each file", "Otherwise it goes to the folder above.", Asks))
        );
        content.Add(
            Section(
                "Pages",
                Row("Run scripts", "Many pages need them. A change applies from the next load.", Scripts),
                Row("Ask sites not to track me", "Sends \"Do Not Track\", which a site is free to ignore.", DoNotTrack),
                Row(
                    "Check for revoked certificates",
                    "Reads the public lists of the authorities that vouch for the sites you open. They do not learn which sites.",
                    Revocation
                )
            )
        );
        content.Add(Section("Look", Row("Theme", "Pages with a dark design follow it.", Theme)));
        content.Add(
            Section(
                "Your data",
                Row(
                    "Browsing data",
                    "History, cookies and what sites stored, recent files, closed tabs and stored page files. You will be signed out of sites.",
                    clear
                ),
                Row(
                    "Clear when the browser closes",
                    "Each time, with the list of downloads. Tabs from last time are not reopened then.",
                    ClearsOnExit
                ),
                Row("Recent files", "The files on the start page that you opened from this computer.", forget)
            )
        );
        content.Add(
            View.Label(
                    $"Darkraise Browser {Version}. It sends nothing anywhere but the requests of the pages you open and your searches, "
                        + "and asks for the lists of revoked certificates."
                )
                .Muted()
                .Wrap()
                .Build()
        );
        var column = new LPC.StackPanel { Align = StackAlign.Center };
        column.Add(content);
        Add(View.ScrollViewer(column).Build());
    }

    /// <summary>The program's version.</summary>
    public static string Version { get; } = typeof(SettingsPage).Assembly.GetName().Version?.ToString(3) ?? "0.1.0";

    internal ComboBox Search { get; }

    internal TextBox SearchAddress { get; }

    internal ComboBox Theme { get; }

    internal ToggleSwitch Asks { get; }

    internal ToggleSwitch Scripts { get; }

    internal ToggleSwitch DoNotTrack { get; }

    internal ToggleSwitch Revocation { get; }

    internal ToggleSwitch LastTabs { get; }

    internal ToggleSwitch ClearsOnExit { get; }

    internal Button Folder { get; }

    internal SettingRow FolderRow { get; }

    /// <summary>Shows the settings as they are now.</summary>
    public void Sync()
    {
        SettingsValues now = _session.Profile.Settings.Values;
        _isSyncing = true;
        Search.SelectedIndex = (int)now.Search;
        Theme.SelectedIndex = (int)now.Theme;
        (Asks.IsOn, Scripts.IsOn) = (now.AsksWhereToSave, now.RunsScripts);
        (DoNotTrack.IsOn, Revocation.IsOn) = (now.SendsDoNotTrack, now.ChecksRevocation);
        (LastTabs.IsOn, LastTabs.Enabled, ClearsOnExit.IsOn) = (
            now.OpensLastTabs && !now.ClearsOnExit,
            !now.ClearsOnExit,
            now.ClearsOnExit
        );
        if (!SearchAddress.IsFocused && SearchAddress.Text != now.SearchAddress)
            SearchAddress.Text = now.SearchAddress;
        _addressRow.Visible = now.Search == SearchEngine.Custom;
        FolderRow.Description = now.DownloadFolder ?? _session.Host.DownloadsFolder;
        _isSyncing = false;
        RequestHostLayout();
    }

    private static ComboBox Choice(string name, string[] items)
    {
        var box = new ComboBox { AutomationName = name, Width = 180 };
        box.Items.AddRange(items);
        return box;
    }

    private static ToggleSwitch Switch(string name, Action<bool> set)
    {
        var toggle = new ToggleSwitch { AutomationName = name };
        toggle.IsOnChanged += set;
        return toggle;
    }

    private static SettingRow Row(string title, string description, Control content) =>
        new()
        {
            Title = title,
            Description = description,
            Content = content,
        };

    private static LPC.StackPanel Section(string title, params Control[] rows)
    {
        var section = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        section.Add(View.Label(title).FontSize(FontSize.Title).Build());
        foreach (Control row in rows)
            section.Add(row);
        return section;
    }

    private void Change(Func<SettingsValues, SettingsValues> change)
    {
        if (!_isSyncing)
            _session.Profile.Settings.Change(change);
    }

    private void OnSearchAddress(string text)
    {
        if (_isSyncing || text == _session.Profile.Settings.Values.SearchAddress)
            return;
        bool isAddress = BrowserSettings.IsSearchAddress(text);
        SearchAddress.HasError = !isAddress;
        if (isAddress)
            Change(now => now with { SearchAddress = text });
    }

    private async Task PickFolderAsync()
    {
        string now = _session.Profile.Settings.Values.DownloadFolder ?? _session.Host.DownloadsFolder;
        if (await _session.Host.PickFolderAsync(now) is { } folder)
            Change(values => values with { DownloadFolder = folder });
    }
}
