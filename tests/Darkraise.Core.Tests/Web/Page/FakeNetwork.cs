using System.Text;
using Darkraise.Css;
using Darkraise.Imaging.Svg;
using Darkraise.Tests.Layout;
using Darkraise.Tests.Web.Bindings;
using Darkraise.Web;
using Darkraise.Web.Networking;

namespace Darkraise.Tests.Web.Page;

// Web servers whose answers a test gives, by address; what no test gave is a 404 without a body. An address that is held
// answers when it is let go.
internal sealed class FakeNetwork : IPageNetwork
{
    private readonly Dictionary<string, Func<string, NetworkResponse>> _answers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TaskCompletionSource> _held = new(StringComparer.Ordinal);

    internal List<NetworkRequest> Requests { get; } = [];

    internal IEnumerable<string> Asked => Requests.Select(request => request.Address);

    internal List<CancellationToken> Tokens { get; } = [];

    internal string Cookies { get; set; } = "";

    public string UserAgent { get; init; } = "Mozilla/5.0 (Tests)";

    internal List<(string Address, string Cookie)> CookiesSet { get; } = [];

    internal FakeNetwork Html(string address, string html) => Give(address, "text/html", html);

    internal FakeNetwork Give(
        string address,
        string? type,
        string body,
        int status = 200,
        string? charset = null,
        params (string Name, string Value)[] headers
    ) => Give(address, type, Encoding.UTF8.GetBytes(body), status, charset, headers);

    internal FakeNetwork Give(
        string address,
        string? type,
        byte[] body,
        int status = 200,
        string? charset = null,
        params (string Name, string Value)[] headers
    ) => Give(address, asked => Answer(asked, type, body, status, charset, headers));

    internal FakeNetwork Give(string address, Func<string, NetworkResponse> answer)
    {
        _answers[address] = answer;
        return this;
    }

    internal static NetworkResponse Answer(
        string address,
        string? type,
        byte[] body,
        int status = 200,
        string? charset = null,
        params (string Name, string Value)[] headers
    ) =>
        new(address, status, new MemoryStream(body))
        {
            MediaType = type,
            Charset = charset,
            Headers = [.. headers.Select(header => new NetworkHeader(header.Name, header.Value))],
        };

    internal FakeNetwork Fail(string address, NetworkFailure failure, string reason) =>
        Give(address, asked => NetworkResponse.Failed(asked, failure, reason));

    internal FakeNetwork Hold(string address)
    {
        _held[address] = new TaskCompletionSource();
        return this;
    }

    internal void LetGo(string address) => _held[address].SetResult();

    public async Task<NetworkResponse> SendAsync(NetworkRequest request, CancellationToken cancellationToken = default)
    {
        Requests.Add(request);
        Tokens.Add(cancellationToken);
        string address = request.Address.Split('#')[0];
        if (_held.TryGetValue(address, out TaskCompletionSource? held))
            await held.Task.WaitAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return _answers.TryGetValue(address, out Func<string, NetworkResponse>? answer)
            ? answer(request.Address)
            : Answer(request.Address, null, [], 404);
    }

    public string GetScriptCookies(string address, NetworkInitiator page) => Cookies;

    public void SetScriptCookie(string address, NetworkInitiator page, string cookie) => CookiesSet.Add((address, cookie));

    // A page with this network, with nothing loaded.
    internal NetworkPage Page(
        IResourceLoader? loader = null,
        double pixelRatio = 1,
        WebLimits? limits = null,
        WebStorage? storage = null,
        IFieldEditorHost? editor = null,
        ISvgRasterizer? rasterizer = null,
        bool fonts = true,
        string? folder = null
    )
    {
        var log = new List<string>();
        var host = new ManualWebHost();
        WebPage page = WebPage.Create(
            new WebPageOptions
            {
                TextMeasurer = WebUnitLayout.Measurer(),
                ResourceLoader = loader ?? LocalResourceLoader.Instance,
                Network = this,
                Storage = storage,
                FieldEditor = editor,
                SvgRasterizer = rasterizer,
                Limits = limits ?? WebLimits.Default,
                TemporaryFolder = folder,
                LoadsFonts = fonts,
                Media = new CssMedia
                {
                    ViewportWidth = 800,
                    ViewportHeight = 600,
                    DevicePixelRatio = pixelRatio,
                },
                ScriptConsole = (_, line) => log.Add(line),
            },
            host
        );
        return new NetworkPage(page, host, log);
    }

    // A page of this network, loaded and laid out once.
    internal NetworkPage Open(string address, WebStorage? storage = null)
    {
        NetworkPage page = Page(storage: storage);
        Assert.True(page.Load(new WebNavigation { Address = address }).IsLoaded);
        return page;
    }

    internal NetworkPage OpenHtml(string html, string address = "https://site.test/dir/page.html") =>
        Html(address.Split('#')[0], html).Open(address);
}

internal sealed class NetworkPage : IDisposable
{
    private readonly Scripted.Page _scripted;

    internal NetworkPage(WebPage view, ManualWebHost host, List<string> log)
    {
        _scripted = new Scripted.Page(view, host, log);
        view.NavigationRequested += (_, e) => Asked.Add(e);
    }

    internal WebPage View => _scripted.View;

    internal ManualWebHost Host => _scripted.Host;

    internal List<string> Log => _scripted.Log;

    // What the page asked its host to go to.
    internal List<WebNavigationEventArgs> Asked { get; } = [];

    internal WebNavigation Next => Assert.Single(Asked).Navigation!;

    internal WebLoadResult Load(WebNavigation navigation)
    {
        Task<WebLoadResult> load = View.LoadAsync(navigation);
        Host.RunUntilIdle();
        Assert.True(load.IsCompletedSuccessfully);
        View.Update();
        return load.Result;
    }

    // Goes where the page asked to.
    internal WebLoadResult Follow()
    {
        WebNavigation next = Next;
        Asked.Clear();
        return Load(next);
    }

    // Goes through the history; null when that needs no load.
    internal WebLoadResult? Go(int by)
    {
        Task<WebLoadResult>? load = View.GoAsync(by);
        Settle();
        View.Update();
        return load is { IsCanceled: false } ? load.Result : null;
    }

    // The history's addresses without the site, the one shown in brackets.
    internal string Places =>
        string.Join(
            ' ',
            View.History.Select(
                (entry, index) =>
                {
                    string place = entry.Address.Replace("https://site.test", "", StringComparison.Ordinal);
                    return index == View.HistoryIndex ? $"[{place}]" : place;
                }
            )
        );

    internal string Eval(string source) => _scripted.Eval(source);

    internal void Run(string script) => Assert.Null(View.Dom!.Engine.Evaluate(script).Error);

    internal void Settle() => _scripted.Settle();

    internal void Advance(double milliseconds) => _scripted.Advance(milliseconds);

    internal IEnumerable<(PageIssueKind Kind, string Message)> Issues =>
        View.Report.Items.Select(item => (item.Kind, item.Message));

    public void Dispose() => _scripted.Dispose();
}
