namespace Darkraise.Win32UIDemo.Demos;

using Darkraise.Web;
using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Web;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UIDemo.ComponentDemos;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

internal static partial class WebViewDemos
{
    // The corpus pages and their images, copied beside the demo by its project file.
    private static readonly string Pages = Path.Combine(AppContext.BaseDirectory, "WebPages", "pages");

    private static string Gallery => Path.Combine(Pages, "gallery-grid.html");

    private static string ReviewNotes => Path.Combine(Pages, "review-notes.html");

    public static IEnumerable<Entry> Entries()
    {
        yield return new Entry(
            "WebView",
            IconKind.Globe,
            () =>
                Page(
                    "WebView",
                    "Shows a local HTML page and runs its scripts: the wheel scrolls, Ctrl+wheel and Ctrl+= / Ctrl+- / "
                        + "Ctrl+0 zoom, a drag selects and Ctrl+C copies, Tab moves through links and form controls, Ctrl+F finds. "
                        + "Nothing is fetched from the network.",
                    new WebViewPage()
                )
        );
    }

    private const string FileCode = """
        var view = View.WebView()
            .Source(@"C:\reviews\gallery-grid.html")
            .AutoReload()                                      // reload when the page or its files change
            .OnNavigationRequested((_, e) => Open(e.Location, e.NewWindow))
            .OnLoadFailed((_, e) => ShowError(e.Path, e.Reason))
            .Height(480)
            .Build();
        view.ReportChanged += (_, _) => ShowIssues(view.Report);   // a script's error, after Loaded
        """;

    private const string StringCode = """
        var view = View.WebView().Height(320).Build();
        view.LoadHtml(html, baseDirectory: AppContext.BaseDirectory);
        view.NavigationRequested += (_, e) => status.Text = $"Asked to open {e.Href}";
        """;

    private const string ZoomCode = """
        var view = View.WebView().Source(path).Height(360).Build();
        var zoom = View.Slider().Range(25, 500).Value(100).Build();
        zoom.ValueChanged += percent => view.Zoom = percent / 100;
        view.ZoomChanged += (_, _) => zoom.Value = view.Zoom * 100;
        reset.Click += () => view.Zoom = 1;
        """;

    private const string FormCode = """
        // Every control is drawn by the page; a focused text field gets a live editor over it.
        var view = View.WebView().Source(@"C:\reviews\review-notes.html").Height(480).Build();
        """;

    private const string FindCode = """
        // Ctrl+F and F3 open the same bar; F3 and Shift+F3 step through the matches, Escape closes it.
        var view = View.WebView().Source(@"C:\reviews\review-notes.html").Height(320).Build();
        find.Click += () => view.ShowFindBar("render");
        view.UsesFindBar = false;                          // a host with a find of its own
        """;

    private const string SmallPage = """
        <!DOCTYPE html>
        <html><head><style>
          body { font: 15px/1.5 "Segoe UI", sans-serif; margin: 16px 20px; }
          h2 { margin: 0 0 8px; font-size: 20px; }
          p { margin: 0 0 12px; max-width: 60ch; }
          .row { display: flex; gap: 8px; }
          button { padding: 6px 14px; }
          @media (prefers-color-scheme: dark) { body { background: #1e1f22; color: #e3e3e3; } a { color: #7cb7ff; } }
        </style></head>
        <body>
          <h2>Review summary</h2>
          <p>Three renders are ready. The fog pass changed since round two; see the
             <a href="https://example.com/notes">notes</a> before approving.</p>
          <div class="row">
            <button>Approve all</button>
            <button>Request changes</button>
            <button disabled>Send</button>
          </div>
        </body></html>
        """;

    // Scrolls the demo page to a control of it: to its top, or to its bottom when the page is too short for it.
    internal static void ScrollPageTo(Control target, bool toBottom = false)
    {
        for (Control? ancestor = target.Parent; ancestor is not null; ancestor = ancestor.Parent)
        {
            if (ancestor is ScrollViewer page)
            {
                page.ScrollIntoView(target);
                if (toBottom)
                    page.ScrollBy(Math.Max(0, target.Height - page.Height));
                return;
            }
        }
    }

    // The page's nine sections; the first view is the one tools/capture.sh --state drives most.
    private sealed class WebViewPage : LPC.StackPanel, ICaptureStates
    {
        private readonly WebView _file;
        private readonly WebView _string;
        private readonly WebView _zoomed;
        private readonly WebView _form;
        private readonly WebView _find;
        private readonly WebView _effects;
        private readonly WebView _saving;
        private readonly WebView _fonts;
        private readonly WebView _rightToLeft;
        private readonly CheckBox _animate;
        private readonly Slider _zoom;
        private readonly Label _status = new() { TextColor = ThemeColor.Muted };
        private HoldingLoader? _holding;

