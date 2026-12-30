using Darkraise.Web;
using Darkraise.Web.Networking;

namespace Darkraise.Tests.Web.Page;

// How a page is left: in whose name, with what the user did, and only for an address that was read and is of a known kind.
[Trait("Category", "Webview")]
public sealed class WebLeavingTests
{
    private const string Address = "https://site.test/dir/page.html";
    private const string Script = "<script>0</script>";

    private const string Ways =
        "<a id=l href=/next>x</a><br><a id=w href=/next target=_blank>x</a><br><form id=f action=/next><button id=b>Go</button></form>"
        + Script;

    private const string MakeRefresh =
        "document.head.insertAdjacentHTML('beforeend', '<meta http-equiv=refresh content=\"0;url=/next\">')";

    private static void Press(NetworkPage page) => page.View.DispatchKey(new WebKeyEvent("a"));

    [Theory]
    [InlineData("#l", null)]
    [InlineData("#w", null)]
    [InlineData("#b", null)]
    [InlineData(null, "l.click()")]
    [InlineData(null, "w.click()")]
    [InlineData(null, "f.submit()")]
    [InlineData(null, "f.requestSubmit()")]
    [InlineData(null, "location = '/next'")]
    [InlineData(null, "location.replace('/next')")]
    [InlineData(null, "location.pathname = '/next'")]
    [InlineData(null, "open('/next')")]
    [InlineData(null, "open('/next', '_self')")]
    [InlineData(null, MakeRefresh)]
    public void A_page_leads_on_in_its_own_name(string? clicked, string? script)
    {
        using NetworkPage page = new FakeNetwork().OpenHtml(Ways, Address + "?q#h");
        if (script is null)
            WebInteraction.Click(page.View, clicked!);
        else
        {
            Press(page);
            page.Run(script);
        }
        page.Advance(1);

        AssertInTheNameOf("https://site.test", page.Next);
        Assert.Equal(Address + "?q", page.Next.Referrer);
    }

    [Theory]
    [InlineData("<meta http-equiv=refresh content='0;url=/next'>", null)]
    [InlineData("<p>x", "0;url=/next")]
    public void A_refresh_leads_on_in_the_name_of_its_page(string markup, string? header)
    {
        FakeNetwork network = new FakeNetwork().Give(
            Address,
            "text/html",
            markup,
            headers: header is null ? [] : [("Refresh", header)]
        );
        using NetworkPage page = network.Page();
        _ = page.View.LoadAsync(new WebNavigation { Address = Address });
        page.Host.RunUntilIdle();
        page.Advance(1);

        AssertInTheNameOf("https://site.test", page.Next);
        Assert.Equal(Address, page.Next.Referrer);
    }

    // Else a page could have the browser ask for an address the user once typed as if the user did.
    [Theory]
    [InlineData("history.back()")]
    [InlineData("history.go(-1)")]
    public void A_script_goes_through_the_history_in_the_name_of_its_page(string script)
    {
        FakeNetwork network = new FakeNetwork().Html(Address, "<title>First</title>").Html("https://b.test/", Script);
        using NetworkPage page = network.Page();
        page.Load(new WebNavigation { Address = Address, Referrer = "https://a.test/" });
        page.Load(new WebNavigation { Address = "https://b.test/" });

        page.Run(script);
        page.Settle();

        AssertInTheNameOf("https://b.test", page.Next);
        Assert.Equal((Address, "https://a.test/", false), (page.Next.Address, page.Next.Referrer, page.Next.IsUsers));
        Assert.True(page.Follow().IsLoaded);
        AssertInTheNameOf("https://b.test", network.Requests[^1].Initiator);
        // The user's own way there stays the user's.
        page.Go(0);
        Assert.Null(network.Requests[^1].Initiator);
    }

