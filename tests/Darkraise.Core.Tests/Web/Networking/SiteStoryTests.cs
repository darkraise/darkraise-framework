using System.Globalization;
using Darkraise.Layout.Painting;
using Darkraise.Tests.Web.Images;
using Darkraise.Tests.Web.Page;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Networking;

// Whole sites from servers on this computer, written as sites are: what a user sees of them and what their servers are asked.
[Trait("Category", "Webview")]
public sealed class SiteStoryTests
{
    private const string Html = "Content-Type: text/html; charset=utf-8";
    private const string Script = "Content-Type: text/javascript; charset=utf-8";
    private const string Json = "Content-Type: application/json";
    private const string Css = "Content-Type: text/css";
    private const string Png = "Content-Type: image/png";

    private static string Shown(WebPage page) =>
        string.Join(' ', page.Frame!.Items.OfType<TextRunItem>().Select(run => run.Text.Trim()).Where(text => text.Length > 0));

    [Fact]
    public async Task A_shop_builds_its_pages_from_modules_and_what_they_fetch()
    {
        await using var sites = new PageSites();
        sites.Serve(
            "shop.example",
            ask =>
                ask.Target switch
                {
                    "/assets/index-4f2a.js" => PageSites.Reply(
                        200,
                        """
                        import { h, mount } from "./vendor-91bc.js";
                        import { api } from "./api-77de.js";
                        import config from "./config-12ab.json" with { type: "json" };

                        const routes = [
                          [/^\/$/, () => import("./list-5e1d.js")],
                          [/^\/item\/(?<id>\d+)$/, () => import(`./item-0c3f.js`)],
                        ];

                        class Router extends EventTarget {
                          #view = null;
                          #running = null;
                          constructor(outlet) {
                            super();
                            this.outlet = outlet;
                            addEventListener("popstate", () => this.render());
                            document.addEventListener("click", (event) => {
                              const link = event.target.closest("a[data-link]");
                              if (!link || event.defaultPrevented || event.ctrlKey) return;
                              event.preventDefault();
                              history.pushState({ from: location.pathname }, "", link.href);
                              this.render();
                            });
                          }
                          async render() {
                            this.#running?.abort();
                            const { signal } = (this.#running = new AbortController());
                            for (const [pattern, load] of routes) {
                              const match = pattern.exec(location.pathname);
                              if (!match) continue;
                              const { default: view, title } = await load();
                              const tree = await view({ ...match.groups, api, config, signal });
                              if (signal.aborted) return;
                              mount(this.outlet, tree);
                              document.title = title(tree);
                              this.dispatchEvent(new CustomEvent("shown", { detail: location.pathname }));
                              return;
                            }
                            mount(this.outlet, h("p", null, "Nothing here"));
                          }
                        }
                        const router = new Router(document.querySelector("#app"));
                        router.addEventListener("shown", ({ detail }) => (document.documentElement.dataset.shown = detail));
                        await router.render();
                        """,
                        Script
                    ),
                    "/assets/vendor-91bc.js" => PageSites.Reply(
                        200,
                        """
                        export function h(tag, props, ...children) {
                          const node = document.createElement(tag);
                          for (const [name, value] of Object.entries(props ?? {}))
                            name.startsWith("on") ? node.addEventListener(name.slice(2).toLowerCase(), value)
                              : name in node && name !== "href" ? (node[name] = value)
                              : node.setAttribute(name, value);
                          node.append(...children.flat(Infinity).filter((child) => child != null && child !== false));
                          return node;
                        }
                        export const mount = (outlet, tree) => outlet.replaceChildren(tree);
                        """,
                        Script
                    ),
                    "/assets/api-77de.js" => PageSites.Reply(
                        200,
                        """
                        const base = new URL("/api/", import.meta.url);
                        const kept = new Map();
                        export const api = {
                          async get(path, { signal } = {}) {
                            if (kept.has(path)) return kept.get(path);
                            const response = await fetch(new URL(path, base), { signal, headers: { Accept: "application/json" } });
                            if (!response.ok) throw new Error(`${response.status} ${response.statusText}`);
                            const value = await response.json();
                            kept.set(path, value);
                            return value;
                          },
                        };
                        """,
                        Script
                    ),
                    "/assets/config-12ab.json" => PageSites.Reply(200, """{ "currency": "EUR", "perPage": 2 }""", Json),
                    "/assets/list-5e1d.js" => PageSites.Reply(
                        200,
                        """
                        import { h } from "./vendor-91bc.js";
                        export const title = (tree) => `Shop (${tree.children.length})`;
                        export default async function ({ api, config, signal }) {
                          const { items } = await api.get(`items?limit=${config.perPage}`, { signal });
                          const money = (cents) => `${(cents / 100).toFixed(2)} ${config.currency}`;
                          return h("ul", { className: "items" }, items
                            .toSorted((a, b) => a.name.localeCompare(b.name))
                            .map(({ id, name, price: { cents }, tags = [] }) =>
                              h("li", { id: `item-${id}` },
                                h("a", { href: `/item/${id}`, "data-link": "" }, name),
                                " ", h("b", null, money(cents)),
                                tags.length > 0 && h("small", null, ` ${tags.join(", ")}`))));
                        }
                        """,
                        Script
                    ),
                    "/assets/item-0c3f.js" => PageSites.Reply(
                        200,
                        """
                        import { h } from "./vendor-91bc.js";
                        export const title = (tree) => tree.querySelector("h1").textContent;
                        export default async ({ id, api, signal }) => {
                          const { name, text } = await api.get(`items/${id}`, { signal });
                          return h("article", null, h("h1", null, name), h("p", null, text),
                            h("button", { onClick: (e) => (e.currentTarget.textContent = "In the cart") }, "Buy"));
                        };
                        """,
                        Script
                    ),
                    "/api/items?limit=2" => PageSites.Reply(
                        200,
                        """{"items":[{"id":7,"name":"Tea","price":{"cents":450}},{"id":3,"name":"Coffee","price":{"cents":1299},"tags":["new","bio"]}]}""",
                        Json
                    ),
                    "/api/items/3" => PageSites.Reply(200, """{"name":"Coffee","text":"Ground, 500 g \u2014 café"}""", Json),
                    "/assets/index-c2.css" => PageSites.Reply(200, ".items { margin: 0; padding: 0 } li { height: 40px }", Css),
                    _ => PageSites.Reply(
                        200,
                        """
                        <!doctype html><html lang=en><head><meta charset=utf-8><title>Shop</title>
                        <script type=module crossorigin src=/assets/index-4f2a.js></script>
                        <link rel=modulepreload crossorigin href=/assets/vendor-91bc.js>
                        <link rel=stylesheet crossorigin href=/assets/index-c2.css></head>
                        <body style="margin:0"><div id=app>Loading</div><noscript>Turn scripts on</noscript></body></html>
                        """,
                        Html
                    ),
                },
            tls: true
        );
        using var page = new OpenedPage(sites);

        page.Load("https://shop.example/");
        page.RunUntil(() => page.View.Title == "Shop (2)");
        Assert.Equal("Coffee 12.99 EUR new, bio Tea 4.50 EUR", Shown(page.View));
        Assert.Equal(40, WebInteraction.Box(page.View, "#item-3").Height);

        // The user goes to an item and back.
        WebInteraction.Click(page.View, "#item-3 a");
        page.RunUntil(() => page.View.Title == "Coffee");
        Assert.Equal("Coffee Ground, 500 g — café Buy", Shown(page.View));
        Assert.Equal(("https://shop.example/item/3", 2), (page.View.Address, page.View.History.Count));
        WebInteraction.Click(page.View, "button");
        page.RunUntil(() => Shown(page.View).EndsWith("In the cart", StringComparison.Ordinal));
        Assert.Null(page.View.GoAsync(-1));
        page.RunUntil(() => page.View.Title == "Shop (2)");
        Assert.Equal("/", page.Eval("document.documentElement.dataset.shown"));

        // Loaded at the item's own address, the same scripts show it.
        page.Load("https://shop.example/item/3");
        page.RunUntil(() => page.View.Title == "Coffee");

        Assert.Empty(page.View.Report.Items);
        Assert.Empty(page.Log);
        Assert.Equal(1, sites.Asked.Count(ask => ask.Target == "/api/items?limit=2"));
        Assert.Equal("application/json", sites.Asked.First(ask => ask.Target == "/api/items/3").Header("Accept"));
        Assert.Equal("json", sites.Asked.First(ask => ask.Target == "/assets/config-12ab.json").Header("Sec-Fetch-Dest"));
    }

