using System.Text;
using Darkraise.Tests.Web.Bindings;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Page;

// Links that save a file: only for a click or a key press of the user, one file for each, and only from bytes the page has.
[Trait("Category", "Webview")]
public sealed class WebDownloadTests
{
    private const string Body = """
        <a id=data download="notes.txt" href="data:text/plain;charset=utf-8,h%C3%A9%20y#cut">data</a><br>
        <a id=blob download="table.csv">blob</a><br>
        <a id=file download="page.html" href="other.html">file</a><br>
        <a id=net download="page.html" href="https://example.com/x">net</a><br>
        <button id=b>button</button><p id=p>text</p>
        """;

    private const string Script =
        "const el = id => document.getElementById(id); el('blob').href = URL.createObjectURL(new Blob(['a,b\\n1,2'], { type: 'text/csv' }));";

    private const string Save =
        "(() => { const a = document.createElement('a'); a.href = URL.createObjectURL(new Blob(['made'])); a.download = 'made.txt'; a.click(); URL.revokeObjectURL(a.href); })()";

    private static Scripted.Page Open(string script = "") => Scripted.Open(Body, Script + script);

    private static string Saved(Scripted.Page page) =>
        string.Join(
            ";",
            page.Host.Downloads.Select(file =>
                $"{file.SuggestedName}|{file.MediaType}|{Encoding.UTF8.GetString(file.Content.Span)}"
            )
        );

    private static void AssertRefused(Scripted.Page page, string reason) =>
        Assert.Contains(page.ScriptIssues, item => item.Message == $"A file was not saved: {reason}.");