    // Else a page of the bank that steps back makes its own request of the form that another site sent there.
    [Fact]
    public void A_step_back_does_not_bring_a_page_nearer_than_who_led_there()
    {
        FakeNetwork network = new FakeNetwork().Html("https://bank.test/pay", "").Html("https://bank.test/", Script);
        using NetworkPage page = network.Page();
        var evil = new NetworkInitiator(WebOrigin.Of("https://evil.test/"), WebOrigin.Of("https://evil.test/"), true);
        page.Load(new WebNavigation { Address = "https://bank.test/pay", Initiator = evil });
        page.Load(new WebNavigation { Address = "https://bank.test/" });

        page.Run("history.back()");
        page.Settle();

        AssertInTheNameOf("https://evil.test", page.Next);
        Assert.False(page.Next.Initiator!.IsLocalNetwork);
    }

    [Theory]
    [InlineData("l.click()")]
    [InlineData("f.submit()")]
    [InlineData("location = 'https://b.test/'")]
    [InlineData("location.reload()")]
    [InlineData("open('https://b.test/')")]
    public void A_local_page_leads_on_in_its_own_name_and_tells_no_address(string script)
    {
        using var folder = new TempFolder();
        string path = folder.Write(
            "page.html",
            "<a id=l href='https://b.test/'>x</a><form id=f action='https://b.test/'></form>" + Script
        );
        using NetworkPage page = OpenLocal(path);
        Press(page);
        page.Run(script);

        NetworkInitiator initiator = page.Next.Initiator!;
        Assert.Equal((true, true, null), (initiator.Origin.IsOpaque, initiator.IsLocalNetwork, page.Next.Referrer));
    }

    [Fact]
    public void What_the_user_typed_is_not_in_the_report()
    {
        using NetworkPage page = new FakeNetwork().OpenHtml(
            $"<form id=f target=_blank action='/go?a=1#x'><input type=password name=p value=hunter2></form>{Script}"
        );
        page.Run("f.submit()");
        page.Run("(f.action = 'mailto:a@b.test?subject=x', f.target = '', f.submit())");

        Assert.Empty(page.Asked);
        Assert.Equal(
            [
                "Navigation to https://site.test/go#x was refused: no click or key press led to it.",
                "Navigation to mailto:a@b.test was refused: no click or key press led to it.",
            ],
            page.Issues.Select(issue => issue.Message)
        );
    }

    [Theory]
    [InlineData("location = 'mailto:a@b.test'")]
    [InlineData("location.replace('tel:1')")]
    [InlineData("location = 'ftp://b.test/x'")]
    [InlineData("l.click()")]
    [InlineData("f.submit()")]
    [InlineData("open('foo:bar', '_self')")]
    [InlineData("document.head.insertAdjacentHTML('beforeend', '<meta http-equiv=refresh content=\"0;url=foo:bar\">')")]
    public void Another_program_needs_the_users_action(string script)
    {
        const string Html = "<a id=l href='foo:bar'>x</a><form id=f method=post action='foo:bar'></form>" + Script;
        using NetworkPage page = new FakeNetwork().OpenHtml(Html);
        page.Run(script);
        page.Advance(1);
        Assert.Empty(page.Asked);
        Assert.EndsWith("was refused: no click or key press led to it.", Assert.Single(page.Issues).Message);

        using var folder = new TempFolder();
        using NetworkPage local = OpenLocal(folder.Write("page.html", Html));
        local.Run(script);
        local.Advance(1);
        Assert.Empty(local.Asked);
    }

    [Fact]
    public void One_action_of_the_user_opens_one_other_program()
    {
        using NetworkPage page = new FakeNetwork().OpenHtml(Script);
        Press(page);
        page.Run("location = 'mailto:a@b.test'");
        page.Run("location = 'mailto:c@d.test'");
        Assert.Equal(["mailto:a@b.test"], page.Asked.Select(e => e.Location));
        Press(page);
        page.Run("location = 'mailto:c@d.test'; open('/next')");
        Assert.Equal(["mailto:a@b.test", "mailto:c@d.test"], page.Asked.Select(e => e.Location));
    }

