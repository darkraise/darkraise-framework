using Darkraise.Browser.Model;
using Darkraise.Samples.WebViewer;
using Darkraise.Web;
using Darkraise.Web.Networking;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Web;

namespace Darkraise.Browser.Views;

/// <summary>A page of the browser itself, which a tab shows in place of a web page.</summary>
internal enum InnerPage
{
    None,
    Bookmarks,
    History,
    Downloads,
    Settings,
}

/// <summary>One tab with its web view: what the user and the page do is told to the tab, and what the tab says is done.</summary>
internal sealed class TabPage : IDisposable
{
    // A page that asks on and on is not heard after these.
    private const int MaxQuestions = 8;

    private readonly BrowserSession _session;
    private readonly Queue<PageQuestion> _questions = [];
    private WebOrigin? _covered;
    private InnerPage _inner;
    private Visit? _visit;
    private bool _isLoadingByItself;
    private bool _isSettingZoom;
    private bool _isDisposed;
    private ReadOnlyMemory<byte> _paintedIcon;
    private CustomIconPainter? _iconPainter;

    public TabPage(BrowserSession session, BrowserTab tab)
    {
        (_session, Tab) = (session, tab);
        tab.Changed += (_, _) => Changed?.Invoke();
    }

    /// <summary>Raised when something that the window shows of the tab has changed.</summary>
    public event Action? Changed;

    public BrowserTab Tab { get; }

    /// <summary>The web view; null before the first load.</summary>
    public WebView? View { get; private set; }

    /// <summary>The web view with the panel of what the page could not show; null before the first load.</summary>
    public PageIssueView? Issues { get; private set; }

    /// <summary>The page of the browser itself that covers the web page.</summary>
    public InnerPage Inner
    {
        get => _inner;
        set
        {
            if (_inner == value)
                return;
            _inner = value;
            Changed?.Invoke();
        }
    }

    /// <summary>The question that waits for the user; null for none, also while the page that asks it is not to be seen.</summary>
    public PageQuestion? Question =>
        Inner == InnerPage.None && !Tab.CoversPage && _questions.TryPeek(out PageQuestion? question) ? question : null;

    /// <summary>Whether the tab shows the start page and goes nowhere.</summary>
    public bool IsUnused => Tab.State == TabState.Empty && Tab.Waiting is null && Inner == InnerPage.None && Tab.Draft is null;

    public string Title => Inner == InnerPage.None ? Tab.Title : Inner.ToString();

    public string BarText => Inner == InnerPage.None || Tab.Draft is not null ? Tab.BarText : "";

    public SecurityMark Security => Inner == InnerPage.None ? Tab.Security : SecurityMark.None;

    public bool CanGoBack => Inner != InnerPage.None || Tab.CanGoBack;

    public bool CanGoForward => Inner == InnerPage.None && Tab.CanGoForward;

    /// <summary>Whether a web page can be seen, to search in, to zoom and to keep as a bookmark.</summary>
    public bool ShowsPage => Inner == InnerPage.None && Tab.Area == TabArea.Page;

    /// <summary>Paints the page's own icon; null without one.</summary>
    public CustomIconPainter? IconPainter =>
        Tab.Icon == TabIcon.Site && Tab.SiteIcon is { } icon && icon.Equals(_paintedIcon) ? _iconPainter : null;

    /// <summary>The user goes where a typed text leads.</summary>
    public void Go(AddressTarget target)
    {
        LeaveInner();
        Tab.Go(target);
        Load(new WebNavigation { Address = target.Address });
    }

    /// <summary>The user goes to an address of the browser's lists.</summary>
    public void Go(string address)
    {
        LeaveInner();
        Tab.Go(address);
        Load(new WebNavigation { Address = address });
    }

    /// <summary>The user goes to the address that the address bar shows, as it is.</summary>
    public void GoAgain()
    {
        if (Tab.State == TabState.Loading || Tab.Address.Length == 0)
            return;
        LeaveInner();
        if (Tab.CanReload)
            Tab.GoAgain();
        else
            Tab.Go(Tab.Address);
        Load(new WebNavigation { Address = Tab.Address, ReplacesEntry = View?.Address == Tab.Address });
    }

