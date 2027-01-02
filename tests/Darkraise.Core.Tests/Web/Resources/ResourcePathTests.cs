using System.Text;
using Darkraise.Tests.Web.Page;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Resources;

// D12 on Linux: how references resolve, which paths the default loader refuses (the Windows rules apply on every
// system), links to refused paths, and data: URIs.
[Trait("Category", "Webview")]
public sealed class ResourcePathTests
{
    private static readonly string Base = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "pages"));

    [Theory]
    [InlineData("style.css", "style.css")]
    [InlineData("css/main.css?v=3#top", "css/main.css")]
    [InlineData("..\\shared\\a.css", "../shared/a.css")]
    [InlineData("my%20file.css", "my file.css")]
    [InlineData("  img/a.png\n", "img/a.png")]
    public void Relative_references_resolve_against_the_base(string reference, string expected)
    {
        WebReference resolved = WebReference.Resolve(reference, Base);

        Assert.Equal(WebReferenceKind.Local, resolved.Kind);
        Assert.Equal(Path.GetFullPath(Path.Combine(Base, expected)), resolved.Location);
    }

    [Theory]
    [InlineData("file:///srv/pages/a.css", "/srv/pages/a.css")]
    [InlineData("file://localhost/srv/a%20b.css", "/srv/a b.css")]
    [InlineData("FILE:///srv/x.css?q", "/srv/x.css")]
    public void File_urls_resolve_to_paths(string reference, string expected)
    {
        WebReference resolved = WebReference.Resolve(reference, Base);

        Assert.Equal(WebReferenceKind.Local, resolved.Kind);
        Assert.Equal(Path.GetFullPath(expected, Base), resolved.Location);
    }

    [Theory]
    [InlineData("images/\npic.png", "images/pic.png")]
    [InlineData("images/pic\t.p\r\nng", "images/pic.png")]
    [InlineData("data:image/svg+xml,<svg\nxmlns='x'/>", "data:image/svg+xml,<svg\nxmlns='x'/>")]
    public void Line_breaks_and_tabs_are_not_of_a_reference_but_of_data(string reference, string same)
    {
        WebReference resolved = WebReference.Resolve(reference, Base);

        Assert.True(resolved.IsLoadable);
        Assert.Equal(WebReference.Resolve(same, Base), resolved);
        Assert.Equal(same.Contains('\n'), resolved.Location.Contains('\n'));
    }

    // The forms that "file://" + path and location.pathname give on Windows, and browsers' others.
    [Theory]
    [InlineData("file:///C:/pages/a.css")]
    [InlineData("file://C:/pages/a.css")]
    [InlineData(@"file://C:\pages\a.css")]
    [InlineData("file:////C:/pages/a.css")]
    [InlineData("file:/C:/pages/a.css")]
    [InlineData("file:C:/pages/a.css")]
    [InlineData("file:///C|/pages/a.css")]
    [InlineData("file://localhost/C:/pages/a.css")]
    [InlineData("/C:/pages/a.css")]
    [InlineData(@"\C:\pages\a.css")]
    [InlineData("//C:/pages/a.css?q#h")]
    public void An_address_with_a_drive_is_the_file_on_it(string reference) =>
        Assert.Equal(WebReference.Resolve("C:/pages/a.css", Base), WebReference.Resolve(reference, Base));

    [Theory]
    [InlineData("/shared/a.css")]
    [InlineData(@"\shared\a.css")]
    [InlineData("file:/shared/a.css")]
    public void A_reference_from_the_root_stays_on_the_pages_drive(string reference)
    {
        string root = OperatingSystem.IsWindows() ? @"Q:\" : "/";
        Assert.Equal(
            Path.Combine(root, "shared", "a.css"),
            WebReference.Resolve(reference, Path.Combine(root, "pages", "2026")).Location
        );
    }

    [Theory]
    [InlineData("http://example.com/a.css")]
    [InlineData("https://fonts.googleapis.com/css2?family=Inter")]
    [InlineData("HTTPS://cdn.example.com/x.js")]
    [InlineData("ftp://example.com/a")]
    [InlineData("wss://example.com/socket")]
    [InlineData("//cdn.jsdelivr.net/npm/chart.js")]
    [InlineData("\\\\cdn.example.com\\x.js")]
    [InlineData("%2F%2Fserver/share/a.css")]
    [InlineData("%5C%5Cserver%5Cshare%5Ca.css")]
    public void Network_references_are_never_loadable(string reference)
    {
        WebReference resolved = WebReference.Resolve(reference, Base);

        Assert.Equal(WebReferenceKind.Network, resolved.Kind);
        Assert.False(resolved.IsLoadable);
        Assert.Equal("network access is off", resolved.Reason);
    }

    [Theory]
    [InlineData("javascript:alert(1)", "The javascript: scheme is not supported.")]
    [InlineData("blob:abc", "The blob: scheme is not supported.")]
    [InlineData("chrome://settings", "The chrome: scheme is not supported.")]
    [InlineData("file://server/share/a.css", "A file on another computer (file://host/) is not read.")]
    [InlineData("a%00b.css", "The path is not valid.")]
    // Refused by its text: normalizing it, which would fail here, asks the server on Windows.
    [InlineData("file:////server/share/%00~x.png", "Network paths are not read.")]
    [InlineData("   ", "The reference is empty.")]
    [InlineData("file:%5C%3F%3F%5CUNC%5Cserver%5Cshare%5Cx.png", "Device paths are not read.")]
    [InlineData("file:%5C%5Cserver%5Cshare%5Cx.png", "Network paths are not read.")]
    [InlineData("%5C%3F%3F%5CC:%5Cpages%5Cx.png", "Device paths are not read.")]
    public void Other_references_are_refused(string reference, string reason)
    {
        WebReference resolved = WebReference.Resolve(reference, Base);

        Assert.Equal(WebReferenceKind.Refused, resolved.Kind);
        Assert.Equal(reason, resolved.Reason);
    }

    [Fact]
    public void A_drive_letter_is_not_a_scheme_and_data_uris_pass_through()
    {
        Assert.Equal(WebReferenceKind.Local, WebReference.Resolve("C:/pages/a.css", Base).Kind);
        WebReference data = WebReference.Resolve("data:text/css,body{}", Base);
        Assert.Equal(WebReferenceKind.Data, data.Kind);
        Assert.Equal("data:text/css,body{}", data.Location);
    }

    [Theory]
    [InlineData("\\\\server\\share\\a.css", "Network paths are not read.")]
    [InlineData("//server/share/a.css", "Network paths are not read.")]
    [InlineData("\\\\?\\C:\\pages\\a.css", "Device paths are not read.")]
    [InlineData("\\\\.\\COM1", "Device paths are not read.")]
    [InlineData("\\??\\UNC\\server\\share\\a.css", "Device paths are not read.")]
    [InlineData("/pages/CON", "The device name CON is not read.")]
    [InlineData("/pages/con.css", "The device name CON is not read.")]
    [InlineData("C:\\pages\\aux.tar.gz", "The device name AUX is not read.")]
    [InlineData("/pages/Nul /a.css", "The device name NUL is not read.")]
    [InlineData("/pages/prn.html", "The device name PRN is not read.")]
    [InlineData("/pages/COM1.css", "The device name COM1 is not read.")]
    [InlineData("/pages/lpt9.png", "The device name LPT9 is not read.")]
    [InlineData("/pages/COM\u00B9.css", "The device name COM\u00B9 is not read.")]
    [InlineData("/pages/conout$", "The device name CONOUT$ is not read.")]
    [InlineData("/dev/zero", "Device paths are not read.")]
    [InlineData("/proc/self/environ", "Device paths are not read.")]
    [InlineData("/sys", "Device paths are not read.")]
    public void Network_and_device_paths_are_refused(string path, string reason) =>
        Assert.Equal(reason, LocalResourceLoader.RefusalOf(path));

    [Theory]
    [InlineData("/pages/console.css")]
    [InlineData("/pages/com10.css")]
    [InlineData("/pages/contents/a.css")]
    [InlineData("/devices/a.css")]
    [InlineData("/home/me/dev/a.css")]
    [InlineData("C:\\pages\\auxiliary.png")]
    public void Names_that_only_start_like_devices_are_read(string path) => Assert.Null(LocalResourceLoader.RefusalOf(path));

    [Fact]
    public void Links_to_device_names_are_refused_and_links_to_files_are_read()
    {
        using var folder = new TempFolder();
        string file = folder.Write("real.css", "body{}");
        string device = Path.Combine(folder.Path, "CON.css");
        File.CreateSymbolicLink(Path.Combine(folder.Path, "good.css"), file);
        File.CreateSymbolicLink(Path.Combine(folder.Path, "bad.css"), device);
        File.CreateSymbolicLink(Path.Combine(folder.Path, "hop.css"), Path.Combine(folder.Path, "bad.css"));
        Directory.CreateSymbolicLink(Path.Combine(folder.Path, "dir"), Path.Combine(folder.Path, "LPT1"));
        var loader = new LocalResourceLoader(_ => false);

        Assert.Null(loader.Classify(Path.Combine(folder.Path, "good.css")));
        ResourceLoadResult read = loader.Load(Path.Combine(folder.Path, "good.css"), 100, default);
        Assert.Equal("body{}", Encoding.UTF8.GetString(read.Content.Span));
        foreach (string refused in (string[])["bad.css", "hop.css", "dir/a.css"])
        {
            ResourceLoadResult result = loader.Load(Path.Combine(folder.Path, refused), 100, default);
            Assert.Equal(ResourceFailure.Refused, result.Failure);
            Assert.Equal("The path goes through a link to a network or device path.", result.Reason);
        }
    }

    [Theory]
    [InlineData(@"GLOBALROOT\Device", true)]
    [InlineData(@"Volume{0a1b}\page.html", true)]
    [InlineData("pipe/x", true)]
    [InlineData(@"\Device\Mup\server\share", true)]
    [InlineData(@"\GLOBAL??\UNC\server\share", true)]
    [InlineData(@"\pages\main.css", true)]
    [InlineData("main.css", true)]
    [InlineData(@"..\shared\main.css", false)]
    [InlineData("./main.css", false)]
    [InlineData(@"C:\pages\main.css", false)]
    [InlineData(@"\\server\share", false)]
    public void A_windows_link_target_that_could_name_a_device_is_told_from_a_path(string target, bool device) =>
        Assert.Equal(device, LocalResourceLoader.MayNameDevice(target));

    [Theory]
    [InlineData(@"Volume{0a1b2c3d-0000-0000-0000-100000000000}\", true)]
    [InlineData("volume{0A1B2C3D-0000-0000-0000-100000000000}", true)]
    [InlineData(@"Volume{0a1b2c3d-0000-0000-0000-100000000000}\pages", false)]
    [InlineData(@"Volume{0a1b}\", false)]
    [InlineData(@"Volume\", false)]
    [InlineData(@"GLOBALROOT\Device", false)]
    [InlineData(@"\Device\Mup\server\share", false)]
    public void Only_a_volumes_own_name_is_a_volume_mounted_in_a_folder(string target, bool isVolume) =>
        Assert.Equal(isVolume, LocalResourceLoader.IsMountedVolume(target));

    [Fact]
    public void A_link_loop_is_refused()
    {
        using var folder = new TempFolder();
        File.CreateSymbolicLink(Path.Combine(folder.Path, "a.css"), Path.Combine(folder.Path, "b.css"));
        File.CreateSymbolicLink(Path.Combine(folder.Path, "b.css"), Path.Combine(folder.Path, "a.css"));

        ResourceLoadResult result = new LocalResourceLoader(_ => false).Load(Path.Combine(folder.Path, "a.css"), 100, default);

        Assert.Equal(ResourceFailure.Refused, result.Failure);
        Assert.Equal("The path goes through too many links.", result.Reason);
    }

    [Fact]
    public void A_file_on_a_network_drive_is_refused()
    {
        using var folder = new TempFolder();
        string file = folder.Write("a.css", "body{}");
        var loader = new LocalResourceLoader(path => path == file);

        ResourceLoadResult result = loader.Load(file, 100, default);

        Assert.Equal(ResourceFailure.Refused, result.Failure);
        Assert.Equal("The file is on a network drive.", result.Reason);
    }

    // Looking for links on a network drive would already contact it.
    [Fact]
    public void A_network_drive_is_refused_before_its_folders_are_probed()
    {
        using var folder = new TempFolder();
        string file = folder.Write("real.css", "body{}");
        string mapped = Path.Combine(folder.Path, "mapped.css");
        File.CreateSymbolicLink(mapped, file);

        Assert.Equal("The file is on a network drive.", new LocalResourceLoader(path => path == mapped).Classify(mapped));
    }

    [Fact]
    public void Missing_files_folders_and_large_files_fail_with_their_reason()
    {
        using var folder = new TempFolder();
        string file = folder.Write("ten.txt", "0123456789");
        var loader = new LocalResourceLoader(_ => false);

        ResourceLoadResult missing = loader.Load(Path.Combine(folder.Path, "none.css"), 100, default);
        ResourceLoadResult directory = loader.Load(folder.Path, 100, default);
        ResourceLoadResult large = loader.Load(file, 9, default);
        ResourceLoadResult exact = loader.Load(file, 10, default);

        Assert.Equal((ResourceFailure.NotFound, "The file does not exist."), (missing.Failure, missing.Reason));
        Assert.Equal((ResourceFailure.Refused, "The path is a folder."), (directory.Failure, directory.Reason));
        Assert.Equal((ResourceFailure.TooLarge, "The file is larger than 9 bytes."), (large.Failure, large.Reason));
        Assert.True(exact.IsLoaded);
        Assert.Equal(10, exact.Content.Length);
        Assert.Throws<OperationCanceledException>(() => loader.Load(file, 100, new CancellationToken(canceled: true)));
    }

    [Theory]
    [InlineData("data:,Hello%2C%20World", "Hello, World", "text/plain")]
    [InlineData("data:text/css;base64,Ym9keXt9", "body{}", "text/css")]
    [InlineData("data:text/css;charset=utf-8;base64,Ym9k eXt9\n", "body{}", "text/css;charset=utf-8")]
    [InlineData("data:;base64,YQ", "a", "text/plain")]
    [InlineData("data:;base64,YR==", "a", "text/plain")]
    [InlineData("data:text/plain,caf\u00E9", "caf\u00E9", "text/plain")]
    public void Data_uris_decode(string uri, string text, string mediaType)
    {
        ResourceLoadResult result = LocalResourceLoader.Instance.Load(uri, 100, default);

        Assert.True(result.IsLoaded);
        Assert.Equal(text, Encoding.UTF8.GetString(result.Content.Span));
        Assert.Equal(mediaType, result.MediaType);
    }

    [Theory]
    [InlineData("data:text/css;base64,Ym9k*Xt9", ResourceFailure.Unreadable)]
    [InlineData("data:text/css;base64,Y", ResourceFailure.Unreadable)]
    [InlineData("data:text/css", ResourceFailure.Unreadable)]
    [InlineData("data:,0123456789A", ResourceFailure.TooLarge)]
    public void Bad_or_large_data_uris_fail(string uri, ResourceFailure failure) =>
        Assert.Equal(failure, LocalResourceLoader.Instance.Load(uri, 10, default).Failure);
}