    // Letting a button go and holding a key are no other act, whoever leads there: a listener, a timer, the link or a form.
    [Fact]
    public void One_press_opens_one_other_program_by_whatever_way()
    {
        using NetworkPage page = new FakeNetwork().OpenHtml(
            """
            <a id=l href='mailto:a@b.test'>x</a><br><form action='mailto:c@d.test'><button id=b>Go</button></form>
            <script>
            l.onpointerdown = b.onpointerdown = () => location = 'tel:1';
            l.onpointerup = b.onpointerup = () => location = 'sms:2';
            l.onclick = b.onclick = () => { open('foo:3'); setTimeout(() => location = 'foo:4'); };
            </script>
            """
        );
        foreach (string clicked in (string[])["#l", "#b", "#l"])
        {
            page.Asked.Clear();
            WebInteraction.Click(page.View, clicked);
            page.Advance(1);
            Assert.Equal(["tel:1"], page.Asked.Select(e => e.Location));
        }
        Assert.Contains(
            page.Issues,
            issue => issue.Message == "Navigation to mailto:a@b.test was refused: a click or a key press opens one other program."
        );
    }

    [Theory]
    [InlineData("l.focus()", "Enter", "mailto:a@b.test")]
    [InlineData("i.focus()", "Enter", "mailto:c@d.test?n=")]
    [InlineData("onkeydown = () => location = 'tel:1'", "a", "tel:1")]
    public void A_key_that_is_held_opens_one_other_program(string script, string key, string expected)
    {
        using NetworkPage page = new FakeNetwork().OpenHtml(
            $"<a id=l href='mailto:a@b.test'>x</a><form action='mailto:c@d.test'><input id=i name=n></form>{Script}"
        );
        page.Run(script);
        for (int press = 0; press < 2; press++)
        {
            page.Asked.Clear();
            for (int i = 0; i < 6; i++)
                page.View.DispatchKey(new WebKeyEvent(key) { IsRepeat = i > 0 });
            Assert.Equal([expected], page.Asked.Select(e => e.Location));
        }
    }

    [Fact]
    public void A_click_that_opens_another_program_is_used_up()
    {
        using NetworkPage page = new FakeNetwork().OpenHtml(
            "<a id=l href='mailto:a@b.test'>x</a><script>l.onclick = () => setTimeout(() => open('/next'))</script>"
        );
        WebInteraction.Click(page.View, "#l");
        page.Advance(1);
        Assert.Equal(["mailto:a@b.test"], page.Asked.Select(e => e.Location));
    }

    // Else a page of the internet could show a file of this computer that the user has opened before.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_script_of_a_web_page_does_not_go_back_to_a_local_file(bool afterClick)
    {
        using var folder = new TempFolder();
        string path = folder.Write("private.html", "<title>Mine</title>" + Script);
        FakeNetwork network = new FakeNetwork().Html("https://b.test/", Script);
        using NetworkPage page = network.Page();
        _ = page.View.LoadAsync(path);
        page.Host.RunUntilIdle();
        page.Load(new WebNavigation { Address = "https://b.test/" });

        if (afterClick)
            Press(page);
        page.Run("history.back()");
        page.Settle();

        Assert.Empty(page.Asked);
        Assert.Equal(PageIssueKind.File, Assert.Single(page.Issues).Kind);
        Assert.DoesNotContain("private", page.Issues.First().Message, StringComparison.Ordinal);
        // The user's own way there stays open, and so does a local page's.
        page.Go(-1);
        Assert.Equal("Mine", page.View.Title);
        page.Load(new WebNavigation { Address = folder.Write("other.html", Script) });
        page.Run("history.back()");
        page.Settle();
        Assert.True(page.Follow().IsLoaded);
        Assert.Equal("Mine", page.View.Title);
    }

    [Fact]
    public void An_entry_of_a_local_file_is_not_loaded_in_the_name_of_a_web_page()
    {
        using var folder = new TempFolder();
        FakeNetwork network = new FakeNetwork();
        using NetworkPage page = network.Page();
        page.Load(new WebNavigation { Address = folder.Write("private.html", Script) });
        WebOrigin origin = WebOrigin.Of("https://b.test/");
        WebNavigation navigation = page.View.NavigationTo(0)! with { Initiator = new NetworkInitiator(origin, origin, false) };
        Assert.Equal(ResourceFailure.Refused, page.Load(navigation).Failure);
    }

