using System.Security.AccessControl;
using System.Security.Principal;
using Darkraise.Layout.Painting;
using Darkraise.Web;
using Darkraise.Win32UI.Controls.Web;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

// AutoReload (UX-11): the page and the local files it loaded are watched, a change reloads 200 ms later with the
// scroll position kept, and a change during a reload queues one more.
[Collection("ThemeManager")]
public sealed class WebViewReloadTests : IDisposable
{
    private const string PixelPng =
        "iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAYAAABytg0kAAAAEUlEQVR4nGP4z8DwH4QZYAwAR8oH+WdZbrcAAAAASUVORK5CYII=";

    private readonly string _folder = Directory.CreateTempSubdirectory("darkraise-webview-reload-").FullName;

    public WebViewReloadTests() => ThemeManager.Initialize();

    private string PagePath => Path.Combine(_folder, "page.html");

    private string Write(string name, string text)
    {
        string path = Path.Combine(_folder, name);
        File.WriteAllText(path, text);
        return path;
    }

    private static string Page(string marker, int height = 5000) =>
        WebViewHarness.Sheet
        + "<link rel=stylesheet href='site.css'><div id=top style='height: 10px'></div>"
        + $"<div id={marker} style='height: {height}px'></div><img id=pic src='pixel.png' width=20 height=20>";

    private WebViewHarness Open(string marker = "first", int height = 5000)
    {
        Write("page.html", Page(marker, height));
        Write("site.css", "#top { background: rgb(1, 2, 3) }");
        File.WriteAllBytes(Path.Combine(_folder, "pixel.png"), Convert.FromBase64String(PixelPng));
        var web = new WebViewHarness();
        web.View.AutoReload = true;
        web.View.Source = PagePath;
        web.Settle();
        Assert.NotNull(web.View.BoxOf("#" + marker));
        return web;
    }

