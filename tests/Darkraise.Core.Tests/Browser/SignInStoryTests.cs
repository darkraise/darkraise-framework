using Darkraise.Browser.Model;
using Darkraise.Tests.Web.Networking;
using Darkraise.Tests.Web.Page;

namespace Darkraise.Tests.Browser;

// A user signs in at a site, closes the browser and comes back: its pages, its network and its profile together.
[Trait("Category", "Webview")]
public sealed class SignInStoryTests
{
    private const string Html = "Content-Type: text/html; charset=utf-8";
    private const string Site = "https://mail.example/";

    private readonly MemoryProfile _disk = new();
    private readonly List<string> _opened = [];

    private BrowserProfile Start(PageSites sites)
    {
        var profile = new BrowserProfile(_disk, _disk, _disk, act => act(), TimeProvider.System);
        sites.Network.ImportCookies(profile.Cookies.Read());
        return profile;
    }

    private static async Task EndAsync(PageSites sites, BrowserProfile profile)
    {
        profile.Cookies.Save(sites.Network.ExportCookies());
        await profile.CloseAsync();
        sites.Restart();
    }

    // A session lasts as long as the browser runs, and a remembered user gets another one.
    private byte[] Answer(PageAsk ask)
    {
        string[] cookies = (ask.Header("Cookie") ?? "").Split("; ");
        string? session = _opened.Find(id => cookies.Contains($"session={id}"));
        switch (ask.Line)
        {
            case "POST /login" when ask.Body == "user=ada&password=a+b%26c&remember=on":
                return PageSites.Reply(
                    303,
                    "",
                    "Location: /",
                    Open(),
                    "Set-Cookie: remember=r1; Max-Age=2592000; Path=/; HttpOnly; Secure; SameSite=Lax"
                );
            case "POST /login":
                return PageSites.Reply(200, "<title>Wrong</title><p>Wrong name or password", Html);
            case "POST /logout":
                return PageSites.Reply(
                    303,
                    "",
                    "Location: /",
                    "Set-Cookie: session=; Max-Age=0; Path=/",
                    "Set-Cookie: remember=; Expires=Thu, 01 Jan 1970 00:00:00 GMT; Path=/"
                );
            case "GET /api/me":
                return session is null
                    ? PageSites.Reply(401)
                    : PageSites.Reply(200, """{"name":"Ada"}""", "Content-Type: application/json");
        }
        bool isRemembered = cookies.Contains("remember=r1");
        if (session is null && !isRemembered)
            return PageSites.Reply(
                200,
                """
                <!doctype html><title>Sign in</title><script></script>
                <form method=post action=/login><input name=user><input name=password type=password>
                <input name=remember type=checkbox checked><button>Sign in</button></form>
                """,
                Html
            );
        const string Inbox = """
            <!doctype html><title>Inbox</title><p id=name></p><form method=post action=/logout><button>Sign out</button></form>
            <button id=dark onclick="localStorage.setItem('theme', JSON.stringify({ dark: true, by: 'user' }))">Dark</button>
            <script>
              const theme = () => document.documentElement.className = JSON.parse(localStorage.getItem('theme') ?? '{}').dark ? 'dark' : 'light';
              theme();
              addEventListener('storage', (e) => { if (e.key === 'theme') theme() });
              sessionStorage.visits = Number(sessionStorage.visits ?? 0) + 1;
              fetch('/api/me').then((r) => r.json()).then(({ name }) => { document.querySelector('#name').textContent = `${name} ${sessionStorage.visits} [${document.cookie}]` });
            </script>
            """;
        return session is null ? PageSites.Reply(200, Inbox, Html, Open()) : PageSites.Reply(200, Inbox, Html);

        string Open()
        {
            _opened.Add($"s{_opened.Count + 1}");
            return $"Set-Cookie: session={_opened[^1]}; Path=/; HttpOnly; Secure";
        }
    }

    [Fact]
    public async Task A_user_stays_signed_in_over_a_restart_until_signing_out()
    {
        await using var sites = new PageSites();
        sites.Serve("mail.example", Answer, tls: true);

        BrowserProfile profile = Start(sites);
        using (var tab = new OpenedPage(sites, profile.Storage))
        using (var other = new OpenedPage(sites, profile.Storage))
        {
            tab.Load(Site);
            Assert.Equal("Sign in", tab.View.Title);
            Submit(tab, "ada", "wrong");
            Assert.Equal("Wrong", tab.View.Title);
            tab.Load(Site);
            Submit(tab, "ada", "a b&c");
            Assert.Equal(("Inbox", Site), (tab.View.Title, tab.View.Address));
            tab.RunUntil(() => Name(tab) == "Ada 1 []");
            Assert.Equal("light", Theme(tab));

            // Another tab is signed in as well, and hears what the first one keeps; what is of the tab alone it has not.
            other.Load(Site);
            other.RunUntil(() => Name(other) == "Ada 1 []");
            WebInteraction.Click(tab.View, "#dark");
            other.RunUntil(() => Theme(other) == "dark");
            tab.Load(Site);
            tab.RunUntil(() => Name(tab) == "Ada 2 []");
            Assert.Equal("dark", Theme(tab));
        }
        await EndAsync(sites, profile);
        Assert.Equal(["s1"], _opened);

        profile = Start(sites);
        using (var tab = new OpenedPage(sites, profile.Storage))
        {
            tab.Load(Site);
            tab.RunUntil(() => Name(tab) == "Ada 1 []");
            Assert.Equal((true, "dark"), (_opened.SequenceEqual(["s1", "s2"]), Theme(tab)));
            Assert.Equal("remember=r1", sites.Asked.Last(ask => ask.Line == "GET /").Header("Cookie"));

            WebInteraction.Click(tab.View, "form button");
            tab.Follow();
            Assert.Equal("Sign in", tab.View.Title);
        }
        await EndAsync(sites, profile);

        profile = Start(sites);
        using (var tab = new OpenedPage(sites, profile.Storage))
        {
            tab.Load(Site);
            Assert.Equal("Sign in", tab.View.Title);
            Assert.Equal("""{"dark":true,"by":"user"}""", tab.Eval("localStorage.theme"));
        }
        // The user clears what sites keep: the sign-ins and the storage.
        await profile.ClearAsync(BrowsingData.Cookies);
        await EndAsync(sites, profile);
        profile = Start(sites);
        using (var tab = new OpenedPage(sites, profile.Storage))
        {
            tab.Load(Site);
            Assert.Equal("undefined", tab.Eval("localStorage.theme"));
        }
        await EndAsync(sites, profile);
    }

    private static string? Name(OpenedPage page) => page.Eval("document.querySelector('#name').textContent");

    private static string? Theme(OpenedPage page) => page.Eval("document.documentElement.className");

    private static void Submit(OpenedPage page, string user, string password)
    {
        page.View.Dom!.Engine.Evaluate(
            $"document.forms[0].user.value = '{user}'; document.forms[0].password.value = '{password}'"
        );
        WebInteraction.Click(page.View, "button");
        page.Follow();
    }
}
