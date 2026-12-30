using Darkraise.Remote;
using Darkraise.Remote.Sftp;
using Darkraise.Remote.Sftp.Protocol;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Sftp;

// What a server refuses, and what is no answer at all: the first concerns the one call, the second ends the client.
internal sealed class SftpClientRefusalTests
{
    // 0555.
    private const UnixFileMode NoWriting =
        UnixFileMode.UserRead
        | UnixFileMode.UserExecute
        | UnixFileMode.GroupRead
        | UnixFileMode.GroupExecute
        | UnixFileMode.OtherRead
        | UnixFileMode.OtherExecute;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // Three numbers of the protocol and two that it does not have.
    [Theory(Timeout = 30_000)]
    [InlineData(SftpError.EndOfFile)]
    [InlineData(SftpError.PermissionDenied)]
    [InlineData(SftpError.BadMessage)]
    [InlineData((SftpError)42)]
    [InlineData((SftpError)(-1))]
    public async Task A_refusal_says_what_was_refused_and_why_and_the_client_goes_on(SftpError code)
    {
        bool refuses = true;
        SftpSessionSettings settings = SftpFace.Settings();
        var options = new SftpServerPeerOptions
        {
            Script = request => refuses && !SftpFace.IsOpening(request) ? request.Refuse(code, "go \u001B[2J away") : null,
        };
        await using SftpPair pair = await SftpPair.OpenAsync(new SftpPeerFiles(), options, settings);
        List<string> wrong = [];
        foreach ((string member, _, Func<SftpClient, string, Task> call) in SftpFace.Members)
        {
            string named = member switch
            {
                // Without overwriting the first question is about the new name, and it is refused already.
                "Rename, old" or "Rename over, new" => SftpFace.Other,
                "CreateHardLink, old" or "CreateSymbolicLink, target" => SftpFace.Other,
                "TryGetHomeDirectory" => "~x",
                _ => "x",
            };
            Exception? thrown = await Record.ExceptionAsync(() => call(pair.Client, "x"));
            if (
                thrown is not SftpException refused
                || refused.Reason != code
                || refused.Path != named
                || refused.Endpoint != settings.Endpoint
                || refused.IsTransient
                || refused.ServerMessage != @"go \u001B[2J away"
                || !refused.Message.Contains($"\"{named}\"", StringComparison.Ordinal)
                || !refused.Message.Contains(refused.ServerMessage, StringComparison.Ordinal)
            )
            {
                wrong.Add($"{member}: {thrown?.ToString() ?? "nothing"}");
            }
        }

        Assert.Empty(wrong);
        SftpException unnamed = await Assert.ThrowsAsync<SftpException>(() =>
            pair.Client.TryGetOwnerNamesAsync([1000], [], Token)
        );
        Assert.Equal(code, unnamed.Reason);
        Assert.Null(unnamed.Path);

        refuses = false;
        Assert.Equal("/home/user", await pair.Client.GetRealPathAsync(".", Token));
        Assert.False(pair.Client.Completion.IsCompleted);
    }