    /// <summary>Gets whether <see cref="Duplicate"/> opens anything: not for an address that gave no page.</summary>
    public bool CanDuplicate => Tab.Waiting is not null || Tab.Area == TabArea.Page && View?.HistoryIndex >= 0;

    /// <summary>Opens another tab with the page shown, in the name of the page that led to it.</summary>
    public void Duplicate()
    {
        if (Tab.Waiting is { } address)
            _session.OpenTab().Go(address);
        else if (CanDuplicate && View!.CopyNavigation() is { } navigation)
        {
            TabPage page = _session.OpenTab();
            page.Tab.Go(navigation.Address);
            page.Load(navigation);
        }
    }

    /// <summary>A page leads there.</summary>
    public void Follow(WebNavigation navigation)
    {
        Tab.Go(navigation.Address, byPage: true);
        Load(navigation, byItself: !navigation.IsUsers);
    }

    /// <summary>Goes some places through the history of web pages, out of a page of the browser itself.</summary>
    /// <returns>Whether there was somewhere to go.</returns>
    public bool Step(int by)
    {
        if (View is not { } view || by == 0 || view.HistoryIndex + by is var at && (at < 0 || at >= view.History.Count))
            return false;
        LeaveInner();
        LeaveStart();
        RefuseQuestions();
        _isLoadingByItself = false;
        Tab.Go(view.History[at].Address);
        if (!view.Go(by))
            _session.Host.Notify("That page cannot be shown again.", isError: false);
        EndQuietLoad();
        return true;
    }

    /// <summary>Goes back: from a page of the browser itself or the start page to what they cover, else to the page before.</summary>
    /// <returns>Whether there was somewhere to go.</returns>
    public bool Back()
    {
        if (Inner == InnerPage.None)
            return LeaveStart() || Step(View?.BackOffset ?? 0);
        LeaveInner();
        return true;
    }

    public bool Forward() => Step(View?.ForwardOffset ?? 0);

    /// <summary>
    /// Loads the page again; a hard reload takes nothing that was kept. By itself it also does so below a page of the browser, and
    /// leaves alone what the user is typing.
    /// </summary>
    public void Reload(bool isHard = false, bool byItself = false)
    {
        if (!Tab.CanReload || Inner != InnerPage.None && !byItself)
            return;
        RefuseQuestions();
        _isLoadingByItself = byItself;
        Tab.GoAgain(byItself);
        if (isHard)
            View?.ReloadWithoutCache();
        else
            View?.Reload();
        EndQuietLoad();
    }

    public void Stop()
    {
        if (!Tab.CanStop)
            return;
        View?.StopLoading();
        Tab.Stop();
    }

    /// <summary>Shows the start page; Back leads to the page again.</summary>
    public void ShowStart()
    {
        View?.StopLoading();
        LeaveInner();
        RefuseQuestions();
        _covered = View?.Address is { } address ? WebOrigin.Of(address) : null;
        Tab.ShowStart();
    }

    /// <summary>Does what a button of the error page says.</summary>
    public void Act(ErrorAction action)
    {
        switch (action)
        {
            case ErrorAction.TryAgain:
                Reload();
                break;
            case ErrorAction.GoBack:
                if (!Back())
                    ShowStart();
                break;
            case ErrorAction.OpenAnyway:
                Go(Tab.Address);
                break;
        }
    }

    public void Zoom(int direction)
    {
        if (View is { } view && ShowsPage)
            view.Zoom = direction == 0 ? 1 : WebZoom.Step(view.Zoom, direction);
    }

    /// <summary>Follows what the user has set: at once, but for the scripts, which count from the next load.</summary>
    public void TakeSettings(SettingsValues settings)
    {
        if (View is not { } view)
            return;
        view.RunsScripts = settings.RunsScripts;
        ShowZoom(view);
    }