        public WebViewPage()
        {
            Gap = LPC.StackGap.Lg;

            _file = View.WebView().Source(Gallery).AutoReload().Height(480).Build();
            _string = View.WebView().Height(240).Build();
            _string.LoadHtml(SmallPage, Pages);
            _string.NavigationRequested += (_, e) => _status.Text = $"Asked to open {e.Href}";
            _status.Text = "Click the link: the page asks its host to open it.";

            _zoomed = View.WebView().Source(Gallery).Height(360).Build();
            _zoom = View.Slider().Range(25, 500).Step(1).Value(100).ValueFormat(v => $"{v:0} %").Build();
            _zoom.ValueChanged += percent => _zoomed.Zoom = Math.Clamp(percent / 100, WebZoom.Minimum, WebZoom.Maximum);
            _zoomed.ZoomChanged += (_, _) => _zoom.Value = Math.Round(_zoomed.Zoom * 100);
            Button reset = View.Button("Reset").Variant(ButtonVariant.Outline).OnClick(() => _zoomed.Zoom = 1).Build();

            _form = View.WebView().Source(ReviewNotes).Height(480).Build();

            _find = View.WebView().Source(ReviewNotes).Height(320).Build();
            Button find = View.Button("Find \"render\"")
                .Variant(ButtonVariant.Outline)
                .OnClick(() => _find.ShowFindBar("render"))
                .Build();

            _effects = View.WebView().Height(380).Build();
            _effects.LoadHtml(EffectsPage, Pages);
            _animate = View.CheckBox("Run animations").Build();
            _animate.IsChecked = true;
            _animate.CheckedChanged += _ => _effects.RunsAnimations = _animate.IsChecked;

            _saving = View.WebView().Height(260).Build();
            _saving.LoadHtml(SavingPage, Pages);

            _fonts = View.WebView().Height(430).Build();
            _fonts.LoadHtml(FontsPage, Environment.GetFolderPath(Environment.SpecialFolder.Fonts));

            _rightToLeft = View.WebView().Height(420).Build();
            _rightToLeft.LoadHtml(RightToLeftPage, Pages);

            Add(Section("Page from a file", FileCode, _file));
            Add(Section("Page from a string", StringCode, _string, _status));
            Add(Section("Zoom", ZoomCode, Row(_zoom, reset), _zoomed));
            Add(Section("Form controls", FormCode, _form));
            Add(Section("Find in page", FindCode, find, _find));
            Add(Section("Effects and animations", EffectsCode, _animate, _effects));
            Add(Section("Saving a file", SavingCode, _saving));
            Add(Section("Fonts of the page", FontsCode, _fonts));
            Add(Section("Right to left", RightToLeftCode, _rightToLeft));
        }

        public IReadOnlyList<string> States { get; } =
        [
            "empty",
            "page",
            "scrolled",
            "selection",
            "zoom-150",
            "hover-link",
            "focus-ring",
            "images-loading",
            "form-controls",
            "tab-switched",
            "lightbox-open",
            "slider-moved",
            "field-focused",
            "details-open",
            "find-bar",
            "effects",
            "effects-zoomed",
            "saving",
            "fonts",
            "fonts-zoomed",
            "right-to-left",
        ];

        public async Task EnterAsync(string state)
        {
            await ResetAsync();
            WebView shown = _file;
            switch (state)
            {
                case "empty":
                    _file.Source = null;
                    break;
                case "scrolled":
                    if (_file.BoxOf("body") is { } body)
                        _file.ScrollBy(0, (float)((body.Height - _file.Height) / 2 / _file.Zoom));
                    _file.AlwaysShowScrollbars = true;
                    break;
                case "selection":
                    _file.SelectElements("#card-1 .name", "#card-1 .note");
                    break;
                case "zoom-150":
                    _zoomed.Zoom = 1.5;
                    shown = _zoomed;
                    break;
                case "hover-link":
                    Reveal(_file, "footer a");
                    _file.HoverElement("footer a");
                    break;
                case "focus-ring":
                    // The page has two links; a third Tab would leave it.
                    for (int i = 0; i < 2; i++)
                        _file.PressKey("Tab");
                    break;
                case "images-loading":
                    _holding = new HoldingLoader();
                    _file.ResourceLoader = _holding;
                    await LoadAsync(_file, _file.Reload);
                    break;
                case "form-controls":
                    _form.HoverElement("#reset");
                    _form.FocusElement("#copy");
                    shown = _form;
                    break;
                case "tab-switched":
                    await ShowAsync("tabs.html");
                    _file.ClickElement("#tab-fbx");
                    break;
                case "lightbox-open":
                    await ShowAsync("lightbox.html");
                    _file.ClickElement("#thumb-3");
                    await IdleAsync(_file, Task.Delay(LoadLimit));
                    break;
                case "slider-moved":
                    await ShowAsync("before-after-slider.html");
                    _file.SetFieldValue("#slider", "30");
                    break;
                case "field-focused":
                    _form.FocusElement("#note-1");
                    shown = _form;
                    break;
                case "find-bar":
                    _find.ShowFindBar("render");
                    shown = _find;
                    break;
                case "effects":
                    _effects.RunsAnimations = false;
                    _effects.ScrollBy(0, 40);
                    shown = _effects;
                    break;
                case "effects-zoomed":
                    _effects.RunsAnimations = false;
                    _effects.Zoom = 1.5;
                    shown = _effects;
                    break;
                case "saving":
                    _saving.HoverElement("#csv");
                    shown = _saving;
                    break;
                case "fonts":
                    shown = _fonts;
                    break;
                case "fonts-zoomed":
                    _fonts.Zoom = 1.5;
                    shown = _fonts;
                    break;
                case "right-to-left":
                    shown = _rightToLeft;
                    break;
                case "details-open":
                    Reveal(_form, "#guidelines");
                    _form.ClickElement("#guidelines > summary");
                    shown = _form;
                    break;
            }
            // These two show the page's last elements.
            ScrollPageTo(shown, toBottom: state is "hover-link" or "focus-ring");
        }

