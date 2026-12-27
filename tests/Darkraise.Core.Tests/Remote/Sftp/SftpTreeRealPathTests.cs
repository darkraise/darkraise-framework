using Darkraise.Remote.Sftp.Transfers;

namespace Darkraise.Tests.Remote.Sftp;

// The path of a local folder without a link in it. The temporary folder itself can lie behind one, as on macOS, so every path
// here is held against what its root comes to.
public sealed class SftpTreeRealPathTests : IDisposable
{
    private readonly SftpTreeFolderForTests _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void A_path_without_a_link_stays_as_it_is()
    {
        Directory.CreateDirectory(_folder.PathOf("a/b"));
        Assert.Equal(Real("a/b"), SftpTreeRealPath.Of(_folder.PathOf("a/b")));
        Assert.Equal(Real("a/b"), SftpTreeRealPath.Of(Path.Join(_folder.Root, "a/./b/../b/")));
        // What is not there is no link.
        Assert.Equal(Real("a/none/deeper"), SftpTreeRealPath.Of(_folder.PathOf("a/none/deeper")));
        string root = Path.GetPathRoot(_folder.Root)!;
        Assert.Equal(root, SftpTreeRealPath.Of(root));
    }

    // Each target is relative to the folder its link lies in, but for the one that starts with the test's own folder.
    [Theory]
    [InlineData("beside", "real", "beside", "real")]
    [InlineData("in the middle", "real", "in the middle/inner", "real/inner")]
    [InlineData("a/up", "../real/inner", "a/up", "real/inner")]
    [InlineData("a/far", "../a/../real/./inner", "a/far", "real/inner")]
    [InlineData("nowhere", "none/here", "nowhere/deeper", "none/here/deeper")]
    [InlineData("whole", "{root}/real", "whole/inner", "real/inner")]
    public void A_link_is_replaced_by_what_it_leads_to(string link, string target, string path, string expected)
    {
        Directory.CreateDirectory(_folder.PathOf("real/inner"));
        _folder.AddLink(link, target.Replace("{root}", _folder.Root, StringComparison.Ordinal), toFolder: true);
        Assert.Equal(Real(expected), SftpTreeRealPath.Of(_folder.PathOf(path)));
    }

    // `..` in the target of a link means the folder above what the names before it lead to, and not the one above the link.
    [Fact]
    public void Two_dots_go_up_from_where_a_link_has_led()
    {
        Directory.CreateDirectory(_folder.PathOf("real/inner"));
        _folder.AddLink("short", "real/inner", toFolder: true);
        _folder.AddLink("up", "short/..", toFolder: true);
        _folder.AddLink("again", "up", toFolder: true);
        Assert.Equal(Real("real"), SftpTreeRealPath.Of(_folder.PathOf("up")));
        Assert.Equal(Real("real/inner"), SftpTreeRealPath.Of(_folder.PathOf("again/inner")));
    }

    // This is what .NET says of a folder in which Windows has mounted a volume. To mount one takes an administrator, so a link of
    // that name stands in for it.
    [Fact]
    public void A_mounted_volume_is_no_link()
    {
        _folder.AddLink("mounted", "Volume{0}", toFolder: true);
        string expected = OperatingSystem.IsWindows() ? "mounted/inner" : "Volume{0}/inner";
        Assert.Equal(Real(expected), SftpTreeRealPath.Of(_folder.PathOf("mounted/inner")));
    }

    [Fact(Timeout = 30_000)]
    public void Links_that_lead_round_in_a_circle_are_refused()
    {
        _folder.AddLink("one", "two", toFolder: true);
        _folder.AddLink("two", "one", toFolder: true);
        Assert.Throws<IOException>(() => SftpTreeRealPath.Of(_folder.PathOf("one")));
    }

    private string Real(string path) => Path.GetFullPath(path, SftpTreeRealPath.Of(_folder.Root));
}