    /// <summary>Answers the question that waits.</summary>
    public void Answer(bool agrees)
    {
        if (!_questions.TryDequeue(out PageQuestion? question))
            return;
        (agrees ? question.Accept : question.Refuse)();
        Changed?.Invoke();
    }

    public void Dispose()
    {
        if (_isDisposed)
            return;
        _isDisposed = true;
        RefuseQuestions();
        if (Issues is { IsDisposed: false } issues)
            issues.Dispose();
    }

    private void LeaveInner() => Inner = InnerPage.None;

    // What was asked for on the start page is given up. False when there is no page below it, also because the load has just
    // brought one.
    private bool LeaveStart()
    {
        if (!Tab.CoversPage)
            return false;
        View?.StopLoading();
        return Tab.ReturnToPage();
    }

    private void Load(WebNavigation navigation, bool byItself = false)
    {
        RefuseQuestions();
        _isLoadingByItself = byItself;
        (View ?? Make()).Navigate(navigation);
        EndQuietLoad();
    }

    private WebView Make()
    {
        WebView view = _session.MakeView();
        View = view;
        view.Network = _session.Network;
        view.Storage = _session.Profile.Storage;
        view.TemporaryFolder = _session.PageFolder;
        view.RunsScripts = _session.Profile.Settings.Values.RunsScripts;
        view.AutomationName = "Page";
        view.MessageCaption = () => IsSeen ? $"Message from {SiteOf(view, orElse: "this page")}" : null;
        view.Loaded += (_, _) => OnLoaded(view);
        view.Completed += (_, _) => OnCompleted(view);
        view.LoadFailed += (_, e) => OnFailed(e);
        view.ProgressChanged += (_, _) => OnProgress(view);
        view.HistoryChanged += (_, _) => Tab.ShowHistory(view.Address, view.CanGoBack, view.CanGoForward);
        view.TitleChanged += (_, _) => OnTitle(view);
        view.ReportChanged += (_, _) => OnReport(view);
        view.ZoomChanged += (_, _) => OnZoom(view);
        view.NavigationRequested += (_, e) => OnNavigation(view, e);
        view.DownloadRequested += (_, e) => OnDownload(view, e);
        view.HoveredLinkChanged += (_, _) => Changed?.Invoke();
        view.ContextMenuRequested += (_, e) => ShowMenu(view, e);
        view.PrintRequested += (_, _) => _session.Host.Notify("This browser does not print yet.", isError: false);
        Issues = new PageIssueView(view, "Copy report")
        {
            ToShown = DisplayText.Line,
            HidesWhenClosed = true,
            SummaryOf = count => $"What this page could not show: {count}",
            ActionFor = item => item.Kind == PageIssueKind.LocalNetwork ? AllowButton(view) : null,
        };
        _session.RaisePageMade(this);
        return view;
    }

    // For the site whose page was refused something, and for no page that takes its place before the click.
    private Button? AllowButton(WebView view)
    {
        if (view.Address is not { } address || WebOrigin.Of(address) is not { IsOpaque: false } origin)
            return null;
        var button = new Button { Text = $"Allow for {DisplayText.Site(address)}", Variant = ButtonVariant.Outline };
        // The page brings the rows, and each new one makes them all anew, perhaps below the pointer.
        var guard = new ClickGuard(_session.Clock, _session.Host);
        guard.Show(button);
        button.Click += () =>
        {
            if (!guard.Takes() || Tab.State != TabState.Loaded || !WebOrigin.Of(view.Address ?? "").Equals(origin))
                return;
            _session.AllowLocalNetwork(origin);
            Reload();
        };
        return button;
    }

    // A page may speak before it is shown, while it loads. The one below the start page is still there then, and says nothing.
    private bool IsSeen =>
        _session.Active == this
        && Inner == InnerPage.None
        && !IsOfPageBelow
        && !(Tab.CoversPage && View?.Address is { } address && _covered is { } covered && IsOf(address, covered));

