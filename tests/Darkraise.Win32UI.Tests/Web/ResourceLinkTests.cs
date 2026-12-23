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

    [Theory]
    [InlineData("report.html", ResourceFailure.None)]
    [InlineData(@"\report.html", ResourceFailure.None)]
    [InlineData("missing.html", ResourceFailure.NotFound)]
    [InlineData("CON.html", ResourceFailure.Refused)]
    public void A_link_to_a_file_of_its_folder_or_drive_is_as_that_file(string target, ResourceFailure expected)
    {
        File.WriteAllText(Path.Combine(_root, "report.html"), "<p>local</p>");
        string link = Path.Combine(_root, "latest.html");
        try
        {
            // From the drive's root.
            File.CreateSymbolicLink(link, target.StartsWith('\\') ? _root[2..] + target : target);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException)
        {
            Assert.Skip($"no symbolic link privilege: {e.Message}");
        }
        try
        {
            Assert.Equal(expected, LocalResourceLoader.Instance.Load(link, 1 << 20, CancellationToken.None).Failure);
        }
        finally
        {
            File.Delete(link);
        }
    }

    [Fact]
    public void A_junction_to_a_local_folder_is_read()
    {
        string target = Directory.CreateDirectory(Path.Combine(_root, "target")).FullName;
        File.WriteAllText(Path.Combine(target, "page.html"), "<p>local</p>");
        string junction = Path.Combine(_root, "junction");
        Assert.Equal(0, Run("cmd.exe", "/c", "mklink", "/J", junction, target).ExitCode);

        ResourceLoadResult result = LocalResourceLoader.Instance.Load(
            Path.Combine(junction, "page.html"),
            1 << 20,
            CancellationToken.None
        );

        Assert.Equal(ResourceFailure.None, result.Failure);
    }

    // The drive's own volume, mounted a second time in the test's folder: its files are the drive's.
    [Fact]
    public void A_volume_mounted_in_a_folder_is_read()
    {
        string page = Path.Combine(_root, "page.html");
        File.WriteAllText(page, "<p>local</p>");
        string mount = Directory.CreateDirectory(Path.Combine(_root, "mount")).FullName;
        string drive = Path.GetPathRoot(_root)!;
        string volume = Run("mountvol.exe", drive, "/L").Output.Trim();
        if (Run("mountvol.exe", mount, volume) is { ExitCode: not 0 } refused)
            Assert.Skip($"no privilege to mount a volume: {refused.Output}");
        try
        {
            ResourceLoadResult result = LocalResourceLoader.Instance.Load(
                Path.Combine(mount, page[drive.Length..]),
                1 << 20,
                CancellationToken.None
            );

            Assert.Equal((ResourceFailure.None, null), (result.Failure, result.Reason));
        }
        finally
        {
            Assert.Equal(0, Run("mountvol.exe", mount, "/D").ExitCode);
        }
    }

    private static (int ExitCode, string Output) Run(string program, params string[] arguments)
    {
        using var process = System.Diagnostics.Process.Start(
            new System.Diagnostics.ProcessStartInfo(program, arguments) { RedirectStandardOutput = true }
        )!;
        string output = process.StandardOutput.ReadToEnd();
        Assert.True(process.WaitForExit(30_000));
        return (process.ExitCode, output);
    }
}