    // A name that a server has listed can hold anything, and it comes back in a path.
    [Fact(Timeout = 30_000)]
    public async Task A_path_is_escaped_in_every_message_and_whole_in_the_exception()
    {
        const string Odd = "/home/user/odd\u001B[2J\n\u202E";
        var files = new SftpPeerFiles();
        files.AddFile("/home/user/a", "a"u8);
        files.AddFile(Odd, "odd"u8);
        SftpServerPeerOptions options = SftpFace.Without(
            SftpFace.AllExtensions,
            script: static request => request.Type == SftpMessageType.Remove ? request.Refuse(SftpError.PermissionDenied) : null
        );
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        SftpClient client = pair.Client;
        (string What, string Path, Func<Task> Call)[] calls =
        [
            ("rename", Odd, () => client.RenameAsync("a", Odd, cancellationToken: Token)),
            ("delete a file", Odd, () => client.DeleteFileAsync(Odd, Token)),
            ("delete a directory", Odd, () => client.DeleteDirectoryAsync(Odd, Token)),
            ("create a directory", Odd, () => client.CreateDirectoryAsync(Odd, cancellationToken: Token)),
            ("create a link", Odd, () => client.CreateSymbolicLinkAsync(Odd, "a", Token)),
            ("create a hard link", Odd, () => client.CreateHardLinkAsync(Odd, "a", Token)),
            ("read a link", Odd, () => client.ReadSymbolicLinkAsync(Odd, Token)),
            ("set permissions", Odd, () => client.SetPermissionsAsync(Odd, NoWriting, followLinks: false, Token)),
            ("find a home", "~\n/a", () => client.GetRealPathAsync("~\n/a", Token)),
        ];
        List<string> wrong = [];
        foreach ((string what, string path, Func<Task> call) in calls)
        {
            Exception? thrown = await Record.ExceptionAsync(call);
            if (thrown is not SftpException refused || refused.Path != path || !IsEscaped(refused.Message, path))
            {
                wrong.Add($"{what}: {thrown?.GetType().Name ?? "nothing"}: {RemoteText.Escape(thrown?.Message ?? "")}");
            }
        }

        Assert.Empty(wrong);
        RemoteException left = await Assert.ThrowsAnyAsync<RemoteException>(() =>
            client.RenameAsync("a", Odd, overwrite: true, Token)
        );
        Assert.True(IsEscaped(left.Message, Odd), RemoteText.Escape(left.Message));

        static bool IsEscaped(string message, string path) =>
            message.Contains($"\"{RemoteText.Escape(path)}\"", StringComparison.Ordinal)
            && !message.Any(static c => c != '\\' && RemoteText.IsEscaped(c));
    }

    // The ordinary no of the members that have one, and of these alone. In the drafts after version 3 the code 10 says that a
    // directory on the way is not there.
    [Theory(Timeout = 30_000)]
    [InlineData(SftpError.NoSuchFile)]
    [InlineData((SftpError)10)]
    public async Task What_is_not_there_is_no_failure_where_a_member_says_so(SftpError code)
    {
        var options = new SftpServerPeerOptions { Script = request => SftpFace.IsOpening(request) ? null : request.Refuse(code) };
        await using SftpPair pair = await SftpPair.OpenAsync(new SftpPeerFiles(), options);
        SftpClient client = pair.Client;
        Assert.Null(await client.TryGetAttributesAsync("x", cancellationToken: Token));
        Assert.Null(await client.TryGetVolumeAsync("x", Token));
        Assert.Null(await client.TryGetHomeDirectoryAsync("x", Token));
        Assert.False(await client.DeleteFileAsync("x", Token));
        Assert.False(await client.DeleteDirectoryAsync("x", Token));

        List<string> wrong = [];
        foreach ((string member, _, Func<SftpClient, string, Task> call) in SftpFace.Members)
        {
            if (member.StartsWith("TryGet", StringComparison.Ordinal) || member.StartsWith("Delete", StringComparison.Ordinal))
            {
                continue;
            }

            Exception? thrown = await Record.ExceptionAsync(() => call(client, "x"));
            // With this answer the first look finds the new name free, so here the renaming itself is refused.
            if ((thrown as SftpException)?.Reason != SftpError.NoSuchFile)
            {
                wrong.Add($"{member}: {thrown?.ToString() ?? "nothing"}");
            }
        }

        Assert.Empty(wrong);
    }

    // OpenSSH says "no such file" of these too, because they are no directories, and a delete that did nothing must not look as
    // if nothing had been there.
    [Theory(Timeout = 30_000)]
    [InlineData("file")]
    [InlineData("link")]
    [InlineData("lost")]
    public async Task A_directory_to_delete_that_is_none_is_a_failure(string name)
    {
        SftpPeerFiles files = SomeFiles();
        string[] before = [.. files.Paths];
        await using SftpPair pair = await SftpPair.OpenAsync(files);
        SftpException refused = await Assert.ThrowsAsync<SftpException>(() => pair.Client.DeleteDirectoryAsync(name, Token));
        Assert.Equal(SftpError.Failure, refused.Reason);
        Assert.Equal(name, refused.Path);
        Assert.Contains("no directory", refused.Message, StringComparison.Ordinal);
        Assert.Equal(before, files.Paths.ToArray());
    }