    private static bool IsOf(string address, WebOrigin origin) =>
        WebOrigin.Of(address) is var its && (its.IsOpaque ? origin.IsOpaque : its.Equals(origin));

    // The page below the start page runs on. Whatever it does, the tab stays with the user.
    private bool IsOfPageBelow => Tab.CoversPage && Tab.State != TabState.Loading;

    private void OnLoaded(WebView view)
    {
        if (IsOfPageBelow)
            return;
        string address = view.Address ?? view.Source ?? "";
        Tab.ShowLoaded(address, view.Title, !view.IsComplete);
        ShowReport(view);
        ShowZoom(view);
        if (view.Source is { } path)
            _session.Profile.Recent.Add(path);
        else
            // A page that goes on by itself has one place in the history, however far it goes.
            _visit = _session.Profile.History.Add(address, view.Title, _isLoadingByItself ? _visit : null);
        _session.SaveCookies();
        // The report and the zoom came after the tab was told.
        Changed?.Invoke();
    }

    // Its files are there: also the scripts that name another icon, and the cookies that came with them.
    private void OnCompleted(WebView view)
    {
        Tab.ShowComplete();
        if (IsOfPageBelow)
            return;
        ShowReport(view);
        _session.SaveCookies();
        _ = ReadIconAsync(view, view.Address ?? view.Source ?? "");
        Changed?.Invoke();
    }

    private void OnFailed(WebLoadFailedEventArgs e)
    {
        if (e.KeepsPage)
        {
            Tab.KeepPage();
            if (IsOfPageBelow)
                return;
            _session.Host.Notify($"The file could not be saved: {DisplayText.Line(e.Reason)}", isError: true);
            return;
        }
        if (IsOfPageBelow)
            return;
        var failure = new TabFailure(e.Address ?? e.Path, e.NetworkFailure, e.Status, e.Reason);
        if (Tab.Fail(failure) is { } next)
            Load(new WebNavigation { Address = next, ReplacesEntry = true }, _isLoadingByItself);
    }

    private void OnProgress(WebView view)
    {
        // A script or a refresh of the page goes through the history by itself.
        if (view.IsLoading && Tab.State != TabState.Loading && view.Progress.Address is { Length: > 0 } address)
        {
            if (Tab.CoversPage)
            {
                _session.Host.Post(() =>
                {
                    if (!_isDisposed && IsOfPageBelow)
                        view.StopLoading();
                });
                return;
            }
            _isLoadingByItself = true;
            Tab.Go(address, byPage: true);
        }
        Tab.ShowProgress(view.Progress);
        // Which event tells how a load has ended comes after this one.
        if (!view.IsLoading)
            _session.Host.Post(EndQuietLoad);
    }

    // A load that gave no page, no file and no failure: a place in the page, or an answer without content.
    private void EndQuietLoad()
    {
        if (!_isDisposed && View is { IsLoading: false })
            Tab.KeepPage();
    }

    private void OnTitle(WebView view)
    {
        Tab.ShowTitle(view.Title);
        if (view.Source is null && view.Address is { } address)
            _session.Profile.History.SetTitle(address, view.Title);
    }

    private void OnReport(WebView view)
    {
        ShowReport(view);
        Changed?.Invoke();
    }

    private void ShowReport(WebView view)
    {
        Issues!.Show(view.Report, []);
        if (view.HasStopped)
            Tab.ShowStopped();
    }

    private void OnZoom(WebView view)
    {
        if (!_isSettingZoom && view.Address is { } address)
            _session.Profile.Settings.SetZoom(address, view.Zoom);
        Changed?.Invoke();
    }

    private void ShowZoom(WebView view)
    {
        if (view.Address is not { } address)
            return;
        _isSettingZoom = true;
        view.Zoom = _session.Profile.Settings.ZoomOf(address);
        _isSettingZoom = false;
    }

