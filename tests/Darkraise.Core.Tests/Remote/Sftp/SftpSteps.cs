using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Sftp;
using Darkraise.Remote.Sftp.Protocol;

namespace Darkraise.Tests.Remote.Sftp;

// What a client does with a server, in steps that hold for every server: browsing, an append, an upload with times, one that is
// cut off and resumed, a copy, both renames and a tree each way. SftpHabitsTests runs them against the peer under each habit,
// SftpServerProcessTests against an installed sftp-server, so that both are held to one behaviour.
//
// `open` starts a session as SftpSession.OpenAsync takes it, two times in one run, the second one after the first has been
// disposed. `remote` is an empty folder on the server, absolute or relative to where a session starts, `local` an empty folder
// here. The steps write nowhere else and leave their files, which the caller removes with the folders.
internal sealed class SftpSteps(
    Func<IRemoteByteSink, CancellationToken, Task<ISftpLink>> open,
    SftpSessionSettings settings,
    string remote,
    string local
)
{
    // A resumable upload has no more than this under way, and goes on that far before the end of what an earlier one has left.
    private const long Rewind = 4 * 1024 * 1024;

    // The upload that is cut off: how much the server has acknowledged by then, which leaves something to go on from, and the
    // whole length, which is more than that and all that can be under way.
    private const long CutAt = Rewind + 100_000;
    private const int CutLength = 9_000_001;

    // Made once, because every run of the steps needs all of it three times.
    private static readonly Lazy<byte[]> CutContent = new(static () => Bytes(CutLength));

    // A whole second, because the protocol knows nothing finer.
    private static readonly DateTime Time = new(2024, 2, 29, 12, 34, 56, DateTimeKind.Utc);

    // The tree, with the permissions that its parts have on Unix. The lengths are none, one byte, what one request takes, and
    // more than that. One folder stays empty.
    private static readonly (string Path, int Length, string Bits)[] TreeFiles =
    [
        (".profile", 1, "600"),
        ("empty", 0, "644"),
        ("photos/2024/a b.raw", 300_001, "755"),
        ("photos/2024/c.raw", 32_768, "444"),
        ("photos/index", 4_000, "640"),
    ];

    private static readonly (string Path, string Bits)[] TreeFolders =
    [
        ("photos", "755"),
        ("photos/2024", "700"),
        ("photos/none", "750"),
    ];

    // How long the partial file is that the first session leaves to the second one.
    private long _kept;

    // What the server keeps. Git's sftp-server on Windows keeps neither bits nor links.
    public bool KeepsPermissions { get; init; } = true;

    public bool KeepsLinks { get; init; } = true;

    // What it has to announce, where the caller knows that.
    public SftpExtensions? Announced { get; init; }

    // Whether it says what a name stands for, which a server that sends no permissions does not.
    public bool SaysTypes { get; init; } = true;

    // All of them, in the order above. Each failure names its step.
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        // Progress comes at most ten times a second. On a clock that each report moves on there is one for every piece, so the
        // upload is cut at the same place on every machine.
        var clock = new ManualClock();
        await using (SftpClient client = await SftpClient.OpenAsync(open, settings with { Time = clock }, cancellationToken))
        {
            Assert.Equal(Announced ?? client.Extensions, client.Extensions);
            await TakeAsync("browsing", () => BrowseAsync(client, cancellationToken));
            await TakeAsync("append", () => AppendAsync(client, cancellationToken));
            await TakeAsync("upload with times", () => UploadAsync(client, cancellationToken));
            await TakeAsync("upload that is cut off", () => CutAsync(client, clock, cancellationToken));
            await TakeAsync("end of a session", () => WaitForTheLastAsync(client, cancellationToken));
        }

        await using (SftpClient client = await SftpClient.OpenAsync(open, settings, cancellationToken))
        {
            await TakeAsync("resumed upload", () => ResumeAsync(client, cancellationToken));
            await TakeAsync("copy", () => CopyAsync(client, cancellationToken));
            await TakeAsync("renames", () => RenameAsync(client, cancellationToken));
            await TakeAsync("upload of a tree", () => UploadTreeAsync(client, cancellationToken));
            await TakeAsync("download of a tree", () => DownloadTreeAsync(client, cancellationToken));
            await TakeAsync("download of a tree with a link", () => DownloadLinkedTreeAsync(client, cancellationToken));
            await TakeAsync("end of a session", () => WaitForTheLastAsync(client, cancellationToken));
        }
    }

    private static async Task TakeAsync(string name, Func<Task> step)
    {
        try
        {
            await step();
        }
        catch (Exception e)
        {
            throw new InvalidOperationException($"The step \"{name}\" failed. {e.Message}", e);
        }
    }

    // Nobody waits for a file to be closed that was only read. This question goes behind it, so the server has done all by then.
    private static Task<string> WaitForTheLastAsync(SftpClient client, CancellationToken token) =>
        client.GetRealPathAsync(".", token);

    private async Task BrowseAsync(SftpClient client, CancellationToken token)
    {
        string folder = At("browsed");
        string inner = SftpPath.Combine(folder, "inner");
        string file = SftpPath.Combine(folder, "notes.txt");
        string missing = SftpPath.Combine(folder, "missing");
        Assert.True(await client.CreateDirectoryAsync(folder, Mode("700"), token));
        Assert.False(await client.CreateDirectoryAsync(folder, Mode("700"), token));
        Assert.True(await client.CreateDirectoryAsync(inner, cancellationToken: token));
        await WriteAsync(client, file, FileMode.CreateNew, "hello"u8.ToArray(), token);
        await RefusedAsync(SftpError.FileAlreadyExists, () => client.CreateDirectoryAsync(file, cancellationToken: token));
        await RefusedAsync(SftpError.NoSuchFile, () => client.GetAttributesAsync(missing, cancellationToken: token));
        Assert.Null(await client.TryGetAttributesAsync(missing, cancellationToken: token));

        List<string> expected = [Line("inner", SftpFileType.Directory), Line("notes.txt", SftpFileType.File)];
        string second = SftpPath.Combine(folder, "second name");
        bool hasHardLinks = client.Extensions.HasFlag(SftpExtensions.HardLink);
        if (hasHardLinks)
        {
            await client.CreateHardLinkAsync(second, file, token);
            expected.Add(Line("second name", SftpFileType.File));
        }
        else
        {
            await RefusedAsync(SftpError.OperationUnsupported, () => client.CreateHardLinkAsync(second, file, token));
        }

        if (KeepsLinks)
        {
            string link = SftpPath.Combine(folder, "link");
            await client.CreateSymbolicLinkAsync(link, "notes.txt", token);
            expected.Add(Line("link", SftpFileType.SymbolicLink));
            Assert.Equal("notes.txt", await client.ReadSymbolicLinkAsync(link, token));
            Assert.Equal(5L, (await client.GetAttributesAsync(link, followLinks: true, token)).Length);
            SftpAttributes own = await client.GetAttributesAsync(link, followLinks: false, token);
            Assert.Equal(Shown(SftpFileType.SymbolicLink), own.Type);
            await RefusedAsync(SftpError.FileAlreadyExists, () => client.CreateSymbolicLinkAsync(link, "inner", token));
        }

        expected.Sort(StringComparer.Ordinal);
        Assert.Equal(expected, await LinesAsync(client, folder, token));
        string real = await client.GetRealPathAsync(folder, token);
        Assert.StartsWith("/", real, StringComparison.Ordinal);
        Assert.Equal(expected, await LinesAsync(client, real, token));

        await client.SetTimesAsync(file, Time, Time, cancellationToken: token);
        await AssertTimeAsync(client, file, token);
        if (KeepsPermissions)
        {
            Assert.Equal(Mode("700"), await BitsAsync(client, folder, token));
            await client.SetPermissionsAsync(file, Mode("640"), cancellationToken: token);
            Assert.Equal(Mode("640"), await BitsAsync(client, file, token));
        }

        // It is not empty.
        await Assert.ThrowsAsync<SftpException>(() => client.DeleteDirectoryAsync(folder, token));
        Assert.True(await client.DeleteDirectoryAsync(inner, token));
        Assert.False(await client.DeleteDirectoryAsync(inner, token));
        Assert.True(await client.DeleteFileAsync(file, token));
        Assert.False(await client.DeleteFileAsync(file, token));
        if (hasHardLinks)
        {
            Assert.Equal("hello", await ReadTextAsync(client, second, token));
        }
    }

    private async Task AppendAsync(SftpClient client, CancellationToken token)
    {
        byte[] first = Bytes(100);
        byte[] second = Bytes(40_000);
        byte[] both = [.. first, .. second];
        await WriteAsync(client, At("log"), FileMode.Append, first, token);
        await WriteAsync(client, At("log"), FileMode.Append, second, token);
        Assert.Equal(both, await ReadAsync(client, At("log"), token));
    }

    private async Task UploadAsync(SftpClient client, CancellationToken token)
    {
        string source = Save("notes", Bytes(300_001));
        var options = new SftpTransferOptions { PreserveTimes = true };
        SftpTransferResult result = await client.UploadFileAsync(source, At("notes"), options, cancellationToken: token);
        Assert.Equal(new SftpTransferResult { Length = 300_001 }, result);
        await AssertTimeAsync(client, At("notes"), token);
        Assert.Equal(Bytes(300_001), await ReadAsync(client, At("notes"), token));
    }

    private async Task CutAsync(SftpClient client, ManualClock clock, CancellationToken token)
    {
        string source = Save("big", CutContent.Value);
        using var cut = CancellationTokenSource.CreateLinkedTokenSource(token);
        var progress = new CutProgress(clock, cut);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            client.UploadFileAsync(source, At("big"), Resuming(), progress, cut.Token)
        );

        // The partial file was closed before this question, so nothing of the upload is under way any more.
        List<SftpEntry> entries = await ListAsync(client, remote, token);
        Assert.DoesNotContain(entries, static entry => entry.Name == "big");
        SftpEntry partial = Assert.Single(entries, static entry => IsTemporary(entry.Name));
        _kept = partial.Attributes.Length ?? 0;
        Assert.InRange(_kept, CutAt, CutLength);
    }

    private async Task ResumeAsync(SftpClient client, CancellationToken token)
    {
        SftpTransferResult result = await client.UploadFileAsync(Here("big"), At("big"), Resuming(), cancellationToken: token);
        Assert.InRange(result.ResumedFrom, _kept - Rewind, _kept);
        Assert.Equal(new SftpTransferResult { Length = CutLength, ResumedFrom = result.ResumedFrom }, result);
        await AssertTimeAsync(client, At("big"), token);
        Assert.Equal(CutContent.Value, await ReadAsync(client, At("big"), token));
        await AssertNothingTemporaryAsync(client, token);
    }

    private async Task CopyAsync(SftpClient client, CancellationToken token)
    {
        SftpTransferResult copied = await client.CopyFileAsync(At("notes"), At("copy"), cancellationToken: token);
        Assert.Equal(new SftpTransferResult { Length = 300_001 }, copied);
        Assert.Equal(Bytes(300_001), await ReadAsync(client, At("copy"), token));

        // To copy-data a length of 0 means up to the end, so an empty file is a case of its own.
        await WriteAsync(client, At("nothing"), FileMode.CreateNew, [], token);
        await RefusedAsync(
            SftpError.FileAlreadyExists,
            () => client.CopyFileAsync(At("nothing"), At("copy"), cancellationToken: token)
        );
        Assert.Equal(300_001L, (await client.GetAttributesAsync(At("copy"), cancellationToken: token)).Length);
        copied = await client.CopyFileAsync(At("nothing"), At("copy"), overwrite: true, cancellationToken: token);
        Assert.Equal(new SftpTransferResult(), copied);
        Assert.Empty(await ReadAsync(client, At("copy"), token));
        await AssertNothingTemporaryAsync(client, token);
    }

    private async Task RenameAsync(SftpClient client, CancellationToken token)
    {
        string one = At("one");
        string two = At("two");
        string three = At("three");
        await WriteAsync(client, one, FileMode.CreateNew, "1"u8.ToArray(), token);
        await WriteAsync(client, two, FileMode.CreateNew, "22"u8.ToArray(), token);
        await client.RenameAsync(one, three, cancellationToken: token);
        await RefusedAsync(SftpError.FileAlreadyExists, () => client.RenameAsync(three, two, cancellationToken: token));
        Assert.Equal("1", await ReadTextAsync(client, three, token));
        Assert.Equal("22", await ReadTextAsync(client, two, token));

        await client.RenameAsync(three, two, overwrite: true, token);
        Assert.Equal("1", await ReadTextAsync(client, two, token));
        await RefusedAsync(SftpError.NoSuchFile, () => client.RenameAsync(three, one, cancellationToken: token));
        await AssertNothingTemporaryAsync(client, token);

        await client.RenameAsync(At("browsed"), At("a folder"), cancellationToken: token);
        Assert.Null(await client.TryGetAttributesAsync(At("browsed"), cancellationToken: token));
        SftpAttributes renamed = await client.GetAttributesAsync(At("a folder"), cancellationToken: token);
        Assert.Equal(Shown(SftpFileType.Directory), renamed.Type);
    }

    // The second time nothing is left to do.
    private async Task UploadTreeAsync(SftpClient client, CancellationToken token)
    {
        PlantTree(Here("tree"));
        AssertMoved(await client.UploadTreeAsync(Here("tree"), At("tree"), Keeping(), cancellationToken: token));
        AssertUnchanged(await client.UploadTreeAsync(Here("tree"), At("tree"), Keeping(resume: true), cancellationToken: token));
    }

    private async Task DownloadTreeAsync(SftpClient client, CancellationToken token)
    {
        AssertMoved(await client.DownloadTreeAsync(At("tree"), Here("back"), Keeping(), cancellationToken: token));
        Assert.Equal(Describe(Here("tree")), Describe(Here("back")));
        AssertUnchanged(
            await client.DownloadTreeAsync(At("tree"), Here("back"), Keeping(resume: true), cancellationToken: token)
        );
        Assert.Equal(Describe(Here("tree")), Describe(Here("back")));
    }

    // Where nothing says that a name is a link, it is what it leads to.
    private async Task DownloadLinkedTreeAsync(SftpClient client, CancellationToken token)
    {
        if (!KeepsLinks || !SaysTypes)
        {
            return;
        }

        string link = SftpPath.Combine(At("tree"), "again");
        await client.CreateSymbolicLinkAsync(link, "photos", token);
        SftpTreeResult without = await client.DownloadTreeAsync(At("tree"), Here("without"), cancellationToken: token);
        Assert.Equal(new SftpTransferProblem(link, SftpProblemKind.LinkSkipped), Assert.Single(without.Problems));
        Assert.Equal(TreeFiles.Length, without.FileCount);
        Assert.False(Directory.Exists(Here("without/again")));

        var following = new SftpTransferOptions { FollowLinks = true };
        SftpTreeResult with = await client.DownloadTreeAsync(At("tree"), Here("with"), following, cancellationToken: token);
        Assert.Empty(ProblemsOf(with));
        Assert.Equal(Bytes(4_000), await File.ReadAllBytesAsync(Here("with/again/index"), token));
    }

    private static SftpTransferOptions Resuming() => new() { Resume = true, PreserveTimes = true };

    private SftpTransferOptions Keeping(bool resume = false) =>
        new()
        {
            Resume = resume,
            PreserveTimes = true,
            PreservePermissions = KeepsPermissions,
        };

    private static void AssertMoved(SftpTreeResult result)
    {
        Assert.Empty(ProblemsOf(result));
        long bytes = TreeFiles.Sum(static file => (long)file.Length);
        Assert.Equal((TreeFiles.Length, 0, TreeFolders.Length + 1, bytes), CountsOf(result));
    }

    private static void AssertUnchanged(SftpTreeResult result)
    {
        Assert.Empty(ProblemsOf(result));
        Assert.Equal((0, TreeFiles.Length, TreeFolders.Length + 1, 0L), CountsOf(result));
    }

    private static (int Files, int FilesUnchanged, int Directories, long Bytes) CountsOf(SftpTreeResult result) =>
        (result.FileCount, result.UnchangedFileCount, result.DirectoryCount, result.BytesTransferred);

    private static string[] ProblemsOf(SftpTreeResult result) =>
        [.. result.Problems.Select(static problem => $"{problem.Kind} {problem.Path} {problem.Failure}")];

    private static void PlantTree(string root)
    {
        foreach ((string path, _) in TreeFolders)
        {
            Directory.CreateDirectory(Path.GetFullPath(path, root));
        }

        DateTime time = Time;
        foreach ((string path, int length, string bits) in TreeFiles)
        {
            string file = Path.GetFullPath(path, root);
            File.WriteAllBytes(file, Bytes(length));
            time = time.AddMinutes(1);
            File.SetLastWriteTimeUtc(file, time);
            Restrict(file, bits);
        }

        // Last, because a folder gets another time with each file that goes into it.
        foreach ((string path, string bits) in TreeFolders.Append(("", "755")))
        {
            string folder = Path.GetFullPath(path, root);
            time = time.AddMinutes(1);
            Directory.SetLastWriteTimeUtc(folder, time);
            Restrict(folder, bits);
        }
    }

    private static void Restrict(string path, string bits)
    {
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, Mode(bits));
        }
    }

    // What a local tree holds, a line for each file and folder, the root included: its path, its content, its time and, where the
    // server keeps them, its permissions.
    private string[] Describe(string root)
    {
        var everything = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 };
        var folder = new DirectoryInfo(root);
        return
        [
            .. folder
                .EnumerateFileSystemInfos("*", everything)
                .Append(folder)
                .Select(entry => Describe(root, entry))
                .Order(StringComparer.Ordinal),
        ];
    }

    private string Describe(string root, FileSystemInfo entry)
    {
        string path = Path.GetRelativePath(root, entry.FullName).Replace(Path.DirectorySeparatorChar, '/');
        string content =
            entry is FileInfo ? Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(entry.FullName))) : "folder";
        string bits = KeepsPermissions && !OperatingSystem.IsWindows() ? Convert.ToString((int)entry.UnixFileMode, 8) : "";
        return string.Create(CultureInfo.InvariantCulture, $"{path} {content} {entry.LastWriteTimeUtc:s} {bits}");
    }

    private string At(string name) => SftpPath.Combine(remote, name);

    private string Here(string path) => Path.GetFullPath(path, local);

    private string Save(string name, byte[] content)
    {
        string path = Here(name);
        File.WriteAllBytes(path, content);
        File.SetLastWriteTimeUtc(path, Time);
        return path;
    }

    private SftpFileType Shown(SftpFileType type) => SaysTypes ? type : SftpFileType.Unknown;

    private string Line(string name, SftpFileType type) => $"{name}: {Shown(type)}";

    private static async Task<string[]> LinesAsync(SftpClient client, string folder, CancellationToken token)
    {
        List<SftpEntry> entries = await ListAsync(client, folder, token);
        return [.. entries.Select(static entry => $"{entry.Name}: {entry.Attributes.Type}").Order(StringComparer.Ordinal)];
    }

    private static async Task<List<SftpEntry>> ListAsync(SftpClient client, string folder, CancellationToken token)
    {
        List<SftpEntry> entries = [];
        await foreach (SftpEntry entry in client.EnumerateAsync(folder, token))
        {
            entries.Add(entry);
        }

        return entries;
    }

    // What a transfer or a replacement leaves beside its target when it does not come to its end.
    private static bool IsTemporary(string name) =>
        name.EndsWith(".part", StringComparison.Ordinal) || name.EndsWith(".old", StringComparison.Ordinal);

    private async Task AssertNothingTemporaryAsync(SftpClient client, CancellationToken token) =>
        Assert.DoesNotContain(await ListAsync(client, remote, token), static entry => IsTemporary(entry.Name));

    private static async Task AssertTimeAsync(SftpClient client, string path, CancellationToken token)
    {
        SftpAttributes attributes = await client.GetAttributesAsync(path, cancellationToken: token);
        Assert.Equal(new DateTimeOffset(Time), attributes.LastWriteTime);
    }

    // Without the bits that a folder can have from the one it lies in.
    private static async Task<UnixFileMode?> BitsAsync(SftpClient client, string path, CancellationToken token) =>
        (await client.GetAttributesAsync(path, cancellationToken: token)).Permissions & Mode("777");

    private static async Task RefusedAsync(SftpError reason, Func<Task> call)
    {
        SftpException refused = await Assert.ThrowsAsync<SftpException>(call);
        Assert.Equal(reason, refused.Reason);
    }

    private static async Task WriteAsync(SftpClient client, string path, FileMode mode, byte[] content, CancellationToken token)
    {
        await using SftpFileStream file = await client.OpenFileAsync(path, mode, FileAccess.Write, token);
        await file.WriteAsync(content, token);
    }

    private static async Task<byte[]> ReadAsync(SftpClient client, string path, CancellationToken token)
    {
        using var content = new MemoryStream();
        await client.DownloadFileAsync(path, content, cancellationToken: token);
        return content.ToArray();
    }

    private static async Task<string> ReadTextAsync(SftpClient client, string path, CancellationToken token) =>
        Encoding.UTF8.GetString(await ReadAsync(client, path, token));

    // The same for the same length, and no two pieces of them alike.
    private static byte[] Bytes(int length)
    {
        byte[] bytes = new byte[length];
        new Random(length).NextBytes(bytes);
        return bytes;
    }

    private static UnixFileMode Mode(string octal) => (UnixFileMode)Convert.ToInt32(octal, 8);

    // Moves the clock on to the next report, and cuts the transfer when enough of the file has arrived.
    private sealed class CutProgress(ManualClock clock, CancellationTokenSource cut) : IProgress<SftpProgress>
    {
        public void Report(SftpProgress value)
        {
            clock.Advance(TimeSpan.FromMilliseconds(100));
            if (value.FileBytes >= CutAt)
            {
                cut.Cancel();
            }
        }
    }
}