    [Fact]
    public async Task A_list_gets_longer_as_the_user_scrolls_and_says_when_a_part_failed()
    {
        int failures = 1;
        await using var sites = new PageSites();
        sites.Serve(
            "news.example",
            ask =>
            {
                if (!ask.Target.StartsWith("/more?page=", StringComparison.Ordinal))
                    return PageSites.Reply(
                        200,
                        """
                        <!doctype html><meta charset=utf-8><title>News</title>
                        <style>body { margin: 0 } article { height: 200px } h2 { margin: 0 } #state { height: 20px }</style>
                        <main id=list></main><div id=state></div>
                        <script>
                          var page = 0, busy = false, done = false;
                          var list = document.getElementById('list'), state = document.getElementById('state');
                          function render(items) {
                            var html = '';
                            for (var i = 0; i < items.length; i++) html += '<article data-id="' + items[i].id + '"><h2>' + items[i].title + '<\/h2><\/article>';
                            list.insertAdjacentHTML('beforeend', html);
                          }
                          function more() {
                            if (busy || done) return;
                            busy = true;
                            state.textContent = 'Loading';
                            var x = new XMLHttpRequest();
                            x.open('GET', '/more?page=' + (page + 1), true);
                            x.setRequestHeader('X-Requested-With', 'XMLHttpRequest');
                            x.responseType = 'json';
                            x.timeout = 10000;
                            x.onreadystatechange = function () {
                              if (this.readyState !== XMLHttpRequest.DONE) return;
                              busy = false;
                              if (this.status !== 200) { state.innerHTML = 'Failed <button onclick="more()">Again<\/button>'; return; }
                              page++;
                              render(this.response.items);
                              done = page === +this.getResponseHeader('X-Pages');
                              state.textContent = done ? 'The end' : '';
                              check();
                            };
                            x.send();
                          }
                          var waits;
                          function check() {
                            var room = document.documentElement.scrollHeight - (window.pageYOffset + window.innerHeight);
                            if (room < 300) more();
                          }
                          window.addEventListener('scroll', function () { clearTimeout(waits); waits = setTimeout(check, 50); }, { passive: true });
                          check();
                        </script>
                        """,
                        Html
                    );
                int number = int.Parse(ask.Target["/more?page=".Length..], CultureInfo.InvariantCulture);
                if (number == 3 && failures-- > 0)
                    return PageSites.Reply(503, "busy");
                string items = string.Join(
                    ',',
                    Enumerable.Range(number * 10, 3).Select(id => $$"""{"id":{{id}},"title":"Story {{id}}"}""")
                );
                return PageSites.Reply(200, $$"""{"items":[{{items}}]}""", Json, "X-Pages: 4");
            }
        );
        using var page = new OpenedPage(sites);
        string Ids() => page.Eval("[...document.querySelectorAll('article')].map(a => a.dataset.id).join()")!;

        // Two parts of 600 px fill the view of 600 px with 300 px to spare.
        page.Load("http://news.example/");
        page.RunUntil(() => Ids() == "10,11,12,20,21,22");
        Assert.Equal("", page.Eval("state.textContent"));
        Assert.Equal(["/", "/more?page=1", "/more?page=2"], sites.Asked.Select(ask => ask.Target));

        page.View.ScrollBy(0, 400);
        page.RunUntil(() => page.Eval("state.textContent") == "Failed Again");
        Assert.True(page.View.Frame!.ScrollY > 300);

        page.View.ScrollBy(0, 5000);
        page.RunUntil(() => sites.Asked.Count(ask => ask.Target == "/more?page=3") == 2);
        page.RunUntil(() => page.Eval("busy") == "false");
        float at = page.View.Frame!.ScrollY;
        Assert.StartsWith("10,11,12,20,21,22,30,31,32", Ids());

        page.View.ScrollBy(0, 5000);
        page.RunUntil(() => page.Eval("state.textContent") == "The end");
        Assert.Equal("10,11,12,20,21,22,30,31,32,40,41,42", Ids());
        Assert.True(page.View.Frame!.ScrollY >= at);
        page.View.ScrollBy(0, 5000);
        page.RunUntil(() => Shown(page.View).EndsWith("The end", StringComparison.Ordinal));
        Assert.Equal(6, sites.Asked.Count);
        Assert.All(sites.Asked.Skip(1), ask => Assert.Equal("XMLHttpRequest", ask.Header("X-Requested-With")));
        Assert.Empty(page.View.Report.Items);
    }