    private void OnNavigation(WebView view, WebNavigationEventArgs e)
    {
        if (Tab.CoversPage)
            return;
        if (e.Navigation is { } navigation)
        {
            if (e.NewWindow)
                _session.OpenTab(!e.InBackground, Tab).Follow(navigation);
            else
                Follow(navigation);
            return;
        }
        if (ProgramAddress.Read(e.Location) is not { } program)
            return;
        Ask(
            new PageQuestion(
                $"{SiteOf(view)} wants to open a \"{program.Scheme}\" link in another program: {DisplayText.Address(program.Address)}",
                "Open program",
                () =>
                {
                    if (_session.Host.Open(program) is { } reason)
                        _session.Host.Notify(reason, isError: true);
                },
                () => { }
            )
        );
    }

    private void OnDownload(WebView view, WebDownloadRequestedEventArgs e)
    {
        NetworkResponse answer = e.Answer;
        if (e.IsMadeByPage ? Tab.CoversPage : IsOfPageBelow)
        {
            answer.Dispose();
            return;
        }
        // One that the page made ends no load.
        bool closes = !e.IsMadeByPage && Tab.TakeDownload() && (e.IsOfUser || Tab.Opener is { IsClosed: false });
        if (e.IsOfUser)
        {
            _ = _session.SaveAsync(answer, e.SuggestedName);
        }
        else
        {
            // The tab that the file alone was opened in goes, so its opener asks.
            TabPage asked = closes ? _session.PageOf(Tab.Opener!) : this;
            string name = e.SuggestedName;
            asked.Ask(
                new PageQuestion(
                    $"{SiteOf(view, answer.Address)} wants to save the file \"{DisplayText.Line(name)}\"",
                    "Save",
                    () => _ = _session.SaveAsync(answer, name),
                    answer.Dispose
                )
            );
        }
        if (closes)
            _session.Tabs.Close(Tab);
    }

    private static string SiteOf(WebView view, string? address = null, string orElse = "This page") =>
        DisplayText.Site(view.Address ?? address ?? "") is { Length: > 0 } site ? site : orElse;

    private void Ask(PageQuestion question)
    {
        if (_isDisposed || _questions.Count >= MaxQuestions)
        {
            question.Refuse();
            return;
        }
        _questions.Enqueue(question);
        Changed?.Invoke();
    }

    private void RefuseQuestions()
    {
        while (_questions.TryDequeue(out PageQuestion? question))
            question.Refuse();
    }

    private async Task ReadIconAsync(WebView view, string address)
    {
        if (await view.ReadIconAsync() is not { IsEmpty: false } bytes)
            return;
        CustomIconPainter? painter = await Task.Run(() => SiteIcon.Read(bytes));
        if (painter is null)
            return;
        _session.Host.Post(() =>
        {
            if (_isDisposed)
                return;
            (_paintedIcon, _iconPainter) = (bytes, painter);
            Tab.ShowIcon(address, bytes);
        });
    }

    private void ShowMenu(WebView view, WebContextMenuEventArgs e)
    {
        List<MenuItem> items = [];
        void Add(string text, IconKind icon, Action act, bool isEnabled = true) =>
            items.Add(Menus.Item(text, icon, act, isEnabled));
        if (e.Link is { } link)
        {
            Add("Open link in new tab", IconKind.ExternalLink, e.OpenLink);
            Add("Copy link address", IconKind.Link, () => _session.Host.Copy(link));
            items.Add(MenuItem.Separator());
        }
        Add("Back", IconKind.ArrowLeft, () => Back(), CanGoBack);
        Add("Forward", IconKind.ArrowRight, () => Forward(), CanGoForward);
        Add("Reload", IconKind.RotateCw, () => Reload(), Tab.CanReload);
        items.Add(MenuItem.Separator());
        Add("Copy", IconKind.Copy, view.Copy, view.SelectedText.Length > 0);
        Add("Select all", IconKind.TextSelect, view.SelectAll);
        Add("Find in page", IconKind.Search, view.ShowFindBar);
        _session.Host.ShowMenu(items, view, atPointer: true);
    }
}