    // A directory deleted as a file, one that is not empty, and servers that say it in their own way or let nobody look.
    [Theory(Timeout = 30_000)]
    [InlineData("folder/inner", false, null, null, SftpError.Failure)]
    [InlineData("folder", true, null, null, SftpError.Failure)]
    [InlineData("folder", true, SftpError.NoSuchFile, null, SftpError.NoSuchFile)]
    [InlineData("folder", true, SftpError.NoSuchFile, SftpError.PermissionDenied, SftpError.PermissionDenied)]
    [InlineData("folder", true, SftpError.FileAlreadyExists, null, SftpError.FileAlreadyExists)]
    public async Task What_cannot_be_deleted_is_refused_as_the_server_said(
        string path,
        bool isDirectory,
        SftpError? code,
        SftpError? codeOfLook,
        SftpError expected
    )
    {
        SftpPeerFiles files = SomeFiles();
        files.AddFile("/home/user/folder/inner/kept", "kept"u8);
        string[] before = [.. files.Paths];
        var options = new SftpServerPeerOptions
        {
            Script = request =>
                request.Type switch
                {
                    SftpMessageType.RmDir when code is { } said => request.Refuse(said),
                    SftpMessageType.LStat when codeOfLook is { } said => request.Refuse(said),
                    _ => null,
                },
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        SftpException refused = await Assert.ThrowsAsync<SftpException>(() =>
            isDirectory ? pair.Client.DeleteDirectoryAsync(path, Token) : pair.Client.DeleteFileAsync(path, Token)
        );
        Assert.Equal(expected, refused.Reason);
        Assert.Equal(path, refused.Path);
        Assert.Equal(before, files.Paths.ToArray());
    }

    // The protocol has no number for a name that is taken, so a look tells it apart, and that sees a link that leads nowhere.
    [Theory(Timeout = 30_000)]
    [InlineData(SftpFileType.File, SftpServerHabits.None)]
    [InlineData(SftpFileType.Directory, SftpServerHabits.None)]
    [InlineData(SftpFileType.SymbolicLink, SftpServerHabits.None)]
    [InlineData(SftpFileType.File, SftpServerHabits.NoPermissions)]
    [InlineData(SftpFileType.File, SftpServerHabits.CodesAboveEight)]
    [InlineData(SftpFileType.SymbolicLink, SftpServerHabits.CodesAboveEight)]
    public async Task A_link_does_not_get_a_name_that_is_taken(SftpFileType type, SftpServerHabits habits)
    {
        SftpPeerFiles files = SomeFiles();
        files.Add("/home/user/taken", type);
        string[] before = [.. files.Paths];
        await using SftpPair pair = await SftpPair.OpenAsync(files, new SftpServerPeerOptions { Habits = habits });
        foreach (bool isHard in new[] { false, true })
        {
            SftpException taken = await Assert.ThrowsAsync<SftpException>(() =>
                MakeLinkAsync(pair.Client, isHard, "taken", "file")
            );
            Assert.Equal(SftpError.FileAlreadyExists, taken.Reason);
            Assert.Equal("taken", taken.Path);
        }

        Assert.Equal(before, files.Paths.ToArray());
        Assert.Equal(type, files.Find("taken")?.Type);
    }

    [Theory(Timeout = 30_000)]
    [InlineData("none/link", null, null, SftpError.NoSuchFile)]
    [InlineData("file/link", null, null, SftpError.NoSuchFile)]
    [InlineData("locked/link", null, null, SftpError.PermissionDenied)]
    // A failure that has nothing to do with the name, and one where nobody may look.
    [InlineData("free", SftpError.Failure, null, SftpError.Failure)]
    [InlineData("file", SftpError.Failure, SftpError.PermissionDenied, SftpError.Failure)]
    [InlineData("file", SftpError.PermissionDenied, null, SftpError.PermissionDenied)]
    public async Task A_link_that_cannot_be_made_is_refused_as_the_server_said(
        string path,
        SftpError? code,
        SftpError? codeOfLook,
        SftpError expected
    )
    {
        SftpPeerFiles files = SomeFiles();
        string[] before = [.. files.Paths];
        var options = new SftpServerPeerOptions
        {
            Script = request =>
                request.Type switch
                {
                    SftpMessageType.SymLink or SftpMessageType.Extended when code is { } said && !SftpFace.IsOpening(request) =>
                        request.Refuse(said, "the disk is full"),
                    SftpMessageType.LStat when codeOfLook is { } said => request.Refuse(said),
                    _ => null,
                },
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        foreach (bool isHard in new[] { false, true })
        {
            SftpException refused = await Assert.ThrowsAsync<SftpException>(() =>
                MakeLinkAsync(pair.Client, isHard, path, "folder/a")
            );
            Assert.Equal(expected, refused.Reason);
            Assert.Equal(path, refused.Path);
            Assert.Equal(code is null, !refused.Message.Contains("the disk is full", StringComparison.Ordinal));
        }

        Assert.Equal(before, files.Paths.ToArray());
    }

    // No number for this either, and servers in use say this and that. So what is there decides, and it stays as it was.
    [Theory(Timeout = 30_000)]
    [InlineData("folder", true)]
    [InlineData("link", true)]
    [InlineData("file", false)]
    [InlineData("other", false)]
    public async Task A_directory_that_is_there_already_is_no_failure_and_anything_else_is_one(string path, bool isDirectory)
    {
        SftpPeerFiles files = SomeFiles();
        string[] before = [.. files.Paths];
        SftpAttributes? folder = files.Find("folder");
        SftpServerHabits[] habits =
        [
            SftpServerHabits.None,
            SftpServerHabits.CodesAboveEight,
            SftpServerHabits.NoPermissions,
            SftpServerHabits.IgnoresPermissions,
        ];
        SftpError?[] codes = [null, SftpError.PermissionDenied, SftpError.OperationUnsupported];
        List<string> wrong = [];
        foreach (SftpServerHabits habit in habits)
        {
            foreach (SftpError? code in codes)
            {
                var options = new SftpServerPeerOptions
                {
                    Habits = habit,
                    Script = request => request.Type == SftpMessageType.MkDir && code is { } said ? request.Refuse(said) : null,
                };
                await using SftpPair pair = await SftpPair.OpenAsync(files, options);
                foreach (UnixFileMode? permissions in new UnixFileMode?[] { null, UnixFileMode.UserRead })
                {
                    bool? created = null;
                    Exception? thrown = await Record.ExceptionAsync(async () =>
                        created = await pair.Client.CreateDirectoryAsync(path, permissions, Token)
                    );
                    bool isRight = isDirectory
                        ? created == false
                        : thrown is SftpException { Reason: SftpError.FileAlreadyExists } taken && taken.Path == path;
                    if (!isRight)
                    {
                        wrong.Add($"{habit}, {code}, {permissions}: {created}, {thrown?.ToString() ?? "nothing"}");
                    }
                }

                // An answer behind everything that was asked for, a CLOSE included.
                await pair.Client.GetRealPathAsync(".", Token);
                if (pair.Peer.OpenHandles != 0)
                {
                    wrong.Add($"{habit}, {code}: {pair.Peer.OpenHandles} directories are open.");
                }
            }
        }

        Assert.Empty(wrong);
        Assert.Equal(before, files.Paths.ToArray());
        Assert.Equal(folder, files.Find("folder"));
    }

    [Theory(Timeout = 30_000)]
    [InlineData("none/new", SftpError.NoSuchFile)]
    [InlineData("file/new", SftpError.NoSuchFile)]
    [InlineData("locked/new", SftpError.PermissionDenied)]
    // The name is taken, but nothing is there that could be the directory.
    [InlineData("lost", SftpError.Failure)]
    public async Task A_directory_that_cannot_be_made_is_refused_as_the_server_said(string path, SftpError reason)
    {
        SftpPeerFiles files = SomeFiles();
        string[] before = [.. files.Paths];
        await using SftpPair pair = await SftpPair.OpenAsync(files);
        foreach (UnixFileMode? permissions in new UnixFileMode?[] { null, UnixFileMode.UserRead })
        {
            SftpException refused = await Assert.ThrowsAsync<SftpException>(() =>
                pair.Client.CreateDirectoryAsync(path, permissions, Token)
            );
            Assert.Equal(reason, refused.Reason);
            Assert.Equal(path, refused.Path);
            Assert.Contains("create the directory", refused.Message, StringComparison.Ordinal);
        }

        Assert.Equal(before, files.Paths.ToArray());
    }

    // It is there then, and open to more people than its maker wanted, so this cannot pass for a success.
    [Fact(Timeout = 30_000)]
    public async Task A_new_directory_that_stays_open_to_more_people_is_a_failure()
    {
        var files = new SftpPeerFiles();
        var options = new SftpServerPeerOptions
        {
            Habits = SftpServerHabits.IgnoresPermissions,
            Script = static request =>
                request.Type == SftpMessageType.SetStat ? request.Refuse(SftpError.PermissionDenied) : null,
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        SftpException refused = await Assert.ThrowsAsync<SftpException>(() =>
            pair.Client.CreateDirectoryAsync("new", UnixFileMode.UserRead | UnixFileMode.UserExecute, Token)
        );
        Assert.Equal(SftpError.PermissionDenied, refused.Reason);
        Assert.Contains("permissions", refused.Message, StringComparison.Ordinal);
        Assert.Equal(SftpFileType.Directory, files.Find("new")?.Type);
    }

    [Theory(Timeout = 30_000)]
    [InlineData("none", SftpError.NoSuchFile)]
    [InlineData("file", SftpError.NoSuchFile)]
    [InlineData("lost", SftpError.NoSuchFile)]
    [InlineData("closed", SftpError.PermissionDenied)]
    public async Task What_cannot_be_listed_is_refused_as_the_server_said(string path, SftpError reason)
    {
        SftpPeerFiles files = SomeFiles();
        files.AddDirectory("/home/user/closed", UnixFileMode.None);
        await using SftpPair pair = await SftpPair.OpenAsync(files);
        SftpException refused = await Assert.ThrowsAsync<SftpException>(() => pair.Client.NamesAsync(path));
        Assert.Equal(reason, refused.Reason);
        Assert.Equal(path, refused.Path);
        Assert.Equal([$"OpenDir {path}"], pair.Asked);
    }

    // OpenSSH has another number for what is no link.
    [Theory(Timeout = 30_000)]
    [InlineData("none", SftpError.NoSuchFile)]
    [InlineData("file", SftpError.BadMessage)]
    [InlineData("folder", SftpError.BadMessage)]
    public async Task What_is_no_link_cannot_be_read_as_one(string path, SftpError reason)
    {
        await using SftpPair pair = await SftpPair.OpenAsync(SomeFiles());
        SftpException refused = await Assert.ThrowsAsync<SftpException>(() => pair.Client.ReadSymbolicLinkAsync(path, Token));
        Assert.Equal(reason, refused.Reason);
        Assert.Equal(path, refused.Path);
    }

    // The breach goes to whoever asked, faults Completion and is what everybody gets from then on.
    [Fact(Timeout = 30_000)]
    public async Task What_is_no_answer_ends_the_client()
    {
        byte[] oneTooFew = [0, 0, 0, 0, 0, 0, 0, 0];
        byte[] oneTooMany = [0, 0, 0, 8, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];
        (string What, SftpMessageType Asked, Func<uint, byte[]> Answer, Func<SftpClient, Task> Call)[] rows =
        [
            ("a listing that succeeds", SftpMessageType.ReadDir, Success, ListAsync),
            ("more names than bytes", SftpMessageType.ReadDir, id => Raw(SftpMessageType.Name, id, [0, 0, 1, 0]), ListAsync),
            (
                "half a name",
                SftpMessageType.ReadDir,
                id => Raw(SftpMessageType.Name, id, [0, 0, 0, 1, 0, 0, 0, 9, 65]),
                ListAsync
            ),
            ("a listing as data", SftpMessageType.ReadDir, id => SftpPeerMessages.Data(id, "a"u8), ListAsync),
            ("a handle of 257 bytes", SftpMessageType.OpenDir, id => SftpPeerMessages.Handle(id, new byte[257]), ListAsync),
            ("a directory that succeeds", SftpMessageType.OpenDir, Success, ListAsync),
            ("no path", SftpMessageType.RealPath, id => SftpPeerMessages.Names(id), RealPathAsync),
            (
                "two paths",
                SftpMessageType.RealPath,
                id => SftpPeerMessages.Names(id, new SftpPeerName("/a"), new SftpPeerName("/b")),
                RealPathAsync
            ),
            ("a path that succeeds", SftpMessageType.RealPath, Success, RealPathAsync),
            ("attributes that succeed", SftpMessageType.Stat, Success, StatAsync),
            ("half of the attributes", SftpMessageType.Stat, id => Raw(SftpMessageType.Attributes, id, [0, 0, 0, 4]), StatAsync),
            ("a refusal without a number", SftpMessageType.Stat, id => Raw(SftpMessageType.Status, id, []), StatAsync),
            ("attributes of a delete", SftpMessageType.Remove, id => SftpPeerMessages.Attributes(id, new()), DeleteAsync),
            ("half a volume", SftpMessageType.Extended, id => Raw(SftpMessageType.ExtendedReply, id, new byte[80]), VolumeAsync),
            ("a user too few", SftpMessageType.Extended, id => Raw(SftpMessageType.ExtendedReply, id, oneTooFew), OwnersAsync),
            ("a user too many", SftpMessageType.Extended, id => Raw(SftpMessageType.ExtendedReply, id, oneTooMany), OwnersAsync),
        ];
        List<string> wrong = [];
        foreach ((string what, SftpMessageType asked, Func<uint, byte[]> answer, Func<SftpClient, Task> call) in rows)
        {
            var options = new SftpServerPeerOptions
            {
                Script = request =>
                    request.Type == asked && !SftpFace.IsOpening(request) ? new SftpPeerAnswer(answer(request.Id)) : null,
            };
            await using SftpPair pair = await SftpPair.OpenAsync(new SftpPeerFiles(), options);
            Exception? thrown = await Record.ExceptionAsync(() => call(pair.Client));
            Exception? ended = await Record.ExceptionAsync(() => pair.Client.Completion.WaitAsync(Token));
            Exception? later = await Record.ExceptionAsync(() => pair.Client.DeleteDirectoryAsync("a", Token));
            if (
                thrown is not RemoteProtocolException { IsTransient: false }
                || !ReferenceEquals(thrown, ended)
                || !ReferenceEquals(thrown, later)
            )
            {
                wrong.Add($"{what}: {thrown?.ToString() ?? "nothing"}, then {ended?.Message}, then {later?.Message}");
            }
        }

        Assert.Empty(wrong);

        static byte[] Success(uint id) => SftpPeerMessages.Status(id, SftpError.None);

        static byte[] Raw(SftpMessageType type, uint id, byte[] body) => SftpPeerMessages.Message(type, id, body);

        static Task<string[]> ListAsync(SftpClient client) => client.NamesAsync(".");

        static Task<string> RealPathAsync(SftpClient client) => client.GetRealPathAsync(".", Token);

        static Task<SftpAttributes> StatAsync(SftpClient client) => client.GetAttributesAsync(".", cancellationToken: Token);

        static Task<bool> DeleteAsync(SftpClient client) => client.DeleteFileAsync("a", Token);

        static Task<SftpVolume?> VolumeAsync(SftpClient client) => client.TryGetVolumeAsync(".", Token);

        static Task<SftpOwnerNames?> OwnersAsync(SftpClient client) => client.TryGetOwnerNamesAsync([1000], [], Token);
    }

    private static Task MakeLinkAsync(SftpClient client, bool isHard, string path, string target) =>
        isHard ? client.CreateHardLinkAsync(path, target, Token) : client.CreateSymbolicLinkAsync(path, target, Token);

    // folder/a, a file, links to the two and to nothing, and a directory in which nothing can be made.
    private static SftpPeerFiles SomeFiles()
    {
        var files = new SftpPeerFiles();
        files.AddFile("/home/user/folder/a", "a"u8);
        files.AddFile("/home/user/file", "file"u8);
        files.AddLink("/home/user/link", "folder");
        files.AddLink("/home/user/other", "file");
        files.AddLink("/home/user/lost", "nowhere");
        files.AddDirectory("/home/user/locked", NoWriting);
        return files;
    }
}