    // The URL standard takes the controls and the space off an address, and no other space.
    [Theory]
    [InlineData("\u00a0file:///etc/passwd", null)]
    [InlineData("\u2003other.html", "\u2003other.html")]
    [InlineData("\u0001 other.html \u001f", "other.html")]
    [InlineData("\u0001file:///etc/other.html", "/etc/other.html")]
    public void Links_forms_and_scripts_trim_an_address_alike(string href, string? file)
    {
        using var folder = new TempFolder();
        using NetworkPage page = OpenLocal(
            folder.Write("page.html", $"<a id=l>x</a><form id=f method=post><button id=b>Go</button></form>{Script}")
        );
        WebInteraction.Element(page.View, "#l").SetAttribute("href", href);
        WebInteraction.Element(page.View, "#f").SetAttribute("action", href);
        WebInteraction.Click(page.View, "#l");
        WebInteraction.Click(page.View, "#b");
        page.Run("location = l.getAttribute('href')");

        string expected = Path.GetFullPath(file ?? "\u00a0file:/etc/passwd", folder.Path);
        Assert.Equal(Enumerable.Repeat(expected, 3), page.Asked.Select(e => e.Location));
    }

    [Fact]
    public void A_script_of_a_local_page_opens_a_local_file()
    {
        using var folder = new TempFolder();
        using NetworkPage page = OpenLocal(folder.Write("page.html", Script));
        page.Run("location = 'other.html#x'");
        Assert.Equal(Path.Combine(folder.Path, "other.html") + "#x", page.Next.Address);
    }

    [Theory]
    [InlineData(@"\\server\share\a.exe", "https://server/share/a.exe")]
    [InlineData("a.exe", "https://site.test/dir/a.exe")]
    [InlineData(@"C:\a.exe", null)]
    [InlineData("C:/a.exe", null)]
    public void A_base_that_nothing_is_relative_to_is_none(string href, string? address)
    {
        foreach (string basis in (string[])["foo:bar", "mailto:a@b.test", "c:x"])
        {
            using NetworkPage page = new FakeNetwork().OpenHtml(
                $"<base href='{basis}'><a id=l href='{href}'>x</a><form id=f method=post action='{href}'><button id=b>Go</button></form>{Script}"
            );
            WebInteraction.Click(page.View, "#l");
            WebInteraction.Click(page.View, "#b");
            page.Run("l.click()");
            page.Run("f.submit()");
            page.Run("location = l.getAttribute('href')");
            Press(page);
            page.Run("open(l.getAttribute('href'))");

            Assert.Equal(address is null ? [] : Enumerable.Repeat(address, 6), page.Asked.Select(e => e.Location));
            Assert.All(page.Asked, e => Assert.Equal(address, e.Navigation!.Address));
            Assert.Equal(address is null, page.Issues.Any());
        }
    }

    [Theory]
    [InlineData("https://[x/a b")]
    [InlineData("https://a:b/")]
    [InlineData("foo://a b/")]
    [InlineData("data:text/html,<b>x")]
    [InlineData("about:config")]
    public void What_is_no_address_of_a_page_or_a_program_does_not_leave(string href)
    {
        using var folder = new TempFolder();
        string html =
            $"<a id=l href='{href}'>x</a><form id=f method=post action='{href}'><button id=b>Go</button></form>{Script}";
        using NetworkPage web = new FakeNetwork().OpenHtml(html);
        using NetworkPage local = OpenLocal(folder.Write("page.html", html));
        foreach (NetworkPage page in (NetworkPage[])[web, local])
        {
            WebInteraction.Click(page.View, "#l");
            WebInteraction.Click(page.View, "#b");
            page.Run("location = l.getAttribute('href')");

            Assert.Empty(page.Asked);
            Assert.Contains(page.Issues, issue => issue.Message.StartsWith("Navigation to ", StringComparison.Ordinal));
            Assert.Contains(page.Issues, issue => issue.Message.StartsWith("The form was not sent: ", StringComparison.Ordinal));
        }
    }

