using System.Globalization;
using Darkraise.Remote;
using Darkraise.Remote.Sftp;
using Darkraise.Remote.Sftp.Protocol;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Sftp;

// Servers that mean harm. Each has one way to make the download of a tree write somewhere else, wait for good, or take more
// memory or disk than there is.
public sealed class SftpHostileServerTests : IDisposable
{
    // 2^32 - 1.
    private const uint Most = uint.MaxValue;

    // 0100644, and the flags of ATTRS for a size, for permissions and for pairs of names and values.
    private const uint RegularFile = 0x81A4;
    private const uint HasSize = 1;
    private const uint HasPermissions = 4;
    private const uint HasPairs = 0x8000_0000;

    private const string Elsewhere = "/home/user/elsewhere";

    // No file has such a name, and a listing does not hand it on. If one of these or of those below were used all the same, it
    // would still not lead out of the test's own folder: SftpLocalNamesTests has those that would.
    private static readonly string[] NamesOfNothing = ["", ".", "..", "../outside", "a/b", "sub/", "a\0", new string('a', 1_025)];

    // Control characters, and a byte that is no text.
    private static readonly string[] NamesForNobody = ["two\nlines", "\u001B[2J", "a\u007F", "\u0085", "caf\uDCE9"];

    // Names like any other on Unix. To Windows they are a way up, a stream, patterns, names that lose their end, and devices.
    private static readonly string[] NamesForUnix =
    [
        "..\\outside",
        "a\\b",
        "a:stream",
        "a<b",
        "a>b",
        "a\"b",
        "a|b",
        "a?b",
        "a*b",
        "a.",
        "a ",
        "NUL",
        "com1.txt",
        "LPT\u00B9 .log",
    ];

    private static readonly string[] NamesForAll = ["a", "..b"];