    [Fact]
    public async Task A_page_shows_its_text_at_once_whatever_its_other_files_take()
    {
        await using var sites = new PageSites();
        foreach (string file in new[] { "slow.js", "slow.css", "wide.png", "late.png" })
            sites.Hold("blog.example/" + file);
        sites.Serve(
            "blog.example",
            ask =>
                ask.Target switch
                {
                    "/" => PageSites.Reply(
                        200,
                        """
                        <!doctype html><meta charset=utf-8><title>Blog</title>
                        <script>
                        var log = [];
                        onload = () => log.push('load ' + document.images[0].naturalWidth);
                        document.addEventListener('DOMContentLoaded', () => log.push('content'));
                        </script>
                        <link rel=stylesheet href=quick.css>
                        <h1>A walk</h1><img src=wide.png><p id=text>The text of the walk.</p>
                        <link rel=stylesheet href=slow.css>
                        <script src=slow.js></script><script>log.push('inline')</script>
                        <script defer src=deferred.js></script><script async src=async.js></script>
                        <img src=late.png width=40 height=30>
                        """,
                        Html
                    ),
                    "/quick.css" => PageSites.Reply(200, "body { margin: 0; font: 16px serif } h1, p { margin: 0 }", Css),
                    "/slow.css" => PageSites.Reply(200, "#text { color: rgb(1, 2, 3) }", Css),
                    "/slow.js" => PageSites.Reply(200, "log.push('slow ' + getComputedStyle(text).color)", Script),
                    "/deferred.js" => PageSites.Reply(200, "log.push('deferred ' + document.readyState)", Script),
                    "/async.js" => PageSites.Reply(200, "log.push('async')", Script),
                    _ => PageSites.Reply(200, WebImageStoreTests.Png(200, 100), Png),
                }
        );
        using var page = new OpenedPage(sites);

        page.Load("http://blog.example/");
        Assert.Equal("A walk The text of the walk.", Shown(page.View));
        Assert.Equal((false, WebLoadStage.LoadingFiles), (page.View.IsComplete, page.View.Progress.Stage));
        page.RunUntil(() => page.Eval("typeof log") == "object");
        WebInteraction.Click(page.View, WebInteraction.Centre(page.View, "#text"), clicks: 2);
        string? selected = page.View.SelectedText;
        Assert.False(string.IsNullOrWhiteSpace(selected));
        float before = WebInteraction.Box(page.View, "#text").Y;

        // The picture above the text comes, then what the scripts wait for.
        sites.LetGo("blog.example/wide.png");
        page.RunUntil(() => WebInteraction.Box(page.View, "#text").Y > before + 50);
        sites.LetGo("blog.example/slow.js");
        page.RunUntil(() => sites.Asked.Any(ask => ask.Target == "/deferred.js"));
        Assert.Equal("", page.Eval("log.join()"));
        sites.LetGo("blog.example/slow.css");
        page.RunUntil(() => page.Eval("log.length") == "5");
        Assert.Equal("slow rgb(1, 2, 3),inline,async,deferred interactive,content", page.Eval("log.join()"));
        Assert.False(page.View.IsComplete);

        sites.LetGo("blog.example/late.png");
        page.RunUntil(() => page.View.IsComplete);
        Assert.Equal("load 200", page.Eval("log.at(-1)"));
        Assert.Equal(selected, page.View.SelectedText);
        Assert.Empty(page.View.Report.Items);
    }

