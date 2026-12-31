using System.Text;
using Darkraise.Scripting;
using Darkraise.Tests.Web.Bindings;
using Darkraise.Web;
using Darkraise.Web.Networking;

namespace Darkraise.Tests.Web.Page;

// How many requests of scripts run, how long they take and how much they hold.
[Trait("Category", "Webview")]
public sealed class ScriptRequestTests
{
    private const string Api = "https://site.test/api";

    private static NetworkPage Open(FakeNetwork network, WebLimits? limits = null)
    {
        NetworkPage page = network.Html("https://site.test/", "<script></script>").Page(limits: limits);
        Assert.True(page.Load(new WebNavigation { Address = "https://site.test/" }).IsLoaded);
        return page;
    }

    private static void Run(NetworkPage page, string script)
    {
        page.Run(script);
        page.View.Dom!.Checkpoint();
        page.Settle();
    }

    [Fact]
    public void So_many_run_at_once_and_the_others_wait()
    {
        FakeNetwork network = new FakeNetwork().Hold(Api + "0").Hold(Api + "1");
        using NetworkPage page = Open(network, new WebLimits { MaxScriptRequests = 2 });
        Run(
            page,
            "const ends = []; for (let i = 0; i < 4; i++) { const c = new AbortController(); ends.push(c); fetch('/api' + i, { signal: c.signal }).then(() => console.log(i), () => console.log('-' + i)); }"
        );
        Assert.Equal(["/", "/api0", "/api1"], network.Asked.Select(address => new Uri(address).AbsolutePath));

        Run(page, "ends[2].abort()");
        network.LetGo(Api + "0");
        page.Settle();
        page.Settle();

        Assert.Equal(["/", "/api0", "/api1", "/api3"], network.Asked.Select(address => new Uri(address).AbsolutePath));
        Assert.Equal(["-2", "0", "3"], page.Log);
    }

    [Fact]
    public void An_answer_that_nobody_reads_makes_room_for_the_next()
    {
        FakeNetwork network = new FakeNetwork().Give(Api, null, "abc");
        using NetworkPage page = Open(network, new WebLimits { MaxScriptRequests = 1 });
        Run(
            page,
            "(async () => { for (let i = 0; i < 5; i++) { const r = await fetch('/api'); if (i === 4) console.log(await r.text()); } })()"
        );
        for (int i = 0; i < 10; i++)
            page.Settle();

        Assert.Equal(["abc"], page.Log);
    }

    [Fact]
    public void Too_many_that_wait_are_refused()
    {
        FakeNetwork network = new FakeNetwork().Hold(Api);
        using NetworkPage page = Open(network, new WebLimits { MaxScriptRequests = 1 });
        Run(page, "for (let i = 0; i < 4099; i++) fetch('/api').catch((e) => console.log(e.name));");

        Assert.Equal(["TypeError", "TypeError"], page.Log);
        Assert.Contains(page.Issues, issue => issue.Kind == PageIssueKind.Limit);
    }

    [Fact]
    public void A_body_that_trickles_ends_and_a_stream_that_is_read_does_not()
    {
        var whole = new HeldStream("a");
        var streamed = new HeldStream("b");
        FakeNetwork network = new FakeNetwork()
            .Give(Api + "1", address => new NetworkResponse(address, 200, whole))
            .Give(Api + "2", address => new NetworkResponse(address, 200, streamed));
        using NetworkPage page = Open(network, new WebLimits { ScriptRequestTimeout = TimeSpan.FromMinutes(1) });
        Run(
            page,
            """
            fetch('/api1').then((r) => r.text()).catch((e) => console.log(e.message));
            (async () => { for await (const x of (await fetch('/api2')).body) console.log(x.length); console.log('end'); })();
            """
        );
        page.Advance(30_000);
        whole.Give("aa"u8.ToArray());
        streamed.Give("bb"u8.ToArray());
        page.Settle();
        Assert.Equal(["1", "2"], page.Log);
        page.Advance(31_000);
        page.Settle();
        Assert.Equal(["1", "2", "network error"], page.Log);
        page.Advance(30_000);
        streamed.Give("bbb"u8.ToArray());
        page.Settle();
        page.Advance(40_000);
        streamed.End();
        page.Settle();
        page.Settle();

        Assert.Equal(["1", "2", "network error", "3", "end"], page.Log);
        Assert.Equal(
            [(PageIssueKind.Network, "A script's request to https://site.test/api1 failed: it took more than 1 minutes.")],
            page.Issues
        );
    }