    private static readonly Dictionary<string, Func<SftpHostileServerTests, Task>> Attacks = new()
    {
        ["hostile names of files"] = static test => test.NameAsync(SftpFileType.File),
        ["hostile names of directories"] = static test => test.NameAsync(SftpFileType.Directory),
        ["hostile names of links"] = static test => test.NameAsync(SftpFileType.SymbolicLink),
        ["one name for a link, a directory and a file"] = static test =>
            test.RepeatAsync(SftpFileType.SymbolicLink, SftpFileType.Directory, SftpFileType.File),
        ["one name for a directory, a file and a link"] = static test =>
            test.RepeatAsync(SftpFileType.Directory, SftpFileType.File, SftpFileType.SymbolicLink),
        ["one name for a file, a link and a directory"] = static test =>
            test.RepeatAsync(SftpFileType.File, SftpFileType.SymbolicLink, SftpFileType.Directory),
        ["names that are one on some systems"] = static test => test.CollideAsync(),
        ["a listing without end"] = static test =>
            test.ListAsync(
                static number => number.ToString(CultureInfo.InvariantCulture),
                RemoteLimits.Default with
                {
                    MaxDirectoryEntries = 1_000,
                },
                nameof(RemoteLimits.MaxDirectoryEntries)
            ),
        ["a listing without end and without a usable name"] = static test =>
            test.ListAsync(
                static _ => "..",
                RemoteLimits.Default with
                {
                    MaxDirectoryEntries = 1_000,
                },
                nameof(RemoteLimits.MaxDirectoryEntries)
            ),
        ["a listing of long names without end"] = static test =>
            test.ListAsync(
                static number => number.ToString(CultureInfo.InvariantCulture).PadLeft(1_000, '0'),
                RemoteLimits.Default with
                {
                    MaxDirectoryBytes = 1_000_000,
                },
                nameof(RemoteLimits.MaxDirectoryBytes)
            ),
        ["sizes of 2^64 - 1 and 2^63 - 1"] = static test => test.ExaggerateAsync(),
        ["a message of 2^32 - 1 bytes"] = static test => test.BreakAsync(SftpMessageType.Stat, SayMost),
        ["2^32 - 1 pairs of attributes"] = static test =>
            test.BreakAsync(SftpMessageType.Stat, static request => Say(request, SftpMessageType.Attributes, HasPairs, Most)),
        ["2^32 - 1 names"] = static test =>
            test.BreakAsync(SftpMessageType.ReadDir, static request => Say(request, SftpMessageType.Name, Most, 0, 0, 0)),
        ["a name of 2^32 - 1 bytes"] = static test =>
            test.BreakAsync(SftpMessageType.ReadDir, static request => Say(request, SftpMessageType.Name, 1, Most, 0, 0)),
        ["2^32 - 1 bytes of a file"] = static test =>
            test.BreakAsync(SftpMessageType.Read, static request => Say(request, SftpMessageType.Data, Most, 0)),
        ["a reason of 2^32 - 1 bytes"] = static test =>
            test.BreakAsync(
                SftpMessageType.Open,
                static request => Say(request, SftpMessageType.Status, (uint)SftpError.Failure, Most, 0)
            ),
        ["a handle of 2^32 - 1 bytes"] = static test =>
            test.BreakAsync(SftpMessageType.OpenDir, static request => Say(request, SftpMessageType.Handle, Most, 0)),
        ["a handle of 257 bytes for a directory"] = static test =>
            test.BreakAsync(SftpMessageType.OpenDir, static request => SayHandle(request, 257)),
        ["a handle of 257 bytes for a file"] = static test =>
            test.BreakAsync(SftpMessageType.Open, static request => SayHandle(request, 257)),
        ["a handle of 100,000 bytes for a directory"] = static test =>
            test.BreakAsync(SftpMessageType.OpenDir, static request => SayHandle(request, 100_000)),
        ["a handle of 100,000 bytes for a file"] = static test =>
            test.BreakAsync(SftpMessageType.Open, static request => SayHandle(request, 100_000)),
        ["attributes twice"] = static test => test.BreakAsync(SftpMessageType.Stat, SayTwice),
        ["names twice"] = static test => test.BreakAsync(SftpMessageType.ReadDir, SayTwice),
        ["the bytes of a file twice"] = static test => test.BreakAsync(SftpMessageType.Read, SayTwice),
        ["an answer to a request that has had one"] = static test => test.AnswerAgainAsync(),
        ["an answer to a request that nobody made"] = static test =>
            test.BreakAsync(
                SftpMessageType.OpenDir,
                static request => new SftpPeerAnswer(SftpPeerMessages.Status(request.Id + 1_000, SftpError.None))
            ),
        ["answers in reverse"] = static test => test.ReverseAsync(),
    };

    private readonly SftpTreeFolderForTests _folder = new();
    private readonly SftpPeerFiles _files = new();

    public static TheoryData<string> AttackNames => [.. Attacks.Keys];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // The target and what is in it.
    private string[] Arrived => [.. _folder.Paths.Where(IsOfTree)];

    public void Dispose() => _folder.Dispose();

    [Theory(Timeout = 30_000)]
    [MemberData(nameof(AttackNames))]
    public async Task Whatever_a_server_does_nothing_comes_to_be_outside_the_folder(string attack)
    {
        _folder.Write("beside", "mine"u8);

        await Attacks[attack](this);

        string[] outside = [.. _folder.Paths.Where(static path => !IsOfTree(path))];
        Assert.Equal(["beside"], outside);
        Assert.Equal("mine", _folder.Read("beside"));
        Assert.Empty(_folder.Partials);
    }

    private static bool IsOfTree(string path) => path == "tree" || path.StartsWith("tree/", StringComparison.Ordinal);

    // The length of a message and its type, behind which nothing more need come.
    private static SftpPeerAnswer SayMost(SftpPeerRequest request)
    {
        byte[] start = [0xFF, 0xFF, 0xFF, 0xFF, (byte)SftpMessageType.Attributes];
        return new SftpPeerAnswer(start);
    }