    [Fact]
    public async Task A_page_talks_to_the_frames_of_other_sites_and_they_get_no_more_than_that()
    {
        await using var sites = new PageSites();
        sites.Serve(
            "shop.example",
            _ =>
                PageSites.Reply(
                    200,
                    """
                    <!doctype html><title>Pay</title><style>body { margin: 0 } iframe { display: block; border: 0; width: 400px; height: 100px }</style>
                    <p id=total>12</p>
                    <iframe id=pay src="https://pay.example/form?order=5"></iframe>
                    <iframe id=ad src="https://ad.example/banner"></iframe>
                    <script>
                      const log = [];
                      const pay = document.getElementById('pay');
                      let port;
                      window.addEventListener('message', (event) => {
                        if (event.origin !== 'https://pay.example' || event.source !== pay.contentWindow) {
                          log.push(`ignored ${event.origin}`);
                          return;
                        }
                        const { type, ...rest } = event.data;
                        if (type === 'ready') {
                          const channel = new MessageChannel();
                          port = channel.port1;
                          port.onmessage = ({ data }) => log.push(`${data.type} ${data.sum}`);
                          event.source.postMessage({ type: 'open', sum: 12, at: new Date(0) }, event.origin, [channel.port2]);
                        }
                        if (type === 'height') pay.style.height = `${rest.height}px`;
                      });
                    </script>
                    """,
                    Html,
                    "Set-Cookie: shop=1; Path=/"
                ),
            tls: true
        );
        sites.Serve(
            "pay.example",
            ask =>
                ask.Target.StartsWith("/form", StringComparison.Ordinal)
                    ? PageSites.Reply(
                        200,
                        """
                        <!doctype html><style>body { margin: 0 } button { display: block; width: 200px; height: 50px }</style>
                        <button id=ok>Pay</button>
                        <script type=module>
                          addEventListener('message', async ({ data, origin, source, ports: [port] }) => {
                            if (origin !== 'https://shop.example' || source !== parent) return;
                            ok.textContent = `Pay ${data.sum} ${data.at.getUTCFullYear()}`;
                            ok.onclick = async () => {
                              const answer = await fetch('/pay', { method: 'POST', body: new URLSearchParams({ order: new URL(location).searchParams.get('order') }) });
                              port.postMessage({ type: await answer.text(), sum: data.sum });
                            };
                            parent.postMessage({ type: 'height', height: 260 }, origin);
                          });
                          parent.postMessage({ type: 'ready' }, 'https://shop.example');
                        </script>
                        """,
                        Html,
                        "Content-Security-Policy: frame-ancestors https://shop.example",
                        "Set-Cookie: lax=1",
                        "Set-Cookie: open=1; SameSite=None; Secure"
                    )
                    : PageSites.Reply(200, "paid", "Content-Type: text/plain"),
            tls: true
        );
        sites.Serve(
            "ad.example",
            _ =>
                PageSites.Reply(
                    200,
                    """
                    <!doctype html><body><script>
                      parent.postMessage({ type: 'ready' }, '*');
                      const tried = [];
                      for (const reach of [() => parent.document.cookie, () => top.location.href, () => { top.location = 'https://evil.example/' }, () => parent.port])
                        try { reach(); tried.push('done'); } catch (e) { tried.push(e.name); }
                      fetch('https://router.example/').catch((e) => tried.push(e.message));
                      const router = new Image(); router.onerror = () => tried.push('no image'); router.src = 'https://router.example/logo.png';
                    </script>
                    """,
                    Html
                ),
            tls: true
        );
        sites.Serve("router.example", _ => PageSites.Reply(200, "secret"), tls: true, address: "192.168.0.1");
        using var page = new OpenedPage(sites);
        var asked = new List<WebNavigationEventArgs>();
        page.View.NavigationRequested += (_, e) => asked.Add(e);

        page.Load("https://shop.example/");
        page.RunUntil(() => WebInteraction.Box(page.View, "#pay").Height == 260);
        page.RunUntil(() => Shown(page.View.FramePages[0]) == "Pay 12 1970");
        page.RunUntil(() => page.View.IsComplete);
        Assert.Equal("ignored https://ad.example", page.Eval("log.join()"));

        (float x, float y) = (WebInteraction.Box(page.View, "#pay").X, WebInteraction.Box(page.View, "#pay").Y);
        WebInteraction.Click(page.View, (x + 20, y + 20));
        page.RunUntil(() => page.Eval("log.length") == "2");
        Assert.Equal("paid 12", page.Eval("log[1]"));

        PageAsk paid = Assert.Single(sites.Asked, ask => ask.Target == "/pay");
        Assert.Equal(("order=5", "open=1", "https://pay.example"), (paid.Body, paid.Header("Cookie"), paid.Header("Origin")));
        Assert.Equal("cross-site", sites.Asked.First(ask => ask.Host == "pay.example").Header("Sec-Fetch-Site"));

        WebPage ad = page.View.FramePages[1];
        page.RunUntil(() => ad.Eval("tried.length") == "6");
        Assert.Equal(
            "Failed to fetch,SecurityError,SecurityError,SecurityError,done,no image",
            string.Join(',', ad.Eval("tried.join()").Split(',').Order(StringComparer.Ordinal))
        );
        Assert.Empty(asked);
        Assert.DoesNotContain(sites.Asked, ask => ask.Host == "router.example");
        Assert.Contains(page.View.Report.Items, item => item.Kind == PageIssueKind.LocalNetwork);
    }