    [Theory]
    [InlineData(@"\\server\share\a.exe")]
    [InlineData("file://server/share/a.exe")]
    public void A_file_of_another_computer_does_not_leave(string href)
    {
        using var folder = new TempFolder();
        string html = $"<a id=l href='{href}'>x</a><form action='{href}'><button id=b>Go</button></form>{Script}";
        using NetworkPage page = OpenLocal(folder.Write("page.html", html));
        WebInteraction.Click(page.View, "#l");
        WebInteraction.Click(page.View, "#b");
        page.Run("l.click()");

        Assert.Empty(page.Asked);
        Assert.Equal(2, page.Issues.Count(issue => issue.Kind == PageIssueKind.File));
    }

    [Fact]
    public void A_form_of_any_page_takes_a_drive_for_a_file()
    {
        const string Html = "<form action='C:/a.exe?x#y'><input name=a value=1><button id=b>Go</button></form>";
        using var folder = new TempFolder();
        using NetworkPage file = OpenLocal(folder.Write("page.html", Html));
        using NetworkPage markup = new FakeNetwork().Page();
        _ = markup.View.LoadHtml(Html, folder.Path);
        markup.Host.RunUntilIdle();
        markup.View.Update();
        foreach (NetworkPage page in (NetworkPage[])[file, markup])
        {
            WebInteraction.Click(page.View, "#b");
            // Where no drives are, a folder of that name beside the page.
            string path = OperatingSystem.IsWindows() ? @"C:\a.exe" : Path.Combine(folder.Path, "c:", "a.exe");
            Assert.Equal(path + "#y", page.Next.Address);
        }
    }

    // A host may give it to the system's shell, where quotes and line breaks have another meaning.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_address_leaves_as_a_browser_writes_it(bool hasNetwork)
    {
        const string Html = "<a id=l href=' MailTo:a@b.test?subject=x \"y\"&#10; '>x</a>";
        using var folder = new TempFolder();
        string path = folder.Write("page.html", Html);
        var locations = new List<string>();
        if (hasNetwork)
        {
            using NetworkPage page = OpenLocal(path);
            WebInteraction.Click(page.View, "#l");
            locations.AddRange(page.Asked.Select(e => e.Location));
        }
        else
        {
            (WebPage page, _) = WebPages.Load(new ManualWebHost(), path);
            using (page)
            {
                page.NavigationRequested += (_, e) => locations.Add(e.Location);
                page.Update();
                WebInteraction.Click(page, "#l");
            }
        }
        Assert.Equal(["mailto:a@b.test?subject=x%20%22y%22"], locations);
    }

    // What a command line reads otherwise: a handler may be registered as app.exe "%1".
    [Theory]
    [InlineData("foo:\" /select \"C:\\x", "foo:%22%20/select%20%22C:%5Cx")]
    [InlineData("mailto:a b\"@x' --evil", "mailto:a%20b%22@x'%20--evil")]
    [InlineData("foo:/a\\b`<x>^{|}%20%22~!$&()*+,;=[]", "foo:/a%5Cb%60%3Cx%3E%5E%7B%7C%7D%20%22~!$&()*+,;=[]")]
    [InlineData("foo://a\"b/c?d\\e|f#g\\h", "foo://a%22b/c?d%5Ce%7Cf#g%5Ch")]
    [InlineData("foo:%PATH%%41%4", "foo:%25PATH%25%41%254")]
    public void An_address_of_another_program_leaves_escaped(string href, string expected)
    {
        using var folder = new TempFolder();
        string path = folder.Write("page.html", $"<a id=l>x</a><form id=f method=post><button id=b>Go</button></form>{Script}");
        using NetworkPage page = OpenLocal(path);
        WebInteraction.Element(page.View, "#l").SetAttribute("href", href);
        WebInteraction.Element(page.View, "#f").SetAttribute("action", href);
        WebInteraction.Click(page.View, "#l");
        WebInteraction.Click(page.View, "#b");
        Press(page);
        page.Run("location = l.getAttribute('href')");
        // A POST to mailto: adds a body.
        Assert.Equal(Enumerable.Repeat(expected, 3), page.Asked.Select(e => e.Location.Replace("?body=", "")));

        (WebPage offline, _) = WebPages.Load(new ManualWebHost(), path);
        using (offline)
        {
            var locations = new List<string>();
            offline.NavigationRequested += (_, e) => locations.Add(e.Location);
            offline.Update();
            WebInteraction.Element(offline, "#l").SetAttribute("href", href);
            WebInteraction.Click(offline, "#l");
            Assert.Equal([expected], locations);
        }
    }