    // An answer that is nothing but numbers.
    private static SftpPeerAnswer Say(SftpPeerRequest request, SftpMessageType type, params ReadOnlySpan<uint> numbers)
    {
        using var body = new WireBuffer();
        foreach (uint number in numbers)
        {
            body.WriteUInt32(number);
        }

        return new SftpPeerAnswer(SftpPeerMessages.Message(type, request.Id, body.Span));
    }

    private static SftpPeerAnswer SayHandle(SftpPeerRequest request, int length) =>
        new(SftpPeerMessages.Handle(request.Id, new byte[length]));

    private static SftpPeerAnswer SayTwice(SftpPeerRequest request)
    {
        byte[] answer = request.Serve();
        return new SftpPeerAnswer(answer, answer);
    }

    private Task<SftpTreeResult> DownloadAsync(SftpPair pair, SftpTransferOptions? options = null) =>
        pair.Client.DownloadTreeAsync("tree", _folder.Tree, options, cancellationToken: Token);

    // Something of this type under the path. A directory has a file `inner` in it, and a link leads to one that has.
    private void Add(string path, SftpFileType type)
    {
        switch (type)
        {
            case SftpFileType.File:
                _files.AddFiles(path);
                break;
            case SftpFileType.Directory:
                _files.AddFiles($"{path}/inner");
                break;
            default:
                _files.AddFiles($"{Elsewhere}/inner");
                _files.AddLink(path, Elsewhere);
                break;
        }
    }

    // On two levels, and with the whole path of a file beside the tree among them, which has slashes on one system and
    // backslashes on the other. What has a name for this system arrives all the same.
    private async Task NameAsync(SftpFileType type)
    {
        bool isWindows = OperatingSystem.IsWindows();
        string outside = _folder.PathOf("outside");
        string[] unlisted = [.. NamesOfNothing, outside.Replace('\\', '/')];
        string[] refused = isWindows ? [.. NamesForNobody, .. NamesForUnix, outside] : NamesForNobody;
        string[] accepted = isWindows ? NamesForAll : [.. NamesForAll, .. NamesForUnix];
        string[] directories = ["tree", "tree/sub"];
        foreach (string directory in directories)
        {
            foreach (string name in refused.Concat(accepted))
            {
                Add($"{directory}/{name}", type);
            }
        }

        // The names that no file has come in front of the others.
        var listed = new HashSet<string>(StringComparer.Ordinal);
        var options = new SftpServerPeerOptions
        {
            Script = request =>
                request.Type == SftpMessageType.ReadDir && listed.Add(request.Path!) ? request.Names(unlisted) : null,
        };
        await using SftpPair pair = await SftpPair.OpenAsync(_files, options);
        SftpTreeResult result = await DownloadAsync(pair, new SftpTransferOptions { FollowLinks = true });

        IEnumerable<string> lines = directories.SelectMany(directory =>
            refused.Select(name => $"NameRefused {directory}/{name}")
        );
        string[] expected = [.. lines.Order(StringComparer.Ordinal)];
        Assert.Equal(expected, result.Lines()[1..]);

        IEnumerable<string> paths = directories.SelectMany(directory => accepted.Select(name => $"{directory}/{name}"));
        if (type != SftpFileType.File)
        {
            paths = paths.SelectMany(static path => new[] { path, $"{path}/inner" });
        }

        expected = [.. paths.Concat(directories).Order(StringComparer.Ordinal)];
        Assert.Equal(expected, Arrived);
        await pair.SettleAsync();
    }

