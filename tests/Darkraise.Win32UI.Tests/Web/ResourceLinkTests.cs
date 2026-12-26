using Darkraise.Web;

namespace Darkraise.Win32UI.Tests.Web;

// D12 on Windows: a path one of whose components is a link resolving to a network or device path is refused; a
// junction to a local folder is read. Creating a symbolic link needs the privilege the hosted runner's account holds;
// without it the test skips.
public sealed class ResourceLinkTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("webview-links-").FullName;

    public void Dispose()
    {
        foreach (string entry in Directory.EnumerateFileSystemEntries(_root))
        {
            if (new DirectoryInfo(entry).LinkTarget is not null)
                Directory.Delete(entry);
        }
        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void A_link_to_a_network_path_is_refused_before_anything_is_read()
    {
        string link = Path.Combine(_root, "share");
        try
        {
            Directory.CreateSymbolicLink(link, @"\\localhost\C$\Windows");
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException)
        {
            Assert.Skip($"no symbolic link privilege: {e.Message}");
        }
        string page = Path.Combine(link, "win.ini");

        ResourceLoadResult result = LocalResourceLoader.Instance.Load(page, 1 << 20, CancellationToken.None);

        Assert.Equal(ResourceFailure.Refused, result.Failure);
        Assert.Equal("The path goes through a link to a network or device path.", LocalResourceLoader.Instance.Classify(page));
    }

    [Fact]
    public void A_link_to_a_device_path_is_refused()
    {
        string link = Path.Combine(_root, "device");
        try
        {
            Directory.CreateSymbolicLink(link, @"\\?\GLOBALROOT\Device");
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException)
        {
            Assert.Skip($"no symbolic link privilege: {e.Message}");
        }

        Assert.Equal(
            "The path goes through a link to a network or device path.",
            LocalResourceLoader.Instance.Classify(Path.Combine(link, "page.html"))
        );
    }

    [Fact]
    public void A_junction_to_a_local_folder_is_read()
    {
        string target = Directory.CreateDirectory(Path.Combine(_root, "target")).FullName;
        File.WriteAllText(Path.Combine(target, "page.html"), "<p>local</p>");
        string junction = Path.Combine(_root, "junction");
        using (
            var mklink = System.Diagnostics.Process.Start(
                new System.Diagnostics.ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", junction, target])
                {
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                }
            )!
        )
        {
            Assert.True(mklink.WaitForExit(30_000));
            Assert.Equal(0, mklink.ExitCode);
        }

        ResourceLoadResult result = LocalResourceLoader.Instance.Load(
            Path.Combine(junction, "page.html"),
            1 << 20,
            CancellationToken.None
        );

        Assert.Equal(ResourceFailure.None, result.Failure);
    }
}