    [Theory]
    [InlineData("https://site.test/moved.html", true)]
    [InlineData("https://b.test/x.html", false)]
    [InlineData("http://site.test/x.html", false)]
    public void A_file_of_another_origin_does_not_get_the_links_name(string answered, bool isSaved)
    {
        FakeNetwork network = new FakeNetwork().Give(
            "https://site.test/file",
            _ => FakeNetwork.Answer(answered, "text/html", "<title>Other</title>"u8.ToArray())
        );
        using NetworkPage page = network.OpenHtml("<a id=l href=/file download=mine.txt>x</a>");
        WebInteraction.Click(page.View, "#l");
        WebLoadResult result = page.Follow();

        Assert.Equal((isSaved ? "mine.txt" : null, !isSaved), (result.DownloadName, result.IsLoaded));
        Assert.Equal(isSaved ? Address : answered, page.View.Address);
        result.Download?.Dispose();
    }

    // Another origin chose which file of the site it is.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_file_that_another_origin_led_back_to_does_not_get_the_links_name(bool hasLeft)
    {
        FakeNetwork network = new FakeNetwork().Give(
            "https://site.test/file",
            _ => new NetworkResponse("https://site.test/theirs.zip", 200, new MemoryStream([1]))
            {
                MediaType = "application/zip",
                HasLeftOrigin = hasLeft,
            }
        );
        using NetworkPage page = network.OpenHtml("<a id=l href=/file download=mine.zip>x</a>");
        WebInteraction.Click(page.View, "#l");
        WebLoadResult result = page.Follow();
        result.Download!.Dispose();
        Assert.Equal(hasLeft ? "theirs.zip" : "mine.zip", result.DownloadName);
    }

    [Fact]
    public void Another_origins_file_goes_by_its_own_name()
    {
        FakeNetwork network = new FakeNetwork().Give(
            "https://site.test/file",
            _ => FakeNetwork.Answer("https://b.test/theirs.zip", "application/zip", [1])
        );
        using NetworkPage page = network.OpenHtml("<a id=l href=/file download=mine.txt>x</a>");
        WebInteraction.Click(page.View, "#l");
        WebLoadResult result = page.Follow();
        result.Download!.Dispose();
        Assert.Equal("theirs.zip", result.DownloadName);
    }

    [Theory]
    [InlineData("l.click(); l.download = 'b.exe'; l.href = 'https://b.test/b'; l.rel = 'noreferrer'")]
    [InlineData("l.click(); l.removeAttribute('download'); l.remove()")]
    [InlineData("l.click(); document.head.append(Object.assign(document.createElement('base'), { href: 'https://b.test/' }))")]
    [InlineData("l.click(); history.replaceState(null, '', '/elsewhere/')")]
    public void A_link_counts_as_it_was_when_it_was_clicked(string script)
    {
        using NetworkPage page = new FakeNetwork().OpenHtml($"<a id=l href=file download=a.txt>x</a>{Script}");
        Press(page);
        page.Run(script);
        Assert.Equal(
            ("https://site.test/dir/file", "a.txt", Address),
            (page.Next.Address, page.Next.DownloadName, page.Next.Referrer)
        );
    }