    [Fact]
    public void The_page_its_style_sheets_and_its_images_are_watched()
    {
        using WebViewHarness web = Open();

        Assert.Equal(["page.html", "pixel.png", "site.css"], web.Watched.Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    // Watching a refused path would contact the server or device the loader refused.
    [Fact]
    public void A_file_the_loader_refused_is_not_watched()
    {
        Write("page.html", WebViewHarness.Sheet + "<img src='con.png'><img src='gone.png'><img src='link/pic.png'>");
        Directory.CreateSymbolicLink(Path.Combine(_folder, "link"), Path.Combine(_folder, "LPT1"));
        using var web = new WebViewHarness();
        web.View.AutoReload = true;
        web.View.Source = PagePath;
        web.Settle();

        Assert.Equal(["gone.png", "page.html"], web.Watched.Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Nothing_is_watched_without_AutoReload()
    {
        using WebViewHarness web = Open();

        Assert.Equal(1, web.Watching);
        web.View.AutoReload = false;

        Assert.Equal(0, web.Watching);
    }

    [Fact]
    public void A_change_reloads_200_ms_later_and_keeps_the_scroll_position()
    {
        using WebViewHarness web = Open();
        web.View.ScrollBy(0, 700);
        web.Settle();

        Write("page.html", Page("second"));
        web.Change();
        web.Advance(TimeSpan.FromMilliseconds(199));
        Assert.NotNull(web.View.BoxOf("#first"));

        web.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Null(web.View.BoxOf("#first"));
        Assert.NotNull(web.View.BoxOf("#second"));
        Assert.Equal(-700, web.View.BoxOf("#top")!.Value.Y);
    }

    [Fact]
    public void A_change_of_the_systems_motion_keeps_the_scroll_position_and_the_storage()
    {
        using var motion = new MotionSettingsScope(enabled: true);
        using WebViewHarness web = Open();
        Write(
            "page.html",
            Page("second")
                + "<div id=loads></div><script>localStorage.loads = Number(localStorage.loads || 0) + 1;"
                + "document.getElementById('loads').style.height = localStorage.loads * 10 + 'px'</script>"
        );
        web.View.Reload();
        web.Settle();
        web.View.ScrollBy(0, 700);
        web.Settle();

        MotionSettingsScope.Set(enabled: false);
        web.View.Reload();
        web.Settle();

        Assert.Equal(-700, web.View.BoxOf("#top")!.Value.Y);
        Assert.Equal(20, web.View.BoxOf("#loads")!.Value.Height);
    }

    [Fact]
    public void The_kept_scroll_position_is_clamped_to_the_new_height()
    {
        using WebViewHarness web = Open();
        web.View.ScrollBy(0, 4000);
        web.Settle();

        Write("page.html", Page("second", height: 1000));
        web.Change();
        web.Advance(TimeSpan.FromMilliseconds(200));

        Rectangle top = web.View.BoxOf("#top")!.Value;
        Rectangle pic = web.View.BoxOf("#pic")!.Value;
        Assert.True(top.Y < 0);
        Assert.True(pic.Bottom <= 300 && pic.Bottom > 250, $"The image ends at {pic.Bottom}.");
    }

    [Fact]
    public void The_old_frame_stays_until_the_new_page_has_one()
    {
        using WebViewHarness web = Open();
        DisplayList before = web.View.Frame!;

        Write("page.html", Page("second"));
        web.Change();
        web.Host.Advance(TimeSpan.FromMilliseconds(200));
        web.View.Tick();

        Assert.Same(before, web.View.Frame);
        web.Settle();
        Assert.NotSame(before, web.View.Frame);
    }

    [Fact]
    public void A_change_during_a_reload_queues_one_more()
    {
        using WebViewHarness web = Open();
        int loads = 0;
        web.View.Loaded += (_, _) => loads++;

        Write("page.html", Page("second"));
        web.Change();
        web.Host.Advance(TimeSpan.FromMilliseconds(200));
        web.View.Tick();
        web.Changed!();
        web.Settle();
        Assert.Equal(1, loads);

        web.Advance(TimeSpan.FromMilliseconds(199));
        Assert.Equal(1, loads);
        web.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Equal(2, loads);
        web.Advance(TimeSpan.FromMilliseconds(400));
        Assert.Equal(2, loads);
    }

    // An editor that deletes the file before it writes it again: the failure shows no page, and the next save brings
    // the page back where it was.
    [Fact]
    public void A_failed_reload_shows_no_page_and_the_file_written_again_comes_back_at_its_scroll_position()
    {
        using WebViewHarness web = Open();
        web.View.ScrollBy(0, 700);
        web.Settle();
        var failures = new List<bool>();
        web.View.LoadFailed += (_, _) => failures.Add(web.View.Frame is null && web.View.Report.Items.Count == 0);

        File.Delete(PagePath);
        web.Change();
        web.Advance(TimeSpan.FromMilliseconds(200));
        Assert.Equal([true], failures);
        Assert.Null(web.View.BoxOf("#first"));
        Assert.Equal(["page.html"], web.Watched.Select(Path.GetFileName));

        Write("page.html", Page("second"));
        web.Change();
        web.Advance(TimeSpan.FromMilliseconds(200));
        Assert.NotNull(web.View.BoxOf("#second"));
        Assert.Equal(-700, web.View.BoxOf("#top")!.Value.Y);
    }

    [Fact]
    public void A_change_to_a_style_sheet_reloads_too()
    {
        using WebViewHarness web = Open();

        Write("site.css", "#top { height: 40px !important }");
        web.Change();
        web.Advance(TimeSpan.FromMilliseconds(200));

        Assert.Equal(40, web.View.BoxOf("#top")!.Value.Height);
    }

    [Fact]
    public void A_reload_raises_Loaded_again()
    {
        using WebViewHarness web = Open();
        int loads = 0;
        web.View.Loaded += (_, _) => loads++;

        web.View.Reload();
        web.Settle();

        Assert.Equal(1, loads);
    }

    [Fact]
    public void The_default_watcher_reports_a_write_to_a_watched_file()
    {
        string path = Write("watched.txt", "one");
        using var signal = new ManualResetEventSlim();
        using (WebView.WatchLocalFiles([path], signal.Set))
        {
            File.WriteAllText(path, "two");
            Assert.True(signal.Wait(TimeSpan.FromSeconds(10)), "No change was reported.");
        }
    }

    // A user may read a file of a folder they may not list: Windows refuses to watch it.
    [Fact]
    public void A_folder_that_cannot_be_watched_leaves_the_others_watched()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows' access lists refuse the folder.");
        DirectoryInfo refused = Directory.CreateDirectory(Path.Combine(_folder, "refused"));
        string inside = Path.Combine(refused.FullName, "site.css");
        File.WriteAllText(inside, "");
        string path = Write("watched.txt", "one");
        var rule = new FileSystemAccessRule(
            WindowsIdentity.GetCurrent().User!,
            FileSystemRights.ListDirectory,
            AccessControlType.Deny
        );
        DirectorySecurity rules = refused.GetAccessControl();
        rules.AddAccessRule(rule);
        refused.SetAccessControl(rules);
        try
        {
            using var signal = new ManualResetEventSlim();
            using IDisposable watch = WebView.WatchLocalFiles([inside, path], signal.Set);
            File.WriteAllText(path, "two");
            Assert.True(signal.Wait(TimeSpan.FromSeconds(10)), "No change was reported.");
        }
        finally
        {
            rules.RemoveAccessRule(rule);
            refused.SetAccessControl(rules);
        }
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException) { }
    }

    // Its scripts ran before the position is put back: a page that scrolls itself does not move further at each reload.
    [Fact]
    public void A_page_that_scrolls_itself_comes_back_to_the_kept_position()
    {
        using WebViewHarness web = Open();
        web.View.ScrollBy(0, 700);
        web.Settle();

        Write("page.html", Page("second") + "<script>onload = () => scrollTo(0, 500);</script>");
        web.Change();
        web.Advance(TimeSpan.FromMilliseconds(200));

        Assert.NotNull(web.View.BoxOf("#second"));
        Assert.Equal(-700, web.View.BoxOf("#top")!.Value.Y);
    }
}