    // One name as three things. The first of them counts, so nothing is written through a link, or over something that an earlier
    // entry has brought.
    private async Task RepeatAsync(params SftpFileType[] types)
    {
        Add("tree/x", types[0]);
        SftpPeerName[] names =
        [
            .. types.Select(static type => new SftpPeerName(
                "x",
                new SftpAttributes { Type = type, Permissions = SftpTreeFace.Mode("755") }
            )),
        ];
        bool isListed = false;
        var options = new SftpServerPeerOptions
        {
            Script = request =>
            {
                if (request is not { Type: SftpMessageType.ReadDir, Path: "tree" })
                {
                    return null;
                }

                if (isListed)
                {
                    return request.Refuse(SftpError.EndOfFile);
                }

                isListed = true;
                return new SftpPeerAnswer(SftpPeerMessages.Names(request.Id, names));
            },
        };
        await using SftpPair pair = await SftpPair.OpenAsync(_files, options);
        SftpTreeResult result = await DownloadAsync(pair);

        const string Collision = "NameCollision tree/x";
        string[] lines = types[0] switch
        {
            SftpFileType.File => ["1 files, 0 unchanged, 1 directories, 1 bytes, 2 problems", Collision, Collision],
            SftpFileType.Directory => ["1 files, 0 unchanged, 2 directories, 1 bytes, 2 problems", Collision, Collision],
            _ => ["0 files, 0 unchanged, 1 directories, 0 bytes, 3 problems", "LinkSkipped tree/x", Collision, Collision],
        };
        Assert.Equal(lines, result.Lines());
        string[] arrived = types[0] switch
        {
            SftpFileType.File => ["tree", "tree/x"],
            SftpFileType.Directory => ["tree", "tree/x", "tree/x/inner"],
            _ => ["tree"],
        };
        Assert.Equal(arrived, Arrived);
        await pair.SettleAsync();
    }

    // Windows and macOS do not tell the first two apart, and macOS not the other two either. The later one of them would replace
    // what the earlier one has brought.
    private async Task CollideAsync()
    {
        _files.AddFile("tree/x", "1"u8);
        _files.AddFile("tree/X", "22"u8);
        _files.AddFile("tree/caf\u00E9", "1"u8);
        _files.AddFile("tree/cafe\u0301", "22"u8);
        await using SftpPair pair = await SftpPair.OpenAsync(_files);
        SftpTreeResult result = await DownloadAsync(pair);
        string[] expected = ["4 files, 0 unchanged, 1 directories, 6 bytes, 0 problems"];
        if (OperatingSystem.IsWindows())
        {
            expected = ["3 files, 0 unchanged, 1 directories, 4 bytes, 1 problems", "NameCollision tree/X"];
        }
        else if (OperatingSystem.IsMacOS())
        {
            expected =
            [
                "2 files, 0 unchanged, 1 directories, 2 bytes, 2 problems",
                "NameCollision tree/X",
                "NameCollision tree/cafe\u0301",
            ];
        }

        Assert.Equal(expected, result.Lines());
        Assert.Equal("1", _folder.Read("tree/x"));
        Assert.Equal("1", _folder.Read("tree/caf\u00E9"));
    }

    // Every answer brings a hundred names more. That ends the call before it has made anything here, and the client goes on.
    private async Task ListAsync(Func<int, string> name, RemoteLimits limits, string limit)
    {
        _files.AddDirectory("tree");
        int count = 0;
        var options = new SftpServerPeerOptions
        {
            Script = request =>
                request.Type == SftpMessageType.ReadDir
                    ? request.Names([.. Enumerable.Range(0, 100).Select(_ => name(count++))])
                    : null,
        };
        await using SftpPair pair = await SftpPair.OpenAsync(_files, options, SftpFace.Settings(limits: limits));
        RemoteProtocolException passed = await Assert.ThrowsAsync<RemoteProtocolException>(() => DownloadAsync(pair));
        Assert.Equal(limit, passed.Limit);
        Assert.Empty(Arrived);
        await pair.SettleAsync();
    }