    [Fact]
    public void A_body_that_nobody_reads_waits()
    {
        var body = new HeldStream(new string('x', 5 * 1024 * 1024));
        FakeNetwork network = new FakeNetwork().Give(Api, address => new NetworkResponse(address, 200, body));
        using NetworkPage page = Open(network);
        Run(page, "let r; fetch('/api').then((x) => { r = x; });");
        page.Settle();
        Assert.InRange(body.ReadBytes, 1024 * 1024, 1024 * 1024 + 64 * 1024);

        Run(page, "r.arrayBuffer().then((b) => console.log(b.byteLength));");
        body.End();
        page.Settle();
        page.Settle();

        Assert.Equal(["5242880"], page.Log);
    }

    [Fact]
    public void A_body_larger_than_a_file_may_be_is_refused_whole_and_streamed()
    {
        FakeNetwork network = new FakeNetwork().Give(Api, null, new string('x', 3_000_000));
        using NetworkPage page = Open(network, new WebLimits { MaxResourceBytes = 2_000_000 });
        Run(
            page,
            """
            (async () => {
                try { await (await fetch('/api')).text(); } catch (e) { console.log(e.message); }
                let n = 0;
                for await (const x of (await fetch('/api')).body) n += x.length;
                console.log(n);
            })();
            """
        );
        for (int i = 0; i < 6; i++)
            page.Settle();

        Assert.Equal(["network error", "3000000"], page.Log);
    }

    [Fact]
    public void Answers_count_as_the_scripts_memory()
    {
        FakeNetwork network = new FakeNetwork().Give(Api, null, new byte[4_000_000]);
        using NetworkPage page = Open(
            network,
            new WebLimits
            {
                Scripts = new ScriptLimits { MaxLiveBytes = 20_000_000, MaxTaskAllocation = 15_000_000 },
            }
        );
        Run(page, "const all = []; const next = async () => { all.push(await (await fetch('/api')).bytes()); next(); }; next();");
        for (int i = 0; i < 40 && page.View.Dom!.Engine.StoppedBy is null; i++)
            page.Settle();

        Assert.Equal(ScriptErrorKind.Limit, page.View.Dom!.Engine.StoppedBy?.Kind);
    }

    [Fact]
    public void Scripts_that_are_stopped_end_their_requests()
    {
        FakeNetwork network = new FakeNetwork().Hold(Api);
        using NetworkPage page = Open(
            network,
            new WebLimits
            {
                Scripts = new ScriptLimits { MaxLiveBytes = 20_000_000, MaxTaskAllocation = 15_000_000 },
            }
        );
        Run(page, "fetch('/api')");
        Assert.False(network.Tokens[1].IsCancellationRequested);
        page.View.Dom!.Engine.Evaluate("const a = []; setInterval(() => a.push('x'.repeat(4e6) + a.length), 1)");
        for (int i = 0; i < 40; i++)
            page.Advance(10);

        Assert.NotNull(page.View.Dom!.Engine.StoppedBy);
        Assert.True(network.Tokens[1].IsCancellationRequested);
    }

    [Fact]
    public void The_requests_of_a_page_end_with_it()
    {
        FakeNetwork network = new FakeNetwork().Hold(Api).Html("https://site.test/next", "");
        using NetworkPage page = Open(network);
        Run(page, "fetch('/api').then(() => console.log('answered'), () => console.log('failed'))");
        page.Load(new WebNavigation { Address = "https://site.test/next" });

        Assert.True(network.Tokens[1].IsCancellationRequested);
        Assert.Empty(page.Log);
    }
}