        public Task LeaveAsync() => ResetAsync();

        private Task ShowAsync(string page) => LoadAsync(_file, () => _file.Source = Path.Combine(Pages, page));

        // Scrolls a view to put an element in its middle, as far as the page goes.
        private static void Reveal(WebView view, string selectors)
        {
            if (view.BoxOf(selectors) is { } box)
                view.ScrollBy(0, (float)((box.Y - view.Height / 2) / view.Zoom));
        }

        // Every view back to its page at the top, unzoomed, with nothing held.
        private async Task ResetAsync()
        {
            _file.AlwaysShowScrollbars = false;
            _zoomed.Zoom = 1;
            _find.CloseFindBar();
            _effects.RunsAnimations = _animate.IsChecked;
            _effects.Zoom = 1;
            _effects.ScrollBy(0, -1_000_000);
            _fonts.Zoom = 1;
            if (_holding is { } holding)
            {
                _holding = null;
                _file.ResourceLoader = null;
                holding.Dispose();
            }
            await LoadAsync(
                _file,
                () =>
                {
                    if (_file.Source == Gallery)
                        _file.Reload();
                    else
                        _file.Source = Gallery;
                }
            );
            _file.ScrollBy(0, -1_000_000);
            await LoadAsync(_form, _form.Reload);
        }

        private static readonly TimeSpan LoadLimit = TimeSpan.FromSeconds(5);

        // Starts a load and waits for it to end (at most five seconds, so a capture never hangs).
        private static async Task LoadAsync(WebView view, Action start)
        {
            var done = new TaskCompletionSource();
            void Loaded(object? sender, EventArgs e) => done.TrySetResult();
            void Failed(object? sender, WebLoadFailedEventArgs e) => done.TrySetResult();
            view.Loaded += Loaded;
            view.LoadFailed += Failed;
            try
            {
                var limit = Task.Delay(LoadLimit);
                start();
                await Task.WhenAny(done.Task, limit);
                await IdleAsync(view, limit);
            }
            finally
            {
                view.Loaded -= Loaded;
                view.LoadFailed -= Failed;
            }
        }

        // Images decode after Loaded, or after a script asked for one: a capture waits for them too, within the limit.
        private static async Task IdleAsync(WebView view, Task limit)
        {
            while (view.IsBusy && !limit.IsCompleted)
                await Task.Delay(50);
        }

        private static Control Row(params Control[] items)
        {
            var row = new LPC.WrapPanel { HSpacing = ThemeManager.Current.SpacingMd, VSpacing = ThemeManager.Current.SpacingSm };
            foreach (Control item in items)
                row.Add(item);
            return row;
        }
    }

    // Reads files as the default loader does, but holds every read of a file after its first (the header read the
    // layout needs) until disposed: the images-loading state shows each image's box before its pixels arrive.
    private sealed class HoldingLoader : IResourceLoader, IDisposable
    {
        private static readonly IResourceLoader Local = new WebPageOptions { TextMeasurer = null! }.ResourceLoader;
        private readonly HashSet<string> _seen = [];
        private readonly ManualResetEventSlim _release = new();

        public ResourceLoadResult Load(string location, int maxBytes, CancellationToken cancellationToken)
        {
            bool first;
            lock (_seen)
                first = _seen.Add(location);
            if (!first && !location.EndsWith(".html", StringComparison.OrdinalIgnoreCase))
                WaitHandle.WaitAny([_release.WaitHandle, cancellationToken.WaitHandle]);
            return Local.Load(location, maxBytes, cancellationToken);
        }

        public void Dispose() => _release.Set();
    }
}