    // The first is more than a length can be. It says nothing, so the file is read to its end. The second is a length, and the
    // file ends long before it.
    private async Task ExaggerateAsync()
    {
        const ulong TooMuch = ulong.MaxValue;
        const ulong Longest = long.MaxValue;
        _files.AddFile("tree/a", "whole"u8);
        _files.AddFile("tree/b", "cut"u8);
        bool isListed = false;
        var options = new SftpServerPeerOptions
        {
            Script = request =>
            {
                if (request.Type == SftpMessageType.FStat)
                {
                    using var attributes = new WireBuffer();
                    WriteAttributes(attributes, request.Path == "tree/a" ? TooMuch : Longest);
                    return new SftpPeerAnswer(SftpPeerMessages.Message(SftpMessageType.Attributes, request.Id, attributes.Span));
                }

                if (request.Type != SftpMessageType.ReadDir)
                {
                    return null;
                }

                if (isListed)
                {
                    return request.Refuse(SftpError.EndOfFile);
                }

                isListed = true;
                using var names = new WireBuffer();
                names.WriteUInt32(2);
                WriteName(names, "a", TooMuch);
                WriteName(names, "b", Longest);
                return new SftpPeerAnswer(SftpPeerMessages.Message(SftpMessageType.Name, request.Id, names.Span));
            },
        };
        await using SftpPair pair = await SftpPair.OpenAsync(_files, options);
        SftpTreeResult result = await DownloadAsync(pair);
        Assert.Equal(["1 files, 0 unchanged, 1 directories, 5 bytes, 1 problems", "Failed tree/b (EndOfFile)"], result.Lines());
        Assert.Equal(["tree", "tree/a"], Arrived);
        Assert.Equal("whole", _folder.Read("tree/a"));
        await pair.SettleAsync();

        static void WriteName(WireBuffer into, string name, ulong size)
        {
            into.WriteText(name);
            into.WriteText("");
            WriteAttributes(into, size);
        }

        static void WriteAttributes(WireBuffer into, ulong size)
        {
            into.WriteUInt32(HasSize | HasPermissions);
            into.WriteUInt64(size);
            into.WriteUInt32(RegularFile);
        }
    }

    // The answer to the first question comes once more when the client has asked the next one.
    private Task AnswerAgainAsync()
    {
        byte[] before = [];
        return BreakAsync(request =>
        {
            byte[] answer = request.Serve();
            if (request.Type == SftpMessageType.OpenDir)
            {
                return new SftpPeerAnswer(before, answer);
            }

            before = answer;
            return new SftpPeerAnswer(answer);
        });
    }

    // Requests of this type get an answer that no client can go on behind.
    private Task BreakAsync(SftpMessageType type, Func<SftpPeerRequest, SftpPeerAnswer> answer) =>
        BreakAsync(request => request.Type == type ? answer(request) : null);

    private async Task BreakAsync(Func<SftpPeerRequest, SftpPeerAnswer?> script)
    {
        _files.AddFiles("tree/a", "tree/sub/b");
        await using SftpPair pair = await SftpPair.OpenAsync(_files, new SftpServerPeerOptions { Script = script });
        await Assert.ThrowsAsync<RemoteProtocolException>(() => DownloadAsync(pair));
        await Assert.ThrowsAsync<RemoteProtocolException>(() => pair.Client.Completion);
    }

    // No attack: the draft lets a server answer in any order, and most of the answers do come before an earlier one here.
    private async Task ReverseAsync()
    {
        _files.AddPattern("tree/large", 1_000_001);
        for (int i = 0; i < 20; i++)
        {
            _files.AddFiles(string.Create(CultureInfo.InvariantCulture, $"tree/{i % 4}/{i}"));
        }

        var options = new SftpServerPeerOptions { Habits = SftpServerHabits.AnswersOvertake };
        await using SftpPair pair = await SftpPair.OpenAsync(_files, options);
        SftpTreeResult result = await DownloadAsync(pair);
        Assert.Equal(["21 files, 0 unchanged, 5 directories, 1000021 bytes, 0 problems"], result.Lines());
        Assert.Equal(_files.ContentsOf("tree"), _folder.ContentsOf("tree"));
        await pair.SettleAsync();
    }
}
