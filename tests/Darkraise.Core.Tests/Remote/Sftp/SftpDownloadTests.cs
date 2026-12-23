using System.Text;
using System.Text.RegularExpressions;
using Darkraise.Remote;
using Darkraise.Remote.Sftp;
using Darkraise.Remote.Sftp.Protocol;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Connections;

namespace Darkraise.Tests.Remote.Sftp;

// Downloads of one file into a file of this machine or into a stream. What is left behind where one does not come to its end is
// looked at after every single request.
internal sealed class SftpDownloadTests
{
    private const int Piece = SftpTransferFace.Piece;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory(Timeout = 30_000)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(Piece - 1)]
    [InlineData(Piece)]
    [InlineData(Piece + 1)]
    [InlineData((3 * Piece) + 17)]
    public async Task A_download_has_every_byte_and_leaves_nothing_beside_it(int length)
    {
        using var folder = new SftpTransferFolder();
        var files = new SftpPeerFiles();
        files.AddPattern("file", length);
        await using SftpPair pair = await SftpPair.OpenAsync(files);
        SftpTransferResult result = await pair.Client.DownloadFileAsync("file", folder.At("here"), cancellationToken: Token);
        Assert.Equal(new SftpTransferResult { Length = length }, result);
        Assert.Equal(SftpTransferFace.Pattern(length), folder.Read("here"));
        Assert.Equal(["here"], folder.Names);
        await pair.SettleAsync();
    }

    // The STAT tells a directory and a pipe before the server opens one, and the second FSTAT whether the file has changed.
    [Fact(Timeout = 30_000)]
    public async Task A_download_asks_what_it_opens_and_looks_again_behind_the_last_byte()
    {
        using var folder = new SftpTransferFolder();
        var files = new SftpPeerFiles();
        files.AddFile("file", "new"u8);
        await using SftpPair pair = await SftpPair.OpenAsync(files);
        await pair.Client.DownloadFileAsync("file", folder.At("file"), cancellationToken: Token);
        await pair.SettleAsync();
        Assert.Equal(
            ["Stat file", "Open file", "FStat file", "Read file", "Read file", "FStat file", "Close file"],
            pair.Story()
        );
        Assert.Equal(SftpOpenFlags.Read, Assert.Single(pair.Sent(SftpMessageType.Open)).Flags);
    }

    // Short answers, answers of any length and answers out of their order.
    [Theory(Timeout = 30_000)]
    [InlineData((9 * Piece) + 1, SftpServerHabits.ShortAnswers, false)]
    [InlineData((9 * Piece) + 1, SftpServerHabits.AnswersOvertake, false)]
    [InlineData((9 * Piece) + 1, SftpServerHabits.NoPermissions, false)]
    [InlineData(300_000, SftpServerHabits.None, true)]
    public async Task A_download_is_whole_whatever_the_server_answers_with(int length, SftpServerHabits habits, bool isCut)
    {
        using var folder = new SftpTransferFolder();
        var files = new SftpPeerFiles();
        files.AddPattern("file", length);
        var random = new Random(5);
        var options = new SftpServerPeerOptions
        {
            Habits = habits,
            Script = request => isCut && request.Type == SftpMessageType.Read ? PipelineRig.Cut(request, random) : null,
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        SftpTransferResult result = await pair.Client.DownloadFileAsync("file", folder.At("file"), cancellationToken: Token);
        Assert.Equal(new SftpTransferResult { Length = length }, result);
        Assert.True(SftpPeerFiles.IsPattern(0, folder.Read("file")), "A byte is in the wrong place.");
    }

    [Fact(Timeout = 30_000)]
    public async Task The_old_file_is_there_until_the_new_one_is_whole()
    {
        using var folder = new SftpTransferFolder();
        folder.Write("file", "old"u8);
        var files = new SftpPeerFiles();
        files.AddFile("file", "new"u8);
        List<string> seen = [];
        var options = new SftpServerPeerOptions
        {
            Script = request =>
            {
                if (request.Type == SftpMessageType.Read)
                {
                    seen.Add($"{folder.ReadText("file")}, {SftpTransferFace.Mask(string.Join(' ', folder.Names))}");
                }

                return null;
            },
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        await pair.Client.DownloadFileAsync("file", folder.At("file"), cancellationToken: Token);
        Assert.Equal(["old, file file.*.part", "old, file file.*.part"], seen);
        Assert.Equal("new", folder.ReadText("file"));
        Assert.Equal(["file"], folder.Names);
    }

    [Fact(Timeout = 30_000)]
    public async Task With_Overwrite_off_a_file_that_is_there_stays_and_nothing_is_asked()
    {
        using var folder = new SftpTransferFolder();
        folder.Write("file", "old"u8);
        var files = new SftpPeerFiles();
        files.AddFile("file", "new"u8);
        await using SftpPair pair = await SftpPair.OpenAsync(files);
        SftpException refused = await Assert.ThrowsAsync<SftpException>(() =>
            pair.Client.DownloadFileAsync("file", folder.At("file"), SftpTransferFace.Careful, cancellationToken: Token)
        );
        Assert.EndsWith("\" already exists.", refused.Message, StringComparison.Ordinal);
        Assert.Equal((SftpError.FileAlreadyExists, folder.At("file")), (refused.Reason, refused.Path));
        Assert.Equal("old", folder.ReadText("file"));
        Assert.Empty(pair.Asked);
    }

    // The rename at the end would be refused, when every byte has come.
    [Fact(Timeout = 30_000)]
    public async Task A_read_only_file_that_Windows_does_not_replace_is_refused_before_anything_is_asked()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Elsewhere the folder decides what may be replaced.");
        using var folder = new SftpTransferFolder();
        folder.Write("file", "old"u8);
        var files = new SftpPeerFiles();
        files.AddFile("file", "new"u8);
        await using SftpPair pair = await SftpPair.OpenAsync(files);
        File.SetAttributes(folder.At("file"), FileAttributes.ReadOnly);
        try
        {
            UnauthorizedAccessException refused = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                pair.Client.DownloadFileAsync("file", folder.At("file"), cancellationToken: Token)
            );
            Assert.Contains(" is read-only, ", refused.Message, StringComparison.Ordinal);
        }
        finally
        {
            File.SetAttributes(folder.At("file"), FileAttributes.Normal);
        }

        Assert.Equal("old", folder.ReadText("file"));
        Assert.Equal(["file"], folder.Names);
        Assert.Empty(pair.Asked);
    }

    // The unfinished file has a name of its own, and that must not pass where the file's name does not: else the refusal comes
    // with the rename, behind the last byte.
    [Fact(Timeout = 30_000)]
    public async Task A_name_that_is_too_long_for_the_disk_is_refused_before_the_first_byte()
    {
        using var folder = new SftpTransferFolder();
        var files = new SftpPeerFiles();
        files.AddFile("file", "new"u8);
        await using SftpPair pair = await SftpPair.OpenAsync(files);
        await Assert.ThrowsAnyAsync<IOException>(() =>
            pair.Client.DownloadFileAsync("file", folder.At(new string('a', 256)), cancellationToken: Token)
        );
        Assert.Empty(folder.Names);
        Assert.Empty(pair.Sent(SftpMessageType.Read));
    }

    // The name was free when the call began. By the time it no longer is, every byte has arrived, so they are kept and the message
    // says where.
    [Fact(Timeout = 30_000)]
    public async Task With_Overwrite_off_a_file_that_appears_meanwhile_stays()
    {
        using var folder = new SftpTransferFolder();
        var files = new SftpPeerFiles();
        files.AddFile("file", "new"u8);
        var options = new SftpServerPeerOptions
        {
            Script = request =>
            {
                if (request.Type == SftpMessageType.Read)
                {
                    folder.Write("file", "other"u8);
                }

                return null;
            },
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        IOException refused = await Assert.ThrowsAsync<IOException>(() =>
            pair.Client.DownloadFileAsync("file", folder.At("file"), SftpTransferFace.Careful, cancellationToken: Token)
        );
        Assert.Equal("other", folder.ReadText("file"));
        ExpectKept(folder, refused);
    }

    // The same on every system: something that a file cannot replace has taken the name.
    [Fact(Timeout = 30_000)]
    public async Task A_name_that_cannot_be_had_in_the_end_costs_nobody_the_download()
    {
        using var folder = new SftpTransferFolder();
        var files = new SftpPeerFiles();
        files.AddFile("file", "new"u8);
        var options = new SftpServerPeerOptions
        {
            Script = request =>
            {
                if (request.Type == SftpMessageType.Read)
                {
                    Directory.CreateDirectory(folder.At("file"));
                }

                return null;
            },
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        Exception? refused = await Record.ExceptionAsync(() =>
            pair.Client.DownloadFileAsync("file", folder.At("file"), cancellationToken: Token)
        );
        Assert.True(refused is IOException or UnauthorizedAccessException, $"It is {refused}.");
        ExpectKept(folder, refused!);
    }

    [Fact(Timeout = 30_000)]
    public async Task A_target_that_another_program_has_open_is_named_with_what_was_kept()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows keeps a file from being replaced while it is open.");
        using var folder = new SftpTransferFolder();
        folder.Write("file", "old"u8);
        var files = new SftpPeerFiles();
        files.AddFile("file", "new"u8);
        await using SftpPair pair = await SftpPair.OpenAsync(files);
        using (File.Open(folder.At("file"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Exception? refused = await Record.ExceptionAsync(() =>
                pair.Client.DownloadFileAsync("file", folder.At("file"), cancellationToken: Token)
            );
            Assert.True(refused is IOException or UnauthorizedAccessException, $"It is {refused}.");
            ExpectKept(folder, refused!);
        }

        Assert.Equal("old", folder.ReadText("file"));
    }

    // Somebody clears the folder while the file is written there. Nothing is left then, and nothing says that something is.
    [Fact(Timeout = 30_000)]
    public async Task A_download_whose_unfinished_file_is_deleted_does_not_name_it_as_kept()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows keeps a file from being deleted while it is open.");
        using var folder = new SftpTransferFolder();
        folder.Write("file", "old"u8);
        var files = new SftpPeerFiles();
        files.AddFile("file", "new"u8);
        var options = new SftpServerPeerOptions
        {
            Script = request =>
            {
                if (request.Type == SftpMessageType.Read && folder.Partial is { } partial)
                {
                    File.Delete(folder.At(partial));
                }

                return null;
            },
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        FileNotFoundException gone = await Assert.ThrowsAsync<FileNotFoundException>(() =>
            pair.Client.DownloadFileAsync("file", folder.At("file"), cancellationToken: Token)
        );
        Assert.DoesNotContain("is kept", gone.Message, StringComparison.Ordinal);
        Assert.Equal("old", folder.ReadText("file"));
        Assert.Equal(["file"], folder.Names);
    }

    [Theory(Timeout = 30_000)]
    [InlineData("folder")]
    [InlineData("folder/")]
    [InlineData("missing/")]
    public async Task A_folder_is_no_path_for_a_file(string name)
    {
        using var folder = new SftpTransferFolder();
        Directory.CreateDirectory(folder.At("folder"));
        var files = new SftpPeerFiles();
        files.AddFile("file", "new"u8);
        await using SftpPair pair = await SftpPair.OpenAsync(files);
        IOException refused = await Assert.ThrowsAsync<IOException>(() =>
            pair.Client.DownloadFileAsync("file", folder.At(name), cancellationToken: Token)
        );
        Assert.Contains("is a directory", refused.Message, StringComparison.Ordinal);
        Assert.Empty(pair.Asked);
        Assert.Equal(["folder"], folder.Names);
    }

    [Fact(Timeout = 30_000)]
    public async Task A_folder_that_is_missing_is_not_made()
    {
        using var folder = new SftpTransferFolder();
        var files = new SftpPeerFiles();
        files.AddFile("file", "new"u8);
        await using SftpPair pair = await SftpPair.OpenAsync(files);
        await Assert.ThrowsAsync<DirectoryNotFoundException>(() =>
            pair.Client.DownloadFileAsync("file", folder.At("missing/file"), cancellationToken: Token)
        );
        Assert.Empty(folder.Names);
        await pair.SettleAsync();
    }

    // On Windows NUL lies in no folder, so an unfinished file would come to stand in the current one.
    [Fact(Timeout = 30_000)]
    public async Task Nothing_among_the_devices_is_replaced()
    {
        string device = OperatingSystem.IsWindows() ? "NUL" : "/dev/darkraise-sftp-test";
        var files = new SftpPeerFiles();
        files.AddFile("file", "new"u8);
        await using SftpPair pair = await SftpPair.OpenAsync(files);
        IOException refused = await Assert.ThrowsAsync<IOException>(() =>
            pair.Client.DownloadFileAsync("file", device, cancellationToken: Token)
        );
        Assert.Contains("would replace a device", refused.Message, StringComparison.Ordinal);
        Assert.Empty(pair.Asked);
    }

    // OpenSSH opens a directory without a complaint, and a pipe would hold up the whole client.
    [Theory(Timeout = 30_000)]
    [InlineData(SftpFileType.Directory, "\"file\" is a directory.")]
    [InlineData(SftpFileType.Other, "\"file\" is no regular file.")]
    public async Task What_is_no_regular_file_is_refused_before_it_is_opened(SftpFileType type, string message)
    {
        using var folder = new SftpTransferFolder();
        var options = new SftpServerPeerOptions
        {
            Script = request => request.Type == SftpMessageType.Stat ? request.Show(new SftpAttributes { Type = type }) : null,
        };
        await using SftpPair pair = await SftpPair.OpenAsync(new SftpPeerFiles(), options);
        SftpException refused = await Assert.ThrowsAsync<SftpException>(() =>
            pair.Client.DownloadFileAsync("file", folder.At("file"), cancellationToken: Token)
        );
        Assert.Equal((SftpError.Failure, "file", message), (refused.Reason, refused.Path, refused.Message));
        Assert.Equal(["Stat file"], pair.Asked);
        Assert.Empty(folder.Names);
    }

    [Fact(Timeout = 30_000)]
    public async Task A_directory_that_has_taken_the_name_by_the_time_it_is_opened_is_refused()
    {
        using var folder = new SftpTransferFolder();
        var files = new SftpPeerFiles();
        files.AddFile("file", "new"u8);
        var options = new SftpServerPeerOptions
        {
            Script = request =>
            {
                if (request.Type == SftpMessageType.Open)
                {
                    files.Remove("file");
                    files.AddDirectory("file");
                }

                return null;
            },
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        SftpException refused = await Assert.ThrowsAsync<SftpException>(() =>
            pair.Client.DownloadFileAsync("file", folder.At("file"), cancellationToken: Token)
        );
        Assert.Equal("\"file\" is a directory.", refused.Message);
        await pair.SettleAsync();
        Assert.Equal(["Stat file", "Open file", "FStat file", "Close file"], pair.Story());
        Assert.Empty(folder.Names);
    }

    // As the files of /proc, whose content is made while it is read.
    [Fact(Timeout = 30_000)]
    public async Task A_file_that_says_it_has_no_length_is_read_to_its_end()
    {
        using var folder = new SftpTransferFolder();
        var files = new SftpPeerFiles();
        files.AddPattern("file", Piece + 1);
        var options = new SftpServerPeerOptions
        {
            Script = request =>
                request.Type is SftpMessageType.Stat or SftpMessageType.FStat
                    ? request.Show(files.Find("file")! with { Length = 0 })
                    : null,
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        SftpTransferResult result = await pair.Client.DownloadFileAsync("file", folder.At("file"), cancellationToken: Token);
        Assert.Equal(new SftpTransferResult { Length = Piece + 1 }, result);
        Assert.Equal(SftpTransferFace.Pattern(Piece + 1), folder.Read("file"));
    }

    // The server says that it has more, and nothing has changed. So what has arrived is no file.
    [Fact(Timeout = 30_000)]
    public async Task A_file_that_ends_before_its_length_is_refused()
    {
        using var folder = new SftpTransferFolder();
        folder.Write("file", "old"u8);
        var files = new SftpPeerFiles();
        files.AddPattern("file", Piece + 1_000);
        var options = new SftpServerPeerOptions
        {
            Script = request =>
                request.Type == SftpMessageType.Read && request.Offset >= Piece ? request.Refuse(SftpError.EndOfFile) : null,
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        SftpException cut = await Assert.ThrowsAsync<SftpException>(() =>
            pair.Client.DownloadFileAsync("file", folder.At("file"), cancellationToken: Token)
        );
        Assert.Equal(SftpError.EndOfFile, cut.Reason);
        Assert.Contains("261120", cut.Message, StringComparison.Ordinal);
        Assert.Contains("262120", cut.Message, StringComparison.Ordinal);
        Assert.Equal("old", folder.ReadText("file"));
        Assert.Equal(["file"], folder.Names);
        await pair.SettleAsync();
    }

    // A log that grows, one that starts anew, and a file that was written once more with the same length.
    [Theory(Timeout = 30_000)]
    [InlineData(Piece + 1_000, 3 * Piece, 0)]
    [InlineData(3 * Piece, Piece + 1_000, 0)]
    [InlineData(3 * Piece, 3 * Piece, 60)]
    public async Task A_file_that_changes_meanwhile_arrives_up_to_its_end_and_says_so(int before, int after, int secondsLater)
    {
        using var folder = new SftpTransferFolder();
        var files = new SftpPeerFiles();
        DateTimeOffset time = SftpTransferFace.Time;
        files.AddFile("log", SftpTransferFace.Pattern(before), time: time);
        bool hasChanged = false;
        var options = new SftpServerPeerOptions
        {
            Script = request =>
            {
                if (request.Type == SftpMessageType.Read && !hasChanged)
                {
                    hasChanged = true;
                    files.AddFile("log", SftpTransferFace.Pattern(after), time: time.AddSeconds(secondsLater));
                }

                return null;
            },
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        SftpTransferResult result = await pair.Client.DownloadFileAsync("log", folder.At("log"), cancellationToken: Token);
        Assert.Equal(new SftpTransferResult { Length = after, SourceChanged = true }, result);
        Assert.Equal(SftpTransferFace.Pattern(after), folder.Read("log"));
    }

    // Whatever the link leads to belongs to somebody else. With Overwrite off a link is something that is there, wherever it
    // leads.
    [Fact(Timeout = 30_000)]
    public async Task A_link_at_the_target_is_replaced_and_not_what_it_leads_to()
    {
        using var folder = new SftpTransferFolder();
        folder.Write("precious", "old"u8);
        folder.AddLink("link", "precious");
        folder.AddLink("nowhere", "missing");
        var files = new SftpPeerFiles();
        files.AddFile("file", "new"u8);
        await using SftpPair pair = await SftpPair.OpenAsync(files);
        await Assert.ThrowsAsync<SftpException>(() =>
            pair.Client.DownloadFileAsync("file", folder.At("nowhere"), SftpTransferFace.Careful, cancellationToken: Token)
        );
        await pair.Client.DownloadFileAsync("file", folder.At("link"), cancellationToken: Token);
        await pair.Client.DownloadFileAsync("file", folder.At("nowhere"), cancellationToken: Token);
        Assert.Equal(["link", "nowhere", "precious"], folder.Names);
        Assert.Null(new FileInfo(folder.At("link")).LinkTarget);
        Assert.Equal(("new", "new", "old"), (folder.ReadText("link"), folder.ReadText("nowhere"), folder.ReadText("precious")));
    }

    [Fact(Timeout = 30_000)]
    public async Task A_link_on_the_server_is_followed()
    {
        using var folder = new SftpTransferFolder();
        var files = new SftpPeerFiles();
        files.AddFile("deep/file", "new"u8);
        files.AddLink("link", "deep/file");
        await using SftpPair pair = await SftpPair.OpenAsync(files);
        await pair.Client.DownloadFileAsync("link", folder.At("file"), cancellationToken: Token);
        Assert.Equal("new", folder.ReadText("file"));
    }

    [Fact(Timeout = 30_000)]
    public async Task Times_are_those_of_the_transfer_unless_they_are_preserved()
    {
        using var folder = new SftpTransferFolder();
        var files = new SftpPeerFiles();
        files.AddFile("file", "new"u8, time: SftpTransferFace.Time);
        await using SftpPair pair = await SftpPair.OpenAsync(files);
        var preserving = new SftpTransferOptions { PreserveTimes = true, FlushToDisk = true };
        SftpTransferResult result = await pair.Client.DownloadFileAsync(
            "file",
            folder.At("kept"),
            preserving,
            cancellationToken: Token
        );
        await pair.Client.DownloadFileAsync("file", folder.At("now"), cancellationToken: Token);
        Assert.Equal(new SftpTransferResult { Length = 3, FlushedToDisk = true }, result);
        Assert.Equal(SftpTransferFace.Time.UtcDateTime, File.GetLastWriteTimeUtc(folder.At("kept")));
        Assert.NotEqual(SftpTransferFace.Time.UtcDateTime, File.GetLastWriteTimeUtc(folder.At("now")));
    }

    [Fact(Timeout = 30_000)]
    public async Task Times_that_the_server_does_not_have_cost_no_byte()
    {
        using var folder = new SftpTransferFolder();
        var files = new SftpPeerFiles();
        files.AddFile("file", "new"u8);
        var options = new SftpServerPeerOptions
        {
            Script = request =>
                request.Type is SftpMessageType.Stat or SftpMessageType.FStat
                    ? request.Show(files.Find("file")! with { LastAccessTime = null, LastWriteTime = null })
                    : null,
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        SftpTransferResult result = await pair.Client.DownloadFileAsync(
            "file",
            folder.At("file"),
            new SftpTransferOptions { PreserveTimes = true },
            cancellationToken: Token
        );
        Assert.Equal(new SftpTransferResult { Length = 3, AttributesRefused = true }, result);
        Assert.Equal("new", folder.ReadText("file"));
    }

    // The unfinished file is never open to more people than the finished one, and always to its owner. A new file loses what the
    // umask of this process takes, and one that is replaced leaves its bits as they were.
    [Theory(Timeout = 30_000)]
    [InlineData("600", "644", false, "600", "600")]
    [InlineData("444", "600", false, "644", "444")]
    [InlineData("666", "600", false, "666", "666")]
    [InlineData("600", "4755", true, "755", "755")]
    [InlineData("644", "400", true, "600", "400")]
    [InlineData("", "755", false, "755", "755")]
    [InlineData("", "400", false, "600", "400")]
    public async Task A_download_is_never_open_to_more_people_than_its_end(
        string replaced,
        string source,
        bool preserves,
        string whileWritten,
        string finished
    )
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no permission bits.");
        using var folder = new SftpTransferFolder();
        UnixFileMode umask = folder.Umask();
        if (replaced.Length > 0)
        {
            folder.Write("file", "old"u8);
            folder.SetBits("file", replaced);
        }

        var files = new SftpPeerFiles();
        files.AddFile("file", "new"u8, SftpTransferFace.Mode(source));
        List<UnixFileMode> seen = [];
        var options = new SftpServerPeerOptions
        {
            Script = request =>
            {
                if (request.Type == SftpMessageType.Read)
                {
                    seen.Add(folder.BitsOf(folder.Partial!));
                }

                return null;
            },
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        SftpTransferResult result = await pair.Client.DownloadFileAsync(
            "file",
            folder.At("file"),
            new SftpTransferOptions { PreservePermissions = preserves },
            cancellationToken: Token
        );
        Assert.Equal(new SftpTransferResult { Length = 3 }, result);
        UnixFileMode first = SftpTransferFace.Mode(whileWritten) & ~umask;
        Assert.Equal([first, first], seen);
        bool isNew = replaced.Length == 0 && !preserves;
        Assert.Equal(SftpTransferFace.Mode(finished) & (isNew ? ~umask : ~UnixFileMode.None), folder.BitsOf("file"));
    }

    // Before each request, and behind it when the server has done it: the target keeps its content, and nothing is left beside it.
    // That a file which was read whole is closed is not waited for.
    [Theory(Timeout = 60_000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Wherever_the_line_goes_dead_the_old_file_stays(bool isDone)
    {
        const int Length = (2 * Piece) + 17;
        int cuts = 0;
        while (true)
        {
            using var folder = new SftpTransferFolder();
            folder.Write("file", "old"u8);
            var files = new SftpPeerFiles();
            files.AddPattern("file", Length);
            var options = new SftpServerPeerOptions { Script = SftpTransferFace.CutAt(cuts + 1, isDone, SftpTransferFace.Die) };
            await using SftpPair pair = await SftpPair.OpenAsync(files, options);
            Exception? ended = await Record.ExceptionAsync(() =>
                pair.Client.DownloadFileAsync("file", folder.At("file"), cancellationToken: Token)
            );
            Assert.Equal(["file"], folder.Names);
            if (ended is null)
            {
                Assert.Equal(SftpTransferFace.Pattern(Length), folder.Read("file"));
                break;
            }

            Assert.IsType<RemoteConnectionException>(ended);
            Assert.Equal("old", folder.ReadText("file"));
            cuts++;
        }

        // STAT, OPEN, FSTAT, three pieces and one behind the end, FSTAT.
        Assert.Equal(8, cuts);
    }

    [Fact(Timeout = 60_000)]
    public async Task Wherever_it_is_cancelled_the_file_is_the_old_one_or_the_new_one()
    {
        const int Length = (2 * Piece) + 17;
        int cancelled = 0;
        for (int number = 1; number <= 9; number++)
        {
            using var folder = new SftpTransferFolder();
            folder.Write("file", "old"u8);
            var files = new SftpPeerFiles();
            files.AddPattern("file", Length);
            using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);
            var options = new SftpServerPeerOptions { Script = SftpTransferFace.CutAt(number, isDone: false, cancel.Cancel) };
            await using SftpPair pair = await SftpPair.OpenAsync(files, options);
            Exception? ended = await Record.ExceptionAsync(() =>
                pair.Client.DownloadFileAsync("file", folder.At("file"), cancellationToken: cancel.Token)
            );
            Assert.Equal(["file"], folder.Names);
            if (ended is null)
            {
                Assert.Equal(SftpTransferFace.Pattern(Length), folder.Read("file"));
            }
            else
            {
                Assert.IsAssignableFrom<OperationCanceledException>(ended);
                Assert.Equal("old", folder.ReadText("file"));
                cancelled++;
            }

            await pair.SettleAsync();
        }

        // Only behind the last byte may the call end well all the same.
        Assert.InRange(cancelled, 7, 8);
    }

    [Fact(Timeout = 30_000)]
    public async Task A_stream_gets_the_bytes_where_it_stands_and_stays_open()
    {
        var files = new SftpPeerFiles();
        files.AddFile("file", "new"u8);
        await using SftpPair pair = await SftpPair.OpenAsync(files);
        using var destination = new MemoryStream();
        destination.Write("head, "u8);
        SftpTransferResult result = await pair.Client.DownloadFileAsync("file", destination, cancellationToken: Token);
        Assert.Equal(new SftpTransferResult { Length = 3 }, result);
        Assert.True(destination.CanWrite, "Somebody has closed the stream.");
        Assert.Equal("head, new", Encoding.UTF8.GetString(destination.ToArray()));
    }

    [Fact(Timeout = 30_000)]
    public async Task What_a_stream_throws_comes_out_as_it_is()
    {
        var files = new SftpPeerFiles();
        files.AddPattern("file", 3 * Piece);
        await using SftpPair pair = await SftpPair.OpenAsync(files);
        var full = new InvalidOperationException("The tape is full.");
        using var destination = new SftpPatternStream(long.MaxValue, position => ThrowBehind(Piece, position, full));
        Exception? thrown = await Record.ExceptionAsync(() =>
            pair.Client.DownloadFileAsync("file", destination, cancellationToken: Token)
        );
        Assert.Same(full, thrown);
        Assert.False(destination.IsDisposed, "Somebody has closed the stream.");
        await pair.SettleAsync();
    }

    [Fact(Timeout = 30_000)]
    public async Task What_cannot_work_is_refused_before_anything_is_asked()
    {
        using var folder = new SftpTransferFolder();
        string here = folder.At("file");
        var closed = new MemoryStream();
        closed.Dispose();
        await using SftpPair pair = await SftpPair.OpenAsync(new SftpPeerFiles());
        SftpClient client = pair.Client;
        var inPlace = new SftpTransferOptions { InPlace = true };
        var crowded = new SftpTransferOptions { MaxConcurrentFiles = 65 };
        Assert.Equal("remotePath", Refused(() => client.DownloadFileAsync(null!, here)).ParamName);
        Assert.Equal("remotePath", Refused(() => client.DownloadFileAsync("a\0b", here)).ParamName);
        Assert.Equal("remotePath", Refused(() => client.DownloadFileAsync("", closed)).ParamName);
        Assert.Equal("localPath", Refused(() => client.DownloadFileAsync("file", (string)null!)).ParamName);
        Assert.Equal("localPath", Refused(() => client.DownloadFileAsync("file", "")).ParamName);
        Assert.Equal("destination", Refused(() => client.DownloadFileAsync("file", (Stream)null!)).ParamName);
        Assert.Equal("destination", Refused(() => client.DownloadFileAsync("file", closed)).ParamName);
        ArgumentException refused = Refused(() => client.DownloadFileAsync("file", here, inPlace));
        Assert.StartsWith("InPlace is True; it must be False", refused.Message, StringComparison.Ordinal);
        refused = Refused(() => client.DownloadFileAsync("file", here, crowded));
        Assert.StartsWith("MaxConcurrentFiles is 65; it must be from 1 to 64", refused.Message, StringComparison.Ordinal);
        Assert.Empty(pair.Asked);
        Assert.Empty(folder.Names);

        // It comes from the call itself, and not from its task.
        static ArgumentException Refused(Func<Task> call) =>
            Assert.ThrowsAny<ArgumentException>(() =>
            {
                _ = call();
            });
    }

    [Fact(Timeout = 30_000)]
    public async Task The_log_says_how_a_transfer_has_ended_and_nothing_of_the_bytes()
    {
        using var folder = new SftpTransferFolder();
        var files = new SftpPeerFiles();
        files.AddFile("file", "sesame"u8);
        files.AddFile("locked", "sesame"u8);
        var options = new SftpServerPeerOptions
        {
            Script = static request =>
                request is { Type: SftpMessageType.Read, Path: "locked" } ? request.Refuse(SftpError.PermissionDenied) : null,
        };
        var logger = new RecordingLogger();
        await using SftpPair pair = await SftpPair.OpenAsync(files, options, SftpFace.Settings(logger));
        await pair.Client.DownloadFileAsync("file", folder.At("file"), cancellationToken: Token);
        await Assert.ThrowsAsync<SftpException>(() =>
            pair.Client.DownloadFileAsync("locked", folder.At("file"), cancellationToken: Token)
        );
        string[] lines = [.. logger.Lines.Where(static line => line.StartsWith("The transfer of", StringComparison.Ordinal))];
        Assert.Equal(2, lines.Length);
        Assert.StartsWith("The transfer of \"file\" to \"", lines[0], StringComparison.Ordinal);
        Assert.Contains("with peer.test:22 is done: 6 bytes in ", lines[0], StringComparison.Ordinal);
        Assert.Contains("has failed (The server refused to read \"locked\"", lines[1], StringComparison.Ordinal);
        Assert.DoesNotContain(logger.Lines, static line => line.Contains("sesame", StringComparison.Ordinal));
    }

    // The bytes have all arrived and lie beside the target, and the message says under which name.
    private static void ExpectKept(SftpTransferFolder folder, Exception refused)
    {
        Assert.Equal(2, folder.Names.Length);
        string? kept = folder.Partial;
        Assert.NotNull(kept);
        Assert.Equal("new", folder.ReadText(kept));
        Assert.Contains($"{kept}\"", refused.Message, StringComparison.Ordinal);
    }

    private static void ThrowBehind(long limit, long position, Exception failure)
    {
        if (position >= limit)
        {
            throw failure;
        }
    }
}

// Files that are opened through the client. What their streams do then is in SftpFileStreamTests.
internal sealed class SftpOpenFileTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // Nothing is there, says one server with 2 and another with the 10 of a later draft, or a link that leads nowhere is.
    [Theory(Timeout = 30_000)]
    [InlineData("missing", SftpError.None)]
    [InlineData("nowhere", SftpError.None)]
    [InlineData("missing", (SftpError)10)]
    public async Task A_file_that_is_not_there_is_no_exception_to_whom_it_is_no_news(string path, SftpError code)
    {
        var files = new SftpPeerFiles();
        files.AddLink("nowhere", "gone");
        var options = new SftpServerPeerOptions
        {
            Script = request => request.Type == SftpMessageType.Open && code != SftpError.None ? request.Refuse(code) : null,
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        Assert.Null(await pair.Client.TryOpenFileAsync(path, cancellationToken: Token));
        SftpException missing = await Assert.ThrowsAsync<SftpException>(() =>
            pair.Client.OpenFileAsync(path, FileMode.Open, FileAccess.Read, Token)
        );
        Assert.Equal(SftpError.NoSuchFile, missing.Reason);
        Assert.Equal([$"Open {path}", $"Open {path}"], pair.Asked);
    }

    [Fact(Timeout = 30_000)]
    public async Task What_is_there_and_cannot_be_opened_is_an_exception()
    {
        var files = new SftpPeerFiles();
        files.AddFile("secret", "x"u8, UnixFileMode.None);
        files.AddDirectory("folder");
        await using SftpPair pair = await SftpPair.OpenAsync(files);
        SftpException refused = await Assert.ThrowsAsync<SftpException>(() =>
            pair.Client.TryOpenFileAsync("secret", cancellationToken: Token)
        );
        Assert.Equal(SftpError.PermissionDenied, refused.Reason);
        await Assert.ThrowsAsync<SftpException>(() => pair.Client.TryOpenFileAsync("folder", cancellationToken: Token));
        await pair.SettleAsync();
    }

    [Fact(Timeout = 30_000)]
    public async Task A_file_is_written_read_and_never_made_anew_by_mistake()
    {
        var files = new SftpPeerFiles();
        await using SftpPair pair = await SftpPair.OpenAsync(files);
        await using (SftpFileStream made = await pair.Client.OpenFileAsync("file", FileMode.CreateNew, FileAccess.Write, Token))
        {
            await made.WriteAsync("content"u8.ToArray(), Token);
        }

        await using (SftpFileStream? file = await pair.Client.TryOpenFileAsync("file", cancellationToken: Token))
        {
            Assert.NotNull(file);
            using var reader = new StreamReader(file, leaveOpen: true);
            Assert.Equal("content", await reader.ReadToEndAsync(Token));
        }

        SftpException taken = await Assert.ThrowsAsync<SftpException>(() =>
            pair.Client.OpenFileAsync("file", FileMode.CreateNew, FileAccess.Write, Token)
        );
        Assert.Equal(SftpError.FileAlreadyExists, taken.Reason);
        Assert.Equal("content"u8, files.Read("file"));
        await pair.SettleAsync();
    }

    [Fact(Timeout = 30_000)]
    public async Task What_cannot_work_is_refused_before_anything_is_asked()
    {
        await using SftpPair pair = await SftpPair.OpenAsync(new SftpPeerFiles());
        SftpClient client = pair.Client;
        List<(string Parameter, Func<Task> Call)> calls =
        [
            ("path", () => client.OpenFileAsync(null!, FileMode.Open, FileAccess.Read, Token)),
            ("path", () => client.OpenFileAsync("", FileMode.Open, FileAccess.Read, Token)),
            ("path", () => client.TryOpenFileAsync("a\0b", cancellationToken: Token)),
        ];
        foreach ((string parameter, Func<Task> call) in calls)
        {
            Assert.Equal(parameter, (await Assert.ThrowsAnyAsync<ArgumentException>(call)).ParamName);
        }

        await Assert.ThrowsAnyAsync<ArgumentException>(() =>
            client.OpenFileAsync("file", FileMode.Append, FileAccess.Read, Token)
        );
        await Assert.ThrowsAnyAsync<ArgumentException>(() => client.TryOpenFileAsync("file", (FileAccess)8, Token));
        Assert.Empty(pair.Asked);
    }
}

// A folder on this machine for one test. Disposing it deletes it with everything in it.
internal sealed class SftpTransferFolder : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("darkraise-sftp-");

    // Of its files and folders, in ordinal order.
    public string[] Names =>
        [.. _root.EnumerateFileSystemInfos().Select(static entry => entry.Name).Order(StringComparer.Ordinal)];

    // What a download has begun and not finished: one file at the most, or null.
    public string? Partial => Names.SingleOrDefault(static name => name.EndsWith(".part", StringComparison.Ordinal));

    public string At(string name) => Path.Combine(_root.FullName, name);

    // Gives the whole path of the file.
    public string Write(string name, ReadOnlySpan<byte> content)
    {
        string path = At(name);
        File.WriteAllBytes(path, content);
        return path;
    }

    public byte[] Read(string name) => File.ReadAllBytes(At(name));

    public string ReadText(string name) => File.ReadAllText(At(name));

    // The permission bits, which Windows does not have.
    public UnixFileMode BitsOf(string name) => new FileInfo(At(name)).UnixFileMode & SftpTransferFace.Mode("777");

    public void SetBits(string name, string octal)
    {
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(At(name), SftpTransferFace.Mode(octal));
        }
    }

    // What this process takes away from the bits of a new file.
    public UnixFileMode Umask()
    {
        if (OperatingSystem.IsWindows())
        {
            return UnixFileMode.None;
        }

        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            UnixCreateMode = SftpTransferFace.Mode("777"),
        };
        new FileStream(At("umask"), options).Dispose();
        UnixFileMode left = BitsOf("umask");
        File.Delete(At("umask"));
        return SftpTransferFace.Mode("777") & ~left;
    }

    // Windows lets some users make links and others not: there the test ends as skipped.
    public void AddLink(string name, string target)
    {
        try
        {
            File.CreateSymbolicLink(At(name), target);
        }
        catch (IOException) when (OperatingSystem.IsWindows())
        {
            Assert.Skip("This user may not make symbolic links.");
        }
    }

    public void Dispose() => _root.Delete(recursive: true);
}

// The bytes of SftpPeerFiles.AddPattern as a stream that takes no memory. Reading gives them up to the length, and writing refuses
// any others. `before` hears of the position in front of each read and write, and what it throws comes out of the call. Nobody
// may flush it.
internal sealed class SftpPatternStream(long length, Action<long>? before = null, bool canSeek = true) : Stream
{
    private long _position;

    public bool IsDisposed { get; private set; }

    public override bool CanRead => true;

    public override bool CanSeek => canSeek;

    public override bool CanWrite => true;

    public override long Length => canSeek ? length : throw new NotSupportedException();

    public override long Position
    {
        get => canSeek ? _position : throw new NotSupportedException();
        set => _position = canSeek ? value : throw new NotSupportedException();
    }

    public override int Read(Span<byte> buffer)
    {
        before?.Invoke(_position);
        int count = (int)Math.Min(buffer.Length, length - _position);
        SftpPeerFiles.FillPattern(_position, buffer[..count]);
        _position += count;
        return count;
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(Read(buffer.Span));

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        before?.Invoke(_position);
        if (!SftpPeerFiles.IsPattern(_position, buffer))
        {
            throw new InvalidDataException($"The {buffer.Length} bytes for {_position} are not the pattern's.");
        }

        _position += buffer.Length;
    }

    public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        Write(buffer.Span);
        return ValueTask.CompletedTask;
    }

    public override void Flush() => throw new NotSupportedException();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        IsDisposed = true;
        base.Dispose(disposing);
    }
}

// What the tests of transfers share.
internal static class SftpTransferFace
{
    // What one READ and one WRITE carry with this server.
    public const int Piece = 261_120;

    // A whole second, because the protocol knows nothing finer.
    public static readonly DateTimeOffset Time = new(2024, 2, 29, 12, 34, 56, TimeSpan.Zero);

    public static SftpTransferOptions Careful => new() { Overwrite = false };

    public static SftpTransferOptions Resuming => new() { Resume = true };

    // The first bytes of the pattern.
    public static byte[] Pattern(int length)
    {
        byte[] bytes = new byte[length];
        SftpPeerFiles.FillPattern(0, bytes);
        return bytes;
    }

    public static UnixFileMode Mode(string octal) => (UnixFileMode)Convert.ToInt32(octal, 8);

    // The sixteen digits of a partial file's name as one star.
    public static string Mask(string text) => Regex.Replace(text, "[0-9a-f]{16}", "*");

    // What the client has asked for, masked, without the question of SettleAsync and with the short names of OpenSSH's extensions.
    public static string[] Story(this SftpPair pair) =>
        [
            .. pair
                .Asked.Where(static request => request != "RealPath .")
                .Select(static request => Mask(request).Replace("@openssh.com", "", StringComparison.Ordinal)),
        ];

    // The requests of one kind, in their order.
    public static SftpPeerRequest[] Sent(this SftpPair pair, SftpMessageType type) =>
        [.. pair.Peer.Requests.Where(request => request.Type == type)];

    // What an upload has begun and not finished, whole paths.
    public static string[] Partials(this SftpPeerFiles files) =>
        [.. files.Paths.Where(static path => path.EndsWith(".part", StringComparison.Ordinal))];

    // Nobody waits for the last requests of a transfer: the CLOSE of a file that was only read, and what takes an unfinished one
    // away. They may even go out behind the end of the call, when it was cancelled before the server had opened the file. So this
    // asks something else until they are through, and then every handle is closed and `isSettled` is true. An answer says as well
    // that the client is still of use.
    public static async Task SettleAsync(this SftpPair pair, Func<bool>? isSettled = null)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        await pair.Client.GetRealPathAsync(".", token);
        while (pair.Peer.OpenHandles > 0 || isSettled?.Invoke() == false)
        {
            await Task.Delay(1, token);
            await pair.Client.GetRealPathAsync(".", token);
        }
    }

    // What is left where an upload or a copy over the file "target" was stopped, whose content was "old". One of the two contents
    // has that name, whole. Where nothing has it, or the old file is still aside, the message says where each of them is.
    public static void ExpectBoth(this SftpPeerFiles files, byte[] content, Exception ended)
    {
        string[] names = [.. files.Paths.Select(static path => path[(SftpPeerFiles.Home.Length + 1)..])];
        if (names.Contains("target"))
        {
            byte[] there = files.Read("target");
            bool isWhole = there.AsSpan().SequenceEqual("old"u8) || there.AsSpan().SequenceEqual(content);
            Assert.True(isWhole, "The target has neither the old content nor the new one.");
        }
        else
        {
            string whole = Assert.Single(names, static name => name.EndsWith(".part", StringComparison.Ordinal));
            Assert.Equal(content, files.Read(whole));
            Assert.Contains($"\"{whole}\"", ended.Message, StringComparison.Ordinal);
            Assert.Contains(names, static name => name.EndsWith(".old", StringComparison.Ordinal));
        }

        foreach (string aside in names.Where(static name => name.EndsWith(".old", StringComparison.Ordinal)))
        {
            Assert.Equal("old"u8, files.Read(aside));
            Assert.Contains($"\"{aside}\"", ended.Message, StringComparison.Ordinal);
        }
    }

    // The answer to limits@openssh.com: the most bytes of a message, a READ and a WRITE, and the most open files.
    public static SftpPeerAnswer Limited(this SftpPeerRequest request, ulong message, ulong read, ulong write, ulong files)
    {
        using var body = new WireBuffer();
        body.WriteUInt64(message);
        body.WriteUInt64(read);
        body.WriteUInt64(write);
        body.WriteUInt64(files);
        return new SftpPeerAnswer(SftpPeerMessages.Message(SftpMessageType.ExtendedReply, request.Id, body.Span));
    }

    // An ATTRS in place of the server's own.
    public static SftpPeerAnswer Show(this SftpPeerRequest request, SftpAttributes attributes) =>
        new(SftpPeerMessages.Attributes(request.Id, attributes));

    // A script that does `cut` at the request with this number, counted from 1 behind the opening. With `isDone` the server has
    // done what it was asked by then, and nobody has heard of it.
    public static Func<SftpPeerRequest, SftpPeerAnswer?> CutAt(int number, bool isDone, Action cut)
    {
        int count = 0;
        return request =>
        {
            if (SftpFace.IsOpening(request) || ++count != number)
            {
                return null;
            }

            SftpPeerAnswer? answer = isDone ? new SftpPeerAnswer(request.Serve()) : null;
            cut();
            return answer;
        };
    }

    // In a script: the connection ends here.
    public static void Die() => throw new RemoteConnectionException("The cable was cut.", isTransient: true);
}