    [Fact]
    public async Task An_api_of_another_origin_answers_those_it_knows()
    {
        const string Allow = "Access-Control-Allow-Origin: https://app.example";
        const string WithCookies = "Access-Control-Allow-Credentials: true";
        await using var sites = new PageSites();
        sites.Serve(
            "app.example",
            _ => PageSites.Reply(200, "<!doctype html><title>App</title><script>var log = []</script>", Html),
            tls: true
        );
        sites.Serve(
            "api.example",
            ask =>
                ask.Method == "OPTIONS"
                    ? ask.Target == "/closed"
                        ? PageSites.Reply(403)
                        : PageSites.Reply(
                            204,
                            "",
                            Allow,
                            WithCookies,
                            "Access-Control-Allow-Methods: GET, PATCH, DELETE",
                            "Access-Control-Allow-Headers: Authorization, Content-Type",
                            "Access-Control-Max-Age: 600"
                        )
                    : ask.Target switch
                    {
                        "/login" => PageSites.Reply(
                            200,
                            "{}",
                            Json,
                            Allow,
                            WithCookies,
                            "Set-Cookie: id=9; SameSite=None; Secure"
                        ),
                        "/me" when ask.Header("Cookie") != "id=9" => PageSites.Reply(
                            401,
                            """{"error":"sign in"}""",
                            Json,
                            Allow,
                            WithCookies
                        ),
                        "/me" => PageSites.Reply(
                            200,
                            """{"name":"Ada"}""",
                            Json,
                            Allow,
                            WithCookies,
                            "Access-Control-Expose-Headers: X-Left",
                            "X-Left: 41",
                            "X-Inner: 1"
                        ),
                        "/public" => PageSites.Reply(200, """{"open":true}""", Json, "Access-Control-Allow-Origin: *"),
                        "/moved" => PageSites.Reply(307, "", Allow, WithCookies, "Location: /me"),
                        _ => PageSites.Reply(
                            200,
                            $$"""{"done":"{{ask.Method}}"}""",
                            Json,
                            ask.Target == "/closed" ? "X: 1" : Allow,
                            WithCookies
                        ),
                    },
            tls: true
        );
        using var page = new OpenedPage(sites);
        page.Load("https://app.example/");

        page.View.Dom!.Engine.Evaluate(
            """
            class Api {
              constructor(base, credentials) { Object.assign(this, { base, credentials }); }
              async call(path, { method = 'GET', body, token } = {}) {
                const headers = new Headers();
                if (token) headers.set('Authorization', `Bearer ${token}`);
                if (body) headers.set('Content-Type', 'application/json');
                try {
                  const response = await fetch(this.base + path, { method, headers, credentials: this.credentials, body: body && JSON.stringify(body) });
                  const text = JSON.stringify(await response.json());
                  log.push([path, response.status, text, response.headers.get('X-Left'), response.headers.get('X-Inner'), response.redirected].join(' '));
                } catch (e) { log.push(`${path} ${e.name}`); }
              }
            }
            (async () => {
              const api = new Api('https://api.example', 'include'), plain = new Api('https://api.example', 'same-origin');
              await api.call('/me');
              await api.call('/login');
              await api.call('/me');
              await plain.call('/me');
              await api.call('/public');
              await plain.call('/public');
              await api.call('/items', { method: 'PATCH', body: { a: 1 }, token: 't' });
              await api.call('/items', { method: 'DELETE', token: 't' });
              await api.call('/items', { method: 'PUT', body: {} });
              await api.call('/closed');
              await api.call('/closed', { method: 'DELETE' });
              await api.call('/moved');
              log.end = true;
            })();
            """
        );
        page.RunUntil(() => page.Eval("log.end") == "true");

        Assert.Equal(
            """
            /me 401 {"error":"sign in"}   false
            /login 200 {}   false
            /me 200 {"name":"Ada"} 41  false
            /me 401 {"error":"sign in"}   false
            /public TypeError
            /public 200 {"open":true}   false
            /items 200 {"done":"PATCH"}   false
            /items 200 {"done":"DELETE"}   false
            /items TypeError
            /closed TypeError
            /closed TypeError
            /moved 200 {"name":"Ada"} 41  true
            """.ReplaceLineEndings("\n"),
            page.Eval("log.join('\\n')")
        );
        // The answer about PATCH holds for DELETE; it says nothing of PUT, which is asked about and not sent.
        Assert.Equal(
            ["OPTIONS /items", "PATCH /items", "DELETE /items", "OPTIONS /items"],
            sites.Asked.Where(ask => ask.Target == "/items").Select(ask => ask.Line)
        );
        Assert.Equal(
            ["GET /closed", "OPTIONS /closed"],
            sites.Asked.Where(ask => ask.Target == "/closed").Select(ask => ask.Line)
        );
        // The console has nothing of it, and the user's report says why without telling the page.
        Assert.Equal(4, page.View.Report.Items.Count);
    }
}