    [Fact]
    public void A_script_saves_a_file_of_its_site_once_for_each_action()
    {
        using NetworkPage page = new FakeNetwork().OpenHtml(
            $"<a id=l href=/file download=a.txt>x</a><a id=d href='data:,x' download=b.txt>x</a>{Script}"
        );
        page.Run("l.click()");
        Assert.Empty(page.Asked);
        AssertRefused("no click or key press led to it");

        Press(page);
        page.Run("l.click(); l.click()");
        page.Run("l.click()");
        page.Run("d.click()");
        page.Settle();
        Assert.Equal("a.txt", page.Next.DownloadName);
        Assert.Empty(page.Host.Downloads);

        // A key that is held is no other act.
        page.View.DispatchKey(new WebKeyEvent("a") { IsRepeat = true });
        page.Run("l.click()");
        Assert.Single(page.Asked);
        AssertRefused("a click or a key press saves one file");

        Press(page);
        page.Run("d.click()");
        page.Settle();
        page.Run("l.click()");
        Assert.Single(page.Asked);
        Assert.Single(page.Host.Downloads);

        void AssertRefused(string reason) =>
            Assert.Contains(page.Issues, issue => issue.Message == $"A file was not saved: {reason}.");
    }

    // Without a download attribute the answer alone says that it is a file.
    [Fact]
    public void A_page_that_only_navigates_saves_one_file_for_each_action()
    {
        const string File = "https://site.test/z";
        FakeNetwork network = new FakeNetwork().Give(File, "application/zip", "zip");
        using NetworkPage page = network.OpenHtml($"<a id=l href=/z>x</a>{Script}");
        Assert.Equal(1, Saved(5, "location = '/z'"));
        Assert.Contains(page.Issues, issue => issue.Message.StartsWith("A file was not saved: ", StringComparison.Ordinal));
        Assert.Equal(Address, page.View.Address);

        Press(page);
        Assert.Equal(1, Saved(5, "location = '/z'"));
        // The user's own link is one act more, and the listeners of its click save nothing beside it.
        WebInteraction.Click(page.View, "#l");
        Assert.Equal(1, Saved(1, null));
        Assert.Equal(0, Saved(2, "location = '/z'"));
        // An address that the user gives is asked for by nobody else.
        for (int i = 0; i < 2; i++)
            page.Load(new WebNavigation { Address = File }).Download!.Dispose();

        int Saved(int times, string? script)
        {
            int saved = 0;
            for (int i = 0; i < times; i++)
            {
                if (script is not null)
                    page.Run(script);
                WebLoadResult result = page.Follow();
                Assert.Equal((ResourceFailure.Download, File), (result.Failure, result.Address));
                saved += result.Download is null ? 0 : 1;
                result.Download?.Dispose();
            }
            return saved;
        }
    }

    [Fact]
    public void The_users_click_on_a_link_saves_one_file_however_often_its_listeners_click()
    {
        using NetworkPage page = new FakeNetwork().OpenHtml(
            $"<a id=l href=/file download=a.txt>x</a><br><a id=m href=/other download=b.txt>x</a><script>l.onpointerdown = () => m.click()</script>"
        );
        WebInteraction.Click(page.View, "#l");
        Assert.Equal("b.txt", page.Next.DownloadName);
        WebInteraction.Click(page.View, "#m");
        WebInteraction.Click(page.View, WebInteraction.Centre(page.View, "#m"), button: WebPointerButton.Middle);
        Assert.Equal(["b.txt", "b.txt", "b.txt"], page.Asked.Select(e => e.Navigation!.DownloadName));
    }

    private static void AssertInTheNameOf(string origin, WebNavigation navigation) =>
        AssertInTheNameOf(origin, navigation.Initiator);

    private static void AssertInTheNameOf(string origin, NetworkInitiator? initiator) =>
        Assert.Equal((WebOrigin.Of(origin), false), (initiator?.Origin, initiator?.IsLocalNetwork));

    private static NetworkPage OpenLocal(string path)
    {
        NetworkPage page = new FakeNetwork().Page();
        _ = page.View.LoadAsync(path);
        page.Host.RunUntilIdle();
        page.View.Update();
        return page;
    }
}
