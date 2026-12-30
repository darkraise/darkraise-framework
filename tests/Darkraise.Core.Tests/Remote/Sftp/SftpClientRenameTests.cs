using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Sftp;
using Darkraise.Remote.Sftp.Protocol;
using Darkraise.Remote.Sftp.Transfers;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Sftp;

// How a file takes a name on the server. Uploads and copies end with the same steps, so whatever is lost here is somebody's
// file.
internal sealed class SftpClientRenameTests
{
    private const string Source = "/home/user/new";
    private const string Target = "/home/user/data.txt";
    private const string PosixRename = "posix-rename@openssh.com";

    // A name that a file has while it is moved aside.
    private const string Aside = @"^/home/user/data\.txt\.[0-9a-f]{16}\.old$";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // One step, so nobody ever sees the name without a file.
    [Theory(Timeout = 30_000)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task With_the_extension_a_file_replaces_another_in_one_step(bool isTaken)
    {
        SftpPeerFiles files = isTaken ? BothFiles() : OnlySource();
        await using SftpPair pair = await SftpPair.OpenAsync(files);
        await pair.Client.RenameAsync(Source, Target, overwrite: true, Token);
        Assert.Equal([$"{PosixRename} {Source} {Target}"], pair.Asked);
        Assert.Equal([Target], files.Paths.ToArray());
        Assert.Equal("new", TextOf(files, Target));
    }

    // Without the extension the old file goes aside and is deleted last, whatever number the server refuses the taken name with.
    // A server that announces the extension and does not know it is one without it.
    [Theory(Timeout = 30_000)]
    [InlineData(SftpServerHabits.None, false)]
    [InlineData(SftpServerHabits.CodesAboveEight, false)]
    [InlineData(SftpServerHabits.None, true)]
    public async Task Without_the_extension_a_file_replaces_another_in_steps(SftpServerHabits habits, bool isAnnounced)
    {
        SftpPeerFiles files = BothFiles();
        SftpServerPeerOptions options = SftpFace.Without(
            isAnnounced ? SftpExtensions.None : SftpExtensions.PosixRename,
            habits,
            static request => request.Extension == PosixRename ? request.Refuse(SftpError.OperationUnsupported) : null
        );
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        await pair.Client.RenameAsync(Source, Target, overwrite: true, Token);
        Assert.Equal([Target], files.Paths.ToArray());
        Assert.Equal("new", TextOf(files, Target));

        string[] asked = isAnnounced ? pair.Asked[1..] : pair.Asked;
        string aside = asked[4].Split(' ')[1];
        Assert.Matches(Aside, aside);
        Assert.Equal(
            [
                $"Rename {Source} {Target}",
                $"LStat {Target}",
                $"Rename {Target} {aside}",
                $"Rename {Source} {Target}",
                $"Remove {aside}",
            ],
            asked
        );
    }

    [Theory(Timeout = 30_000)]
    [InlineData(SftpServerHabits.None, false)]
    [InlineData(SftpServerHabits.RenameReplaces, true)]
    public async Task Without_the_extension_one_request_is_enough_where_the_server_takes_it(SftpServerHabits habits, bool isTaken)
    {
        SftpPeerFiles files = isTaken ? BothFiles() : OnlySource();
        await using SftpPair pair = await SftpPair.OpenAsync(files, SftpFace.Without(SftpExtensions.PosixRename, habits));
        await pair.Client.RenameAsync(Source, Target, overwrite: true, Token);
        Assert.Equal([$"Rename {Source} {Target}"], pair.Asked);
        Assert.Equal([Target], files.Paths.ToArray());
        Assert.Equal("new", TextOf(files, Target));
    }

    // The link is what has the name. What it leads to is another file, or none.
    [Theory(Timeout = 30_000)]
    [InlineData("kept", true)]
    [InlineData("kept", false)]
    [InlineData("nowhere", true)]
    [InlineData("nowhere", false)]
    public async Task A_link_with_the_name_is_replaced_and_not_what_it_leads_to(string leadsTo, bool hasExtension)
    {
        SftpPeerFiles files = OnlySource();
        files.AddFile("/home/user/kept", "kept"u8);
        files.AddLink(Target, leadsTo);
        SftpServerPeerOptions options = SftpFace.Without(hasExtension ? SftpExtensions.None : SftpExtensions.PosixRename);
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        await pair.Client.RenameAsync(Source, Target, overwrite: true, Token);
        Assert.Equal([Target, "/home/user/kept"], files.Paths.ToArray());
        Assert.Equal(SftpFileType.File, files.Find(Target)?.Type);
        Assert.Equal("new", TextOf(files, Target));
        Assert.Equal("kept", TextOf(files, "/home/user/kept"));
    }

    // What cannot be done costs nothing: the refusal comes out as it was, and both sides are as they were. A plain delete of the
    // target would have cost it in each of these.
    [Theory(Timeout = 30_000)]
    [InlineData("the source is missing", SftpError.NoSuchFile)]
    [InlineData("the directory is missing", SftpError.NoSuchFile)]
    [InlineData("a directory has the name", SftpError.Failure)]
    [InlineData("the source is missing, and the server says no more than failure", SftpError.Failure)]
    [InlineData("the second try is refused too", SftpError.PermissionDenied)]
    public async Task A_replacement_that_is_refused_changes_nothing(string why, SftpError reason)
    {
        SftpPeerFiles files = BothFiles();
        files.AddDirectory("/home/user/folder");
        string source = why.StartsWith("the source is missing", StringComparison.Ordinal) ? "/home/user/gone" : Source;
        string target = why switch
        {
            "the directory is missing" => "/home/user/none/data.txt",
            "a directory has the name" => "/home/user/folder",
            _ => Target,
        };
        int tries = 0;
        SftpServerPeerOptions options = SftpFace.Without(
            SftpExtensions.PosixRename,
            script: request =>
            {
                if (request.Type != SftpMessageType.Rename || request.Path != source)
                {
                    return null;
                }

                tries++;
                return why switch
                {
                    "the source is missing, and the server says no more than failure" => request.Refuse(SftpError.Failure),
                    "the second try is refused too" when tries == 2 => request.Refuse(SftpError.PermissionDenied),
                    _ => null,
                };
            }
        );
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        SftpException refused = await Assert.ThrowsAsync<SftpException>(() =>
            pair.Client.RenameAsync(source, target, overwrite: true, Token)
        );
        Assert.Equal(reason, refused.Reason);
        Assert.Equal(source, refused.Path);
        Assert.Contains($"\"{target}\"", refused.Message, StringComparison.Ordinal);
        Assert.Equal([Target, "/home/user/folder", Source], files.Paths.ToArray());
        Assert.Equal("old", TextOf(files, Target));
        Assert.Equal("new", TextOf(files, Source));
    }

    // A server that sends no permissions does not say what has the name. A directory is not moved aside there either.
    [Fact(Timeout = 30_000)]
    public async Task A_directory_is_not_replaced_where_the_server_does_not_say_what_it_is()
    {
        SftpPeerFiles files = OnlySource();
        files.AddFile($"{Target}/kept", "kept"u8);
        await using SftpPair pair = await SftpPair.OpenAsync(
            files,
            SftpFace.Without(SftpExtensions.PosixRename, SftpServerHabits.NoPermissions)
        );
        SftpException refused = await Assert.ThrowsAsync<SftpException>(() =>
            pair.Client.RenameAsync(Source, Target, overwrite: true, Token)
        );
        Assert.Equal(SftpError.Failure, refused.Reason);
        Assert.Equal([Target, $"{Target}/kept", Source], files.Paths.ToArray());

        // What cannot be opened as a directory is none.
        files.Remove(Target);
        files.AddFile(Target, "old"u8);
        await pair.Client.RenameAsync(Source, Target, overwrite: true, Token);
        Assert.Equal([Target], files.Paths.ToArray());
        Assert.Equal("new", TextOf(files, Target));
        Assert.Equal(0, pair.Peer.OpenHandles);
    }

    // "a" and "./a" are one file, and so are "a" and "A" on a disk without case. Such a call is done, as with rename(2), and the
    // file is still there.
    [Fact(Timeout = 30_000)]
    public async Task Two_names_of_one_file_leave_it_where_it_is()
    {
        foreach (SftpExtensions missing in new[] { SftpExtensions.None, SftpExtensions.PosixRename })
        {
            var files = new SftpPeerFiles();
            files.AddFile("/home/user/a", "a"u8);
            await using SftpPair pair = await SftpPair.OpenAsync(files, SftpFace.Without(missing));
            await pair.Client.RenameAsync("a", "./a", overwrite: true, Token);
            Assert.Equal(["/home/user/a"], files.Paths.ToArray());
            Assert.Equal("a", TextOf(files, "/home/user/a"));
        }
    }

    // The new name is in another directory, so the old file goes aside there, where nothing stands in its way.
    [Theory(Timeout = 30_000)]
    [InlineData("folder/b", @"^folder/b\.[0-9a-f]{16}\.old$")]
    [InlineData("/b", @"^/b\.[0-9a-f]{16}\.old$")]
    [InlineData("b", @"^b\.[0-9a-f]{16}\.old$")]
    public async Task The_old_file_goes_aside_beside_its_name(string target, string expected)
    {
        var files = new SftpPeerFiles();
        files.AddDirectory("/", (UnixFileMode)0x1FF);
        files.AddDirectory("/home/user/folder");
        files.AddFile("/home/user/a", "new"u8);
        files.AddFile(target, "old"u8);
        var seen = new List<string>();
        SftpServerPeerOptions options = SftpFace.Without(
            SftpExtensions.PosixRename,
            script: request =>
            {
                if (request.Type == SftpMessageType.Remove)
                {
                    seen.Add(request.Path!);
                }

                return null;
            }
        );
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        await pair.Client.RenameAsync("a", target, overwrite: true, Token);
        Assert.Matches(expected, Assert.Single(seen));
        Assert.Equal("new", TextOf(files, target));
    }

    // The server stops somewhere between the steps, before it has done what it was asked or after, and nobody tells which. Both
    // contents are there but for the old one behind its deletion, each under a name that the exception gives as soon as
    // anything has moved. Until then the end of the session comes out as it is.
    [Theory(Timeout = 30_000)]
    [InlineData(1, false)]
    [InlineData(1, true)]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(3, false)]
    [InlineData(3, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    [InlineData(5, false)]
    [InlineData(5, true)]
    public async Task A_session_that_ends_between_two_steps_leaves_what_the_exception_names(int step, bool isDone)
    {
        SftpPeerFiles files = BothFiles();
        var cause = new RemoteConnectionException("The cable was cut.", isTransient: true);
        await using SftpPair pair = await OpenEndingAsync(files, step, isDone, cause);
        RemoteException ended = await Assert.ThrowsAnyAsync<RemoteException>(() =>
            pair.Client.RenameAsync(Source, Target, overwrite: true, Token)
        );
        string[] left = [.. files.Paths];
        string[] expected = step == 5 && isDone ? ["new"] : ["new", "old"];
        Assert.Equal(expected, left.Select(path => TextOf(files, path)).Order(StringComparer.Ordinal).ToArray());
        if (step < 3)
        {
            Assert.Same(cause, ended);
            Assert.Equal([Target, Source], left);
            return;
        }

        SftpReplaceException stopped = Assert.IsType<SftpReplaceException>(ended);
        Assert.Same(cause, stopped.InnerException);
        Assert.Equal(Target, stopped.Path);
        Assert.Matches(Aside, stopped.OldContentPath);
        Assert.Equal(step == 5 ? null : Source, stopped.NewContentPath);
        // To do it again behind the last step would find no source.
        Assert.Equal(step != 5, ended.IsTransient);
        Assert.All(left, path => Assert.Contains($"\"{path}\"", ended.Message, StringComparison.Ordinal));
    }

    // The same on the way back, when the second step was refused: the fourth request finds the source gone with the target, the
    // fifth undoes the third, and the sixth asks whether the source is there again.
    [Theory(Timeout = 30_000)]
    [InlineData(5, false)]
    [InlineData(5, true)]
    [InlineData(6, false)]
    [InlineData(6, true)]
    public async Task A_session_that_ends_on_the_way_back_leaves_what_the_exception_names(int step, bool isDone)
    {
        var files = new SftpPeerFiles();
        files.AddFile("/home/user/a", "a"u8);
        var cause = new RemoteConnectionException("The cable was cut.", isTransient: true);
        await using SftpPair pair = await OpenEndingAsync(files, step, isDone, cause);
        RemoteException ended = await Assert.ThrowsAnyAsync<RemoteException>(() =>
            pair.Client.RenameAsync("/home/user/a", "/home/user/./a", overwrite: true, Token)
        );
        SftpReplaceException stopped = Assert.IsType<SftpReplaceException>(ended);
        Assert.Same(cause, stopped.InnerException);
        string left = Assert.Single(files.Paths.ToArray());
        Assert.Equal("a", TextOf(files, left));
        Assert.Contains($"/{SftpPath.GetFileName(left)}\"", ended.Message, StringComparison.Ordinal);
        Assert.Contains(
            SftpPath.GetFileName(left),
            new[] { SftpPath.GetFileName(stopped.OldContentPath), SftpPath.GetFileName(stopped.Path) }
        );
    }

    // Then the old file stays under the name it was moved to, and that is all that tells where it is.
    [Fact(Timeout = 30_000)]
    public async Task A_step_back_that_is_refused_names_the_files()
    {
        SftpPeerFiles files = BothFiles();
        int renames = 0;
        SftpServerPeerOptions options = SftpFace.Without(
            SftpExtensions.PosixRename,
            script: request =>
                request.Type == SftpMessageType.Rename && ++renames > 2 ? request.Refuse(SftpError.PermissionDenied) : null
        );
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        RemoteException stuck = await Assert.ThrowsAnyAsync<RemoteException>(() =>
            pair.Client.RenameAsync(Source, Target, overwrite: true, Token)
        );
        SftpReplaceException stopped = Assert.IsType<SftpReplaceException>(stuck);
        Assert.False(stuck.IsTransient);
        Assert.Equal(SftpError.PermissionDenied, Assert.IsType<SftpException>(stuck.InnerException).Reason);
        string aside = Assert.Single(files.Paths, path => path != Source);
        Assert.Matches(Aside, aside);
        Assert.Equal("old", TextOf(files, aside));
        Assert.Equal((Target, aside, Source), (stopped.Path, stopped.OldContentPath, stopped.NewContentPath));
        Assert.Contains($"\"{aside}\"", stuck.Message, StringComparison.Ordinal);
        Assert.Contains($"\"{Source}\"", stuck.Message, StringComparison.Ordinal);
    }

    // The file has its name by then, and the old one is only in the way.
    [Fact(Timeout = 30_000)]
    public async Task An_old_file_that_cannot_be_deleted_is_named()
    {
        SftpPeerFiles files = BothFiles();
        SftpServerPeerOptions options = SftpFace.Without(
            SftpExtensions.PosixRename,
            script: static request => request.Type == SftpMessageType.Remove ? request.Refuse(SftpError.PermissionDenied) : null
        );
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        RemoteException left = await Assert.ThrowsAnyAsync<RemoteException>(() =>
            pair.Client.RenameAsync(Source, Target, overwrite: true, Token)
        );
        SftpReplaceException stopped = Assert.IsType<SftpReplaceException>(left);
        Assert.False(left.IsTransient);
        Assert.Equal("new", TextOf(files, Target));
        string aside = Assert.Single(files.Paths, path => path != Target);
        Assert.Equal((Target, aside, null), (stopped.Path, stopped.OldContentPath, stopped.NewContentPath));
        Assert.Contains($"\"{aside}\"", left.Message, StringComparison.Ordinal);
    }

    // The answer to the second renaming is lost, and the exception says that the same call may succeed. Made again on a new
    // session it does, or it finds that the server had carried it out. Either way the file has its name then, and the old
    // content is where the exception says.
    [Theory(Timeout = 30_000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task After_a_lost_answer_the_same_call_loses_nothing(bool isDone)
    {
        SftpPeerFiles files = BothFiles();
        var cause = new RemoteConnectionException("The cable was cut.", isTransient: true);
        SftpReplaceException stopped;
        await using (SftpPair cut = await OpenEndingAsync(files, step: 4, isDone, cause))
        {
            stopped = await Assert.ThrowsAsync<SftpReplaceException>(() =>
                cut.Client.RenameAsync(Source, Target, overwrite: true, Token)
            );
        }

        Assert.True(stopped.IsTransient);
        await using SftpPair pair = await SftpPair.OpenAsync(files, SftpFace.Without(SftpExtensions.PosixRename));
        Exception? again = await Record.ExceptionAsync(() => pair.Client.RenameAsync(Source, Target, overwrite: true, Token));
        if (isDone)
        {
            Assert.Equal(SftpError.NoSuchFile, Assert.IsType<SftpException>(again).Reason);
        }
        else
        {
            Assert.Null(again);
        }

        Assert.Equal([Target, stopped.OldContentPath], files.Paths.ToArray());
        Assert.Equal("new", TextOf(files, Target));
        Assert.Equal("old", TextOf(files, stopped.OldContentPath));
    }

    // A renaming, both uploads and a copy, cut at each of their requests in turn. From the first one that moves something on the
    // exception has a type of its own, and by its names alone a program finds both contents.
    [Theory(Timeout = 60_000)]
    [InlineData("rename", false)]
    [InlineData("rename", true)]
    [InlineData("upload a file", false)]
    [InlineData("upload a file", true)]
    [InlineData("upload a stream", false)]
    [InlineData("upload a stream", true)]
    [InlineData("copy", false)]
    [InlineData("copy", true)]
    public async Task Every_call_that_replaces_a_file_says_where_both_contents_are(string call, bool isDone)
    {
        using var folder = new SftpTreeFolderForTests();
        string local = Path.Combine(folder.Root, "new");
        await File.WriteAllTextAsync(local, "new", Token);
        var cause = new RemoteConnectionException("The cable was cut.", isTransient: true);
        int stops = 0;
        for (int step = 1; ; step++)
        {
            SftpPeerFiles files = BothFiles();
            await using SftpPair pair = await OpenEndingAsync(files, step, isDone, cause);
            Exception? ended = await Record.ExceptionAsync(() => CallAsync(pair.Client));
            if (ended is null)
            {
                break;
            }

            if (ended is not SftpReplaceException stopped)
            {
                Assert.Same(cause, ended);
                Assert.Equal("old", TextOf(files, Target));
                continue;
            }

            stops++;
            Assert.Same(cause, stopped.InnerException);
            Assert.Equal(Target, stopped.Path);
            Assert.Matches(Aside, stopped.OldContentPath);

            string? target = files.Find(Target) is null ? null : TextOf(files, Target);
            bool isOldAside = files.Find(stopped.OldContentPath) is not null;
            if (isOldAside)
            {
                Assert.Equal("old", TextOf(files, stopped.OldContentPath));
            }

            if (stopped.NewContentPath is not { } newContent)
            {
                // Only the deletion was left, and the server may have done it.
                Assert.Equal("new", target);
                Assert.Equal(!isDone, isOldAside);
                continue;
            }

            Assert.True(isOldAside || target == "old", "The old content is at neither place.");
            string? replacement = files.Find(newContent) is null ? target : TextOf(files, newContent);
            Assert.Equal("new", replacement);
        }

        // The old file aside, the new one to its name, and the old one deleted.
        Assert.Equal(3, stops);

        async Task CallAsync(SftpClient client)
        {
            using var source = new MemoryStream("new"u8.ToArray());
            switch (call)
            {
                case "rename":
                    await client.RenameAsync(Source, Target, overwrite: true, Token);
                    break;
                case "upload a file":
                    await client.UploadFileAsync(local, Target, cancellationToken: Token);
                    break;
                case "upload a stream":
                    await client.UploadFileAsync(source, Target, cancellationToken: Token);
                    break;
                default:
                    await client.CopyFileAsync(Source, Target, overwrite: true, cancellationToken: Token);
                    break;
            }
        }
    }

    // Up to the first step that moves something a cancelled call leaves everything as it was. Behind it nobody could tell the
    // caller where the old file is, so the call goes on to its end.
    [Theory(Timeout = 30_000)]
    [InlineData(2, true)]
    [InlineData(3, false)]
    [InlineData(4, false)]
    [InlineData(5, false)]
    public async Task A_token_counts_until_the_old_file_has_moved(int step, bool isCancelled)
    {
        SftpPeerFiles files = BothFiles();
        using var cancelling = CancellationTokenSource.CreateLinkedTokenSource(Token);
        int asked = 0;
        SftpServerPeerOptions options = SftpFace.Without(
            SftpExtensions.PosixRename,
            script: request =>
            {
                if (!SftpFace.IsOpening(request) && ++asked == step)
                {
                    cancelling.Cancel();
                }

                return null;
            }
        );
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        Task renamed = pair.Client.RenameAsync(Source, Target, overwrite: true, cancelling.Token);
        if (isCancelled)
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => renamed);
            Assert.Equal([Target, Source], files.Paths.ToArray());
            Assert.Equal("old", TextOf(files, Target));
            return;
        }

        await renamed.WaitAsync(Token);
        Assert.Equal([Target], files.Paths.ToArray());
        Assert.Equal("new", TextOf(files, Target));
    }

    // The name that the old file goes aside under is longer than its own, and so is the request that moves it there. One that is
    // too long for the server is not sent, so nothing has moved and there are no files to name.
    [Fact(Timeout = 30_000)]
    public async Task A_name_that_leaves_no_room_for_a_longer_one_is_refused_before_anything_moves()
    {
        // With both names the request has 34,004 bytes. A server that names no limit takes 34,000.
        string target = $"/{new string('d', 16_980)}/b";
        SftpServerPeerOptions options = SftpFace.Without(
            SftpFace.AllExtensions,
            script: static request =>
                request.Type switch
                {
                    SftpMessageType.Rename => request.Refuse(SftpError.Failure),
                    SftpMessageType.LStat => new SftpPeerAnswer(
                        SftpPeerMessages.Attributes(
                            request.Id,
                            new SftpAttributes { Type = SftpFileType.File, Permissions = UnixFileMode.UserRead }
                        )
                    ),
                    _ => null,
                }
        );
        await using SftpPair pair = await SftpPair.OpenAsync(new SftpPeerFiles(), options);
        await Assert.ThrowsAsync<ArgumentException>(() => pair.Client.RenameAsync("a", target, overwrite: true, Token));
        Assert.Equal([$"Rename a {target}", $"LStat {target}"], pair.Asked);
    }

    // Some servers replace what is there without a word, so the client looks first, with every server.
    [Theory(Timeout = 30_000)]
    [InlineData(SftpFileType.File, SftpServerHabits.None)]
    [InlineData(SftpFileType.File, SftpServerHabits.RenameReplaces)]
    [InlineData(SftpFileType.File, SftpServerHabits.NoPermissions)]
    [InlineData(SftpFileType.Directory, SftpServerHabits.RenameReplaces)]
    [InlineData(SftpFileType.SymbolicLink, SftpServerHabits.None)]
    [InlineData(SftpFileType.SymbolicLink, SftpServerHabits.RenameReplaces)]
    public async Task Without_overwrite_a_name_that_is_taken_is_left_alone(SftpFileType type, SftpServerHabits habits)
    {
        SftpPeerFiles files = OnlySource();
        files.Add(Target, type);
        await using SftpPair pair = await SftpPair.OpenAsync(files, new SftpServerPeerOptions { Habits = habits });
        SftpException taken = await Assert.ThrowsAsync<SftpException>(() =>
            pair.Client.RenameAsync(Source, Target, cancellationToken: Token)
        );
        Assert.Equal(SftpError.FileAlreadyExists, taken.Reason);
        Assert.Equal(Target, taken.Path);
        Assert.Equal([$"LStat {Target}"], pair.Asked);
        Assert.Equal([Target, Source], files.Paths.ToArray());
        Assert.Equal(type, files.Find(Target)?.Type);
        Assert.Equal("new", TextOf(files, Source));
    }

    // Somebody takes the name between the question and the renaming. OpenSSH's server refuses it then, and a second look says
    // why.
    [Theory(Timeout = 30_000)]
    [InlineData(SftpServerHabits.None)]
    [InlineData(SftpServerHabits.CodesAboveEight)]
    public async Task A_name_that_is_taken_in_between_is_refused_as_such(SftpServerHabits habits)
    {
        SftpPeerFiles files = OnlySource();
        SftpServerPeerOptions options = SftpFace.Without(
            SftpExtensions.None,
            habits,
            request =>
            {
                if (request.Type == SftpMessageType.Rename)
                {
                    files.AddFile(Target, "theirs"u8);
                }

                return null;
            }
        );
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        SftpException taken = await Assert.ThrowsAsync<SftpException>(() =>
            pair.Client.RenameAsync(Source, Target, cancellationToken: Token)
        );
        Assert.Equal(SftpError.FileAlreadyExists, taken.Reason);
        Assert.Equal(Target, taken.Path);
        Assert.Equal([$"LStat {Target}", $"Rename {Source} {Target}", $"LStat {Target}"], pair.Asked);
        Assert.Equal("theirs", TextOf(files, Target));
        Assert.Equal("new", TextOf(files, Source));
    }

    // When the question itself is refused nobody knows what is there, and the file stays where it is. A refusal of the renaming
    // for a name that is free is thrown as it came.
    [Theory(Timeout = 30_000)]
    [InlineData(SftpMessageType.LStat, SftpError.PermissionDenied, Target, 1)]
    [InlineData(SftpMessageType.Rename, SftpError.PermissionDenied, Source, 2)]
    [InlineData(SftpMessageType.Rename, SftpError.Failure, Source, 3)]
    public async Task Without_overwrite_a_refusal_is_thrown(SftpMessageType refused, SftpError reason, string path, int requests)
    {
        SftpPeerFiles files = OnlySource();
        var options = new SftpServerPeerOptions { Script = request => request.Type == refused ? request.Refuse(reason) : null };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        SftpException thrown = await Assert.ThrowsAsync<SftpException>(() =>
            pair.Client.RenameAsync(Source, Target, cancellationToken: Token)
        );
        Assert.Equal(reason, thrown.Reason);
        Assert.Equal(path, thrown.Path);
        Assert.Equal(requests, pair.Asked.Length);
        Assert.Equal([Source], files.Paths.ToArray());
    }

    // A directory keeps what is in it, and a link stays a link.
    [Theory(Timeout = 30_000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Directories_and_links_take_another_name_too(bool overwrite)
    {
        var files = new SftpPeerFiles();
        files.AddDirectory("/home/user/folder");
        files.AddFile("/home/user/folder/a", "a"u8);
        files.AddLink("/home/user/link", "folder/a");
        await using SftpPair pair = await SftpPair.OpenAsync(files);
        await pair.Client.RenameAsync("folder", "other", overwrite, Token);
        await pair.Client.RenameAsync("link", "other/link", overwrite, Token);
        Assert.Equal(["/home/user/other", "/home/user/other/a", "/home/user/other/link"], files.Paths.ToArray());
        Assert.Equal(SftpFileType.SymbolicLink, files.Find("/home/user/other/link")?.Type);
    }

    // The digits begin the SHA-256 of what was given, so an upload that goes on later finds the file of the one before it.
    // Expected: hashlib.sha256 over the length of each text as a little-endian int and its UTF-16LE bytes.
    [Fact]
    public void A_partial_file_is_named_by_what_it_is_a_part_of()
    {
        Assert.Equal("data.txt.28a21e5354710679.part", SftpPartialName.For("data.txt", "peer.test:22", "/home/user/data.txt"));
        Assert.Equal("data.txt.e3b0c44298fc1c14.part", SftpPartialName.For("data.txt"));
        string[] names =
        [
            SftpPartialName.For("a", "a", "bc"),
            SftpPartialName.For("a", "ab", "c"),
            SftpPartialName.For("a", "abc"),
            SftpPartialName.For("a", "abc", ""),
            SftpPartialName.For("a", "\uDC80"),
            SftpPartialName.For("a", "\uDC81"),
            SftpPartialName.For("b", "abc"),
        ];
        Assert.Equal(names.Length, names.Distinct(StringComparer.Ordinal).Count());
        Assert.All(names, name => Assert.Matches(@"^[ab]\.[0-9a-f]{16}\.part$", name));
    }

    [Fact]
    public void A_random_name_is_another_one_each_time()
    {
        string first = SftpPartialName.Random("data.txt");
        Assert.Matches(@"^data\.txt\.[0-9a-f]{16}\.part$", first);
        Assert.NotEqual(first, SftpPartialName.Random("data.txt"));
        Assert.Matches(@"^data\.txt\.[0-9a-f]{16}\.old$", SftpPartialName.Random("data.txt", "old"));
    }

    // Most file systems hold 255 bytes, or as many characters. The name is cut for that, and never inside a character.
    [Theory]
    [InlineData("a", 233, 233)]
    [InlineData("a", 234, 233)]
    [InlineData("a", 255, 233)]
    [InlineData("\u00E9", 116, 116)]
    [InlineData("\u00E9", 117, 116)]
    [InlineData("\u6587", 77, 77)]
    [InlineData("\u6587", 78, 77)]
    [InlineData("\U0001F600", 58, 58)]
    [InlineData("\U0001F600", 59, 58)]
    public void A_long_name_is_cut_to_what_a_file_system_holds(string character, int count, int kept)
    {
        string name = string.Concat(Enumerable.Repeat(character, count));
        string partial = SftpPartialName.For(name, "x");
        Assert.Equal(string.Concat(Enumerable.Repeat(character, kept)), partial[..^22]);
        Assert.Matches(@"^\.[0-9a-f]{16}\.part$", partial[^22..]);
        Assert.InRange(SftpText.Encode(partial, nameof(partial)).Length, 1, 255);
        // The other extension has one character less.
        Assert.InRange(SftpText.Encode(SftpPartialName.Random(name, "old"), nameof(name)).Length, 1, 255);
    }

    // Of any name: that of the unfinished file passes where it does and nowhere else, whether a disk counts bytes or units.
    [Fact]
    public void A_partial_name_is_too_long_where_that_of_its_target_is()
    {
        string[] characters = ["a", "-", "\u00E9", "\u6587", "\U0001F600", "\uDC80"];
        var random = new Random(5);
        List<string> names = [new('\u6587', 85), new('\u6587', 86), new('\u6587', 255), new('a', 256), new('\uDC80', 255)];
        names.Add($"{new string('a', 254)}\u00E9");
        names.Add($"\u6587\u6587\u6587\u6587\u6587\u6587{new string('a', 240)}");
        for (int i = 0; i < 2_000; i++)
        {
            string few = characters[random.Next(characters.Length)];
            string many = characters[random.Next(characters.Length)];
            int count = random.Next(1, 300);
            names.Add(string.Concat(Enumerable.Range(0, count).Select(n => random.Next(20) == 0 ? few : many)));
        }

        foreach (string name in names)
        {
            string partial = SftpPartialName.For(name, "x");
            Assert.True(partial.EndsWith(".part", StringComparison.Ordinal) && partial != name);
            Assert.Equal(name.Length <= 255, partial.Length <= 255);
            Assert.Equal(BytesOf(name) <= 255, BytesOf(partial) <= 255);
        }

        static int BytesOf(string name) => SftpText.Encode(name, nameof(name)).Length;
    }

    private static SftpPeerFiles OnlySource()
    {
        var files = new SftpPeerFiles();
        files.AddFile(Source, "new"u8);
        return files;
    }

    private static SftpPeerFiles BothFiles()
    {
        SftpPeerFiles files = OnlySource();
        files.AddFile(Target, "old"u8);
        return files;
    }

    private static string TextOf(SftpPeerFiles files, string path) => Encoding.UTF8.GetString(files.Read(path));

    // A server without the extension, whose session ends at one of the client's requests, before it is carried out or after.
    private static async Task<SftpPair> OpenEndingAsync(SftpPeerFiles files, int step, bool isDone, RemoteException cause)
    {
        SftpPair? pair = null;
        int asked = 0;
        SftpServerPeerOptions options = SftpFace.Without(
            SftpExtensions.PosixRename,
            script: request =>
            {
                if (pair is null || ++asked != step)
                {
                    return null;
                }

                if (isDone)
                {
                    request.Serve();
                }

                pair.Peer.End(cause);
                return new SftpPeerAnswer();
            }
        );
        pair = await SftpPair.OpenAsync(files, options);
        return pair;
    }
}