    [Theory]
    [InlineData("#data", "notes.txt|text/plain;charset=utf-8|hé y")]
    [InlineData("#blob", "table.csv|text/csv|a,b\n1,2")]
    public void The_users_click_on_a_download_link_gives_the_host_its_file(string link, string expected)
    {
        using Scripted.Page page = Open();
        List<string> left = WebInteraction.RecordEvents(page.View);
        WebInteraction.Click(page.View, link);
        // Not within the input: the host's dialog may run a message loop.
        Assert.Empty(page.Host.Downloads);
        page.Settle();
        Assert.Equal(expected, Saved(page));
        Assert.True(Assert.Single(page.Host.Downloads).IsOfUser);
        Assert.Empty(page.ScriptIssues);
        Assert.DoesNotContain(left, line => line.Contains("Navigation", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void The_enter_key_on_a_download_link_saves_its_file()
    {
        using Scripted.Page page = Open();
        page.View.FocusElement("#blob");
        WebInteraction.Key(page.View, "Enter");
        page.Settle();
        Assert.Equal("table.csv|text/csv|a,b\n1,2", Saved(page));
    }

    [Fact]
    public void A_page_without_scripts_saves_a_data_address()
    {
        (WebPage page, ManualWebHost host) = WebInteraction.Open("<a href='data:,x' download>save</a>");
        using (page)
        {
            WebInteraction.Click(page, "a");
            host.RunUntilIdle();
            Assert.Equal("download.txt", Assert.Single(host.Downloads).SuggestedName);
        }
    }

    [Fact]
    public void A_scripts_click_saves_a_file_after_the_users_own()
    {
        using Scripted.Page page = Open($"el('b').onclick = () => {Save};");
        WebInteraction.Click(page.View, "#b");
        page.Settle();
        Assert.Equal("made.txt||made", Saved(page));
        Assert.Empty(page.ScriptIssues);
    }

    [Fact]
    public void A_script_saves_nothing_without_the_user()
    {
        using Scripted.Page page = Open(Save + ";");
        page.Eval(Save);
        page.Eval("el('data').click()");
        page.Eval("el('blob').dispatchEvent(new MouseEvent('click', { bubbles: true, cancelable: true }))");
        page.Settle();
        Assert.Empty(page.Host.Downloads);
        AssertRefused(page, "no click or key press led to it");
    }

    [Fact]
    public void The_users_act_lasts_five_seconds()
    {
        using Scripted.Page page = Open();
        WebInteraction.Click(page.View, "#p");
        page.Advance(5001);
        page.Eval(Save);
        page.Settle();
        Assert.Empty(page.Host.Downloads);
    }

    [Theory]
    [InlineData("onclick")]
    [InlineData("onpointerdown")]
    [InlineData("onmouseup")]
    public void One_click_saves_one_file(string handler)
    {
        using Scripted.Page page = Open(
            $"el('data').{handler} = () => {{ {Save}; {Save}; setTimeout(() => {Save}, 10); }}; document.onpointerup = () => {Save};"
        );
        WebInteraction.Click(page.View, "#data");
        page.Settle();
        page.Advance(20);
        page.Settle();
        Assert.Single(page.Host.Downloads);
        Assert.Contains(page.ScriptIssues, item => item.Message.StartsWith("A file was not saved: ", StringComparison.Ordinal));
        // Another click is another file.
        WebInteraction.Click(page.View, "#blob");
        page.Settle();
        Assert.Equal(2, page.Host.Downloads.Count);
    }

    [Fact]
    public void Holding_a_key_saves_one_file()
    {
        using Scripted.Page page = Open($"document.onkeydown = () => {Save};");
        WebInteraction.Key(page.View, "x");
        page.Settle();
        for (int i = 0; i < 5; i++)
            page.View.DispatchKey(new WebKeyEvent("x") { IsRepeat = true });
        page.Settle();
        Assert.Single(page.Host.Downloads);
        AssertRefused(page, "a click or a key press saves one file");
    }

    [Fact]
    public void Saving_a_file_uses_the_click_up()
    {
        using Scripted.Page page = Open($"el('b').onclick = () => {{ {Save}; location.href = 'other.html'; }};");
        var left = new List<string>();
        page.View.NavigationRequested += (_, e) => left.Add(e.Href);
        WebInteraction.Click(page.View, "#b");
        page.Settle();
        Assert.Single(page.Host.Downloads);
        Assert.Empty(left);
    }

    [Fact]
    public void A_click_during_the_dialog_saves_no_second_file_and_its_scripts_run_later()
    {
        using Scripted.Page page = Open("let clicks = 0; el('b').onclick = () => clicks++;");
        page.Host.DownloadAsked = _ =>
        {
            page.Host.DownloadAsked = null;
            WebInteraction.Click(page.View, "#b");
            Assert.Equal("1", page.Eval("clicks"));
            WebInteraction.Click(page.View, "#data");
            page.Host.RunUntilIdle();
        };
        WebInteraction.Click(page.View, "#blob");
        page.Settle();
        Assert.Single(page.Host.Downloads);
        AssertRefused(page, "another file is being saved");
    }

    [Fact]
    public void The_page_learns_nothing_of_the_dialog()
    {
        static string Seen(Action<ManualWebHost>? prepare)
        {
            using Scripted.Page page = Open(
                "const seen = []; for (const t of ['blur','focus','click','error','load','visibilitychange']) addEventListener(t, e => seen.push(e.type), true); el('blob').onclick = () => setTimeout(() => seen.push('later'), 1);"
            );
            prepare?.Invoke(page.Host);
            WebInteraction.Click(page.View, "#blob");
            page.Settle();
            page.Advance(5);
            return page.Eval("seen.join()");
        }

        Assert.Equal(Seen(null), Seen(host => host.DownloadAsked = _ => host.Advance(TimeSpan.FromSeconds(30))));
    }

    [Fact]
    public void Only_blob_and_data_addresses_are_saved()
    {
        using Scripted.Page page = Open();
        var asked = new List<string>();
        page.View.NavigationRequested += (_, e) => asked.Add(e.Href);
        WebInteraction.Click(page.View, "#file");
        WebInteraction.Click(page.View, "#net");
        page.Settle();
        Assert.Empty(page.Host.Downloads);
        Assert.Equal(["other.html", "https://example.com/x"], asked);
    }

    [Theory]
    [InlineData("el('blob').href = 'blob:null/none'", "#blob", "its object URL was never made by this page, or it was revoked")]
    [InlineData("URL.revokeObjectURL(el('blob').href)", "#blob", "its object URL was never made by this page, or it was revoked")]
    [InlineData("el('data').href = 'data:text/plain;base64,%%%'", "#data", "the data: URI's base64 is not valid")]
    [InlineData("el('data').href = 'data:nothing'", "#data", "the data: URI has no comma")]
    public void An_address_without_bytes_is_reported(string script, string link, string reason)
    {
        using Scripted.Page page = Open(script + ";");
        WebInteraction.Click(page.View, link);
        page.Settle();
        Assert.Empty(page.Host.Downloads);
        AssertRefused(page, reason);
    }

    [Fact]
    public void A_file_larger_than_the_pages_limit_is_not_saved()
    {
        using Scripted.Page page = Scripted.Open(Body, limits: new WebLimits { MaxResourceBytes = 3 });
        WebInteraction.Click(page.View, "#data");
        page.Settle();
        Assert.Empty(page.Host.Downloads);
        AssertRefused(page, "the data: URI is larger than 3 bytes");
    }

    [Fact]
    public void An_object_url_is_not_opened()
    {
        using Scripted.Page page = Open("el('blob').removeAttribute('download');");
        var asked = new List<string>();
        page.View.NavigationRequested += (_, e) => asked.Add(e.Href);
        WebInteraction.Click(page.View, "#blob");
        WebInteraction.Click(page.View, "#p");
        page.Eval("location.href = el('blob').href");
        page.Settle();
        Assert.Empty(asked);
        Assert.Empty(page.Host.Downloads);
        Assert.Contains(
            page.ScriptIssues,
            item => item.Message.StartsWith("An object URL was not opened", StringComparison.Ordinal)
        );
    }

    [Fact]
    public void A_file_of_a_page_that_is_gone_is_not_asked_about()
    {
        using Scripted.Page page = Open();
        WebInteraction.Click(page.View, "#blob");
        page.View.LoadHtml("<!doctype html><p>next", AppContext.BaseDirectory);
        page.Settle();
        Assert.Empty(page.Host.Downloads);
    }

    [Fact]
    public void A_host_that_saves_no_files_is_reported()
    {
        var host = new SteppedHost();
        using WebPage page = WebPage.Create(WebPages.Options(), host);
        page.LoadHtml("<a href='data:,x' download>save</a>", AppContext.BaseDirectory);
        host.RunUntilIdle();
        page.Update();
        WebInteraction.Click(page, "a");
        host.RunUntilIdle();
        Assert.Contains(
            page.Report.Items,
            item => item.Message == "A file was not saved: the program that shows the page saves no files."
        );
    }

    [Fact]
    public void A_message_the_user_reads_for_long_does_not_take_the_click_away()
    {
        using Scripted.Page page = Open("el('data').onclick = () => alert('Saving now');");
        page.Host.AlertShown = _ => page.Host.Advance(TimeSpan.FromSeconds(10));
        WebInteraction.Click(page.View, "#data");
        page.Settle();
        Assert.Single(page.Host.Downloads);
        Assert.Empty(page.ScriptIssues);
    }

    [Fact]
    public void A_file_is_asked_about_once_the_script_that_shows_a_message_has_ended()
    {
        using Scripted.Page page = Open($"let ended = false; el('b').onclick = () => {{ {Save}; alert('x'); ended = true; }};");
        int before = -1;
        page.Host.AlertShown = _ =>
        {
            page.Host.RunUntilIdle();
            before = page.Host.Downloads.Count;
        };
        string? ended = null;
        page.Host.DownloadAsked = _ => ended = page.Eval("ended");
        WebInteraction.Click(page.View, "#b");
        Assert.Equal(0, before);
        page.Settle();
        Assert.Equal("made.txt||made", Saved(page));
        Assert.Equal("true", ended);
        page.Host.AlertShown = null;
        WebInteraction.Click(page.View, "#blob");
        page.Settle();
        Assert.Equal(2, page.Host.Downloads.Count);
    }
}
