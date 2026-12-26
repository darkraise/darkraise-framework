using Darkraise.Remote.Sftp;

namespace Darkraise.Tests.Remote.Behaviour;

[Trait("Category", "RemoteServer")]
[Collection("RemoteServers")]
public class SftpTreeTests : SftpBehaviourTests
{
    private static readonly DateTime FirstTime = new(2001, 2, 3, 4, 5, 6, DateTimeKind.Utc);

    private static readonly string[] Folders =
    [
        "",
        "folder/",
        "folder/inner/",
        "folder/inner/-r/",
        "$HOME/",
        " two  spaces/",
        "\u00e9t\u00e9/",
        "\u00e9t\u00e9/\u65e5\u672c\u8a9e/",
    ];

    // What a shell, a pattern, a URL or a careless path takes for something else, and a name of 250 bytes, behind which there
    // is no room for the ending of a partial file. The second list is for the systems that hold those names.
    private static readonly string[] Names =
    [
        " starts with a space",
        "-rf",
        "--",
        ".hidden",
        "...and more",
        "~",
        "~root",
        "$(id)",
        "`id`",
        "it's; here & there",
        "100%",
        "%2e%2e",
        "#a=b+c@d",
        "[a-z]{1,2}!",
        "e\u0301te\u0301",
        "\u65e5\u672c\u8a9e \U0001F600",
        new('\u00e9', 125),
        .. OperatingSystem.IsWindows()
            ? Array.Empty<string>()
            : ["back\\slash", "C:x", "*?", "\"quoted\"", "<a|b>", "ends with a dot.", "ends with a space ", "CON"],
    ];

    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.AllIds), MemberType = typeof(AnnouncedServers))]
    public async Task Moves_a_tree_of_odd_names_each_way(string server)
    {
        await using SftpClient client = await OpenAsync(server);
        CancellationToken cancellation = TestContext.Current.CancellationToken;
        string source = Path.Combine(LocalFolder, "source");
        string copy = Path.Combine(LocalFolder, "copy");
        string[] files = CreateTree(source);
        var options = new SftpTransferOptions { PreserveTimes = true };

        SftpTreeResult up = await client.UploadTreeAsync(source, RemotePath("tree"), options, cancellationToken: cancellation);

        AssertMoved(files, up);
        Assert.True(up.ProblemCount == 0, string.Join("\n", up.Problems));
        string found = await AskHostAsync("cd tree; test -d empty; find . -type f -printf '%P\\0'");
        Assert.Equal(files, Sorted(found.Split('\0', StringSplitOptions.RemoveEmptyEntries)));

        // One name that is no text and one that would write a second line into every list: neither may get into a local folder.
        await AskHostAsync("cd tree/empty; touch $'\\xff' $'two\\nlines'");
        SftpTreeResult down = await client.DownloadTreeAsync(RemotePath("tree"), copy, options, cancellationToken: cancellation);

        AssertMoved(files, down);
        Assert.Equal(["two\nlines", "\udcff"], Sorted(down.Problems.Select(problem => SftpPath.GetFileName(problem.Path))));
        Assert.All(down.Problems, problem => Assert.Equal(SftpProblemKind.NameRefused, problem.Kind));
        AssertCopied(files, source, copy);

        options.Resume = true;
        SftpTreeResult again = await client.UploadTreeAsync(source, RemotePath("tree"), options, cancellationToken: cancellation);
        Assert.Equal((0, files.Length), (again.FileCount, again.UnchangedFileCount));
    }

    // Writes files of different lengths and times and gives their paths, one of which is in each folder for every name.
    private static string[] CreateTree(string root)
    {
        string[] files = Sorted(Folders.SelectMany(folder => Names.Select(name => folder + name)));
        foreach (string folder in Folders.Append("empty"))
        {
            Directory.CreateDirectory(Path.Combine(root, folder));
        }

        foreach ((int index, string file) in files.Index())
        {
            string path = Path.Combine(root, file);
            byte[] content = new byte[index * index];
            new Random(index).NextBytes(content);
            File.WriteAllBytes(path, content);
            File.SetLastWriteTimeUtc(path, FirstTime.AddHours(index));
        }

        foreach (string folder in Folders)
        {
            Directory.SetLastWriteTimeUtc(Path.Combine(root, folder), FirstTime);
        }

        return files;
    }

    private static void AssertMoved(string[] files, SftpTreeResult result)
    {
        Assert.Equal(files.Length, result.FileCount);
        Assert.Equal(Folders.Length + 1, result.DirectoryCount);
        Assert.Equal(Enumerable.Range(0, files.Length).Sum(index => index * index), result.BytesTransferred);
    }

    private static void AssertCopied(string[] files, string source, string copy)
    {
        IEnumerable<string> copied = Directory
            .GetFiles(copy, "*", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(copy, path).Replace(Path.DirectorySeparatorChar, '/'));
        Assert.Equal(files, Sorted(copied));
        foreach (string file in files)
        {
            string from = Path.Combine(source, file);
            string to = Path.Combine(copy, file);
            Assert.True(File.ReadAllBytes(from).AsSpan().SequenceEqual(File.ReadAllBytes(to)), $"{file} has other bytes.");
            Assert.Equal(File.GetLastWriteTimeUtc(from), File.GetLastWriteTimeUtc(to));
        }

        foreach (string folder in Folders)
        {
            Assert.Equal(FirstTime, Directory.GetLastWriteTimeUtc(Path.Combine(copy, folder)));
        }
    }

    private static string[] Sorted(IEnumerable<string> names) => [.. names.Order(StringComparer.Ordinal)];
}
