using System.Globalization;
using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Sftp;
using Darkraise.Remote.Sftp.Protocol;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Connections;

namespace Darkraise.Tests.Remote.Sftp;

// Listings, attributes, directories, links and paths, over a server that does what it is asked.
internal sealed class SftpClientBrowsingTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // OpenSSH's server sends a hundred names at a time, so these take several answers.
    [Theory(Timeout = 30_000)]
    [InlineData(SftpServerHabits.None)]
    [InlineData(SftpServerHabits.AnswersOvertake)]
    [InlineData(SftpServerHabits.NoPermissions)]
    public async Task A_listing_has_every_name_once_and_no_dots(SftpServerHabits habits)
    {
        var files = new SftpPeerFiles();
        string[] expected = [.. Enumerable.Range(0, 450).Select(i => i.ToString("D4", CultureInfo.InvariantCulture))];
        foreach (string name in expected)
        {
            files.AddFile($"/home/user/folder/{name}", "x"u8);
        }

        files.AddDirectory("/home/user/empty");
        await using SftpPair pair = await SftpPair.OpenAsync(files, new SftpServerPeerOptions { Habits = habits });
        string[] names = await pair.Client.NamesAsync("folder");
        Assert.Equal(expected, names.Order(StringComparer.Ordinal).ToArray());
        Assert.Empty(await pair.Client.NamesAsync("empty"));
        Assert.Equal(new[] { "empty", "folder" }, (await pair.Client.NamesAsync(".")).Order(StringComparer.Ordinal).ToArray());
    }

    [Fact(Timeout = 30_000)]
    public async Task An_entry_says_what_the_server_knows_of_it()
    {
        var time = new DateTimeOffset(2025, 6, 7, 8, 9, 10, TimeSpan.Zero);
        var files = new SftpPeerFiles();
        files.AddFile("/home/user/folder/file", "hello"u8, Mode("0640"), time);
        files.AddDirectory("/home/user/folder/directory", Mode("0700"));
        files.AddLink("/home/user/folder/link", "file");
        await using SftpPair pair = await SftpPair.OpenAsync(files);
        var entries = new Dictionary<string, SftpEntry>(StringComparer.Ordinal);
        await foreach (SftpEntry entry in pair.Client.EnumerateAsync("folder", Token))
        {
            entries.Add(entry.Name, entry);
        }

        Assert.Equal(3, entries.Count);
        SftpEntry file = entries["file"];
        Assert.Equal("folder/file", file.Path);
        Assert.Equal(SftpFileType.File, file.Attributes.Type);
        Assert.Equal(5L, file.Attributes.Length);
        Assert.Equal(Mode("0640"), file.Attributes.Permissions);
        Assert.Equal(time, file.Attributes.LastWriteTime);
        Assert.Equal(SftpFileType.Directory, entries["directory"].Attributes.Type);
        // The link's own, not those of the file it leads to.
        Assert.Equal(SftpFileType.SymbolicLink, entries["link"].Attributes.Type);
    }

    // In the server's order, and at its end or at an answer without names, whichever comes.
    [Theory(Timeout = 30_000)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_listing_comes_in_the_server_s_order(bool endsEmpty)
    {
        SftpServerPeerOptions options = Listing(endsEmpty, ["b", ".", "a"], ["..", "c", "B"]);
        await using SftpPair pair = await SftpPair.OpenAsync(new SftpPeerFiles(), options);
        Assert.Equal(new[] { "b", "a", "c", "B" }, await pair.Client.NamesAsync("."));
    }

    // The first answer is held back until the second request has been answered, so both are open at a time, and the second
    // answer overtakes. The order is that of the requests all the same.
    [Fact(Timeout = 30_000)]
    public async Task Two_requests_are_open_at_a_time_and_count_in_their_order()
    {
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int asked = 0;
        var options = new SftpServerPeerOptions
        {
            Script = request =>
            {
                if (request.Type != SftpMessageType.ReadDir)
                {
                    return null;
                }

                switch (++asked)
                {
                    case 1:
                        return request.Names("a", "b") with { After = held.Task };
                    case 2:
                        second.SetResult();
                        return request.Names("c", "d");
                    default:
                        return request.Refuse(SftpError.EndOfFile);
                }
            },
        };
        await using SftpPair pair = await SftpPair.OpenAsync(new SftpPeerFiles(), options);
        Task<string[]> listed = pair.Client.NamesAsync(".");
        await second.Task.WaitAsync(Token);
        Assert.Equal("/home/user", await pair.Client.GetRealPathAsync(".", Token));
        Assert.False(listed.IsCompleted);
        held.SetResult();
        Assert.Equal(new[] { "a", "b", "c", "d" }, await listed.WaitAsync(Token));
    }

    [Theory(Timeout = 30_000)]
    [InlineData("read to its end", null)]
    [InlineData("left at the first entry", null)]
    [InlineData("the loop throws", typeof(InvalidOperationException))]
    [InlineData("cancelled in the loop", typeof(OperationCanceledException))]
    [InlineData("refused on the way", typeof(SftpException))]
    public async Task However_a_listing_ends_its_directory_is_closed(string how, Type? expected)
    {
        var files = new SftpPeerFiles();
        for (int i = 0; i < 250; i++)
        {
            files.AddFile(string.Create(CultureInfo.InvariantCulture, $"/home/user/folder/{i}"), "x"u8);
        }

        int asked = 0;
        var options = new SftpServerPeerOptions
        {
            Script = request =>
                how == "refused on the way" && request.Type == SftpMessageType.ReadDir && ++asked == 2
                    ? request.Refuse(SftpError.PermissionDenied)
                    : null,
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        using var cancelling = CancellationTokenSource.CreateLinkedTokenSource(Token);
        int count = 0;
        Exception? thrown = await Record.ExceptionAsync(async () =>
        {
            await foreach (SftpEntry entry in pair.Client.EnumerateAsync("folder", cancelling.Token))
            {
                count++;
                switch (how)
                {
                    case "left at the first entry":
                        return;
                    case "the loop throws":
                        throw new InvalidOperationException(entry.Name);
                    case "cancelled in the loop":
                        await cancelling.CancelAsync();
                        break;
                }
            }
        });
        if (expected is null)
        {
            Assert.Null(thrown);
        }
        else
        {
            Assert.True(expected.IsInstanceOfType(thrown), thrown?.ToString());
        }

        bool isWhole = how == "read to its end";
        Assert.InRange(count, isWhole ? 250 : 1, isWhole ? 250 : 249);
        // The server does what it is asked in order, so the CLOSE lies behind it when it answers this.
        Assert.Equal("/home/user", await pair.Client.GetRealPathAsync(".", Token));
        Assert.Equal(0, pair.Peer.OpenHandles);
        Assert.Single(pair.Peer.Requests, request => request.Type == SftpMessageType.Close);
    }

    // The directory is open, and the server has no names yet: both requests wait for it, or with one place the second waits for
    // the first. Nobody waits for either of them after the cancel, and the directory is closed before they are answered.
    [Theory(Timeout = 30_000)]
    [InlineData(2_048, 2)]
    [InlineData(1, 1)]
    public async Task A_listing_that_waits_for_names_is_cancelled_at_once(int places, int requests)
    {
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var waits = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int asked = 0;
        var options = new SftpServerPeerOptions
        {
            Script = request =>
            {
                if (request.Type != SftpMessageType.ReadDir)
                {
                    return null;
                }

                if (++asked == requests)
                {
                    waits.SetResult();
                }

                return request.Names("late") with
                {
                    After = held.Task,
                };
            },
        };
        SftpSessionSettings settings = SftpFace.Settings(limits: new RemoteLimits { MaxSftpRequests = places });
        await using SftpPair pair = await SftpPair.OpenAsync(new SftpPeerFiles(), options, settings);
        using var cancelling = CancellationTokenSource.CreateLinkedTokenSource(Token);
        Task<string[]> listed = pair.Client.NamesAsync(".", cancelling.Token);
        await waits.Task.WaitAsync(Token);
        Assert.Equal(1, pair.Peer.OpenHandles);
        await cancelling.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => listed.WaitAsync(Token));
        // The server works on the thread that asks it, so it has seen the CLOSE by now.
        Assert.Equal(0, pair.Peer.OpenHandles);

        held.SetResult();
        Assert.Equal("/home/user", await pair.Client.GetRealPathAsync(".", Token));
        Assert.Equal(requests, asked);
        Assert.False(pair.Client.Completion.IsCompleted);
    }

    [Theory(Timeout = 30_000)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_listing_that_waits_for_names_ends_with_the_client_and_with_the_session(bool isDisposed)
    {
        var waits = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int asked = 0;
        var options = new SftpServerPeerOptions
        {
            Script = request =>
            {
                if (request.Type != SftpMessageType.ReadDir)
                {
                    return null;
                }

                if (++asked == 2)
                {
                    waits.SetResult();
                }

                return new SftpPeerAnswer();
            },
        };
        await using SftpPair pair = await SftpPair.OpenAsync(new SftpPeerFiles(), options);
        Task<string[]> listed = pair.Client.NamesAsync(".");
        await waits.Task.WaitAsync(Token);
        if (isDisposed)
        {
            await pair.Client.DisposeAsync();
            await Assert.ThrowsAsync<ObjectDisposedException>(() => listed.WaitAsync(Token));
        }
        else
        {
            var cause = new RemoteConnectionException("The cable was cut.", isTransient: false);
            pair.Peer.End(cause);
            Assert.Same(cause, await Record.ExceptionAsync(() => listed.WaitAsync(Token)));
        }
    }

    // One request at a time leaves no room for the second one ahead, which must not wait for a place that it holds itself.
    [Fact(Timeout = 30_000)]
    public async Task One_place_is_enough_for_a_listing()
    {
        var files = new SftpPeerFiles();
        for (int i = 0; i < 250; i++)
        {
            files.AddFile(string.Create(CultureInfo.InvariantCulture, $"/home/user/folder/{i}"), "x"u8);
        }

        SftpSessionSettings settings = SftpFace.Settings(limits: new RemoteLimits { MaxSftpRequests = 1 });
        await using SftpPair pair = await SftpPair.OpenAsync(files, settings: settings);
        string[] names = await pair.Client.NamesAsync("folder");
        Assert.Equal(250, names.Length);
        Assert.Equal("/home/user", await pair.Client.GetRealPathAsync(".", Token));
        Assert.Equal(0, pair.Peer.OpenHandles);
    }

    [Fact(Timeout = 30_000)]
    public async Task A_listing_that_nobody_reads_asks_for_nothing_and_each_reading_asks_anew()
    {
        var files = new SftpPeerFiles();
        files.AddFile("/home/user/a", "a"u8);
        await using SftpPair pair = await SftpPair.OpenAsync(files);
        IAsyncEnumerable<SftpEntry> listing = pair.Client.EnumerateAsync(".", Token);
        Assert.Empty(pair.Asked);
        for (int i = 1; i < 3; i++)
        {
            files.AddFile(string.Create(CultureInfo.InvariantCulture, $"/home/user/{i}"), "b"u8);
            int count = 0;
            await foreach (SftpEntry entry in listing)
            {
                count++;
            }

            Assert.Equal(1 + i, count);
        }
    }

    // The limit is the listing's own: what came before it is there, and the client goes on.
    [Fact(Timeout = 30_000)]
    public async Task A_listing_beyond_its_limit_ends_alone()
    {
        var files = new SftpPeerFiles();
        for (int i = 0; i < 300; i++)
        {
            files.AddFile(string.Create(CultureInfo.InvariantCulture, $"/home/user/folder/{i}"), "x"u8);
        }

        var logger = new RecordingLogger();
        SftpSessionSettings settings = SftpFace.Settings(logger, new RemoteLimits { MaxDirectoryEntries = 150 });
        await using SftpPair pair = await SftpPair.OpenAsync(files, settings: settings);
        int count = 0;
        RemoteProtocolException passed = await Assert.ThrowsAsync<RemoteProtocolException>(async () =>
        {
            await foreach (SftpEntry entry in pair.Client.EnumerateAsync("folder", Token))
            {
                count++;
            }
        });
        Assert.InRange(count, 1, 150);
        Assert.Contains(nameof(RemoteLimits.MaxDirectoryEntries), passed.Message, StringComparison.Ordinal);
        Assert.Equal(settings.Endpoint, passed.Endpoint);
        string warning = Assert.Single(Warnings(logger));
        Assert.Contains(nameof(RemoteLimits.MaxDirectoryEntries), warning, StringComparison.Ordinal);

        Assert.Equal(["folder"], await pair.Client.NamesAsync("."));
        // The server does what it is asked in order, so both CLOSE lie behind it when it answers this.
        Assert.Equal("/home/user", await pair.Client.GetRealPathAsync(".", Token));
        Assert.Equal(0, pair.Peer.OpenHandles);
        Assert.False(pair.Client.Completion.IsCompleted);
    }

    // A server that lists for ever, and only names that are left out: they count all the same, or the call would never end.
    [Fact(Timeout = 30_000)]
    public async Task Names_that_are_left_out_count_for_the_limit()
    {
        var options = new SftpServerPeerOptions
        {
            Script = static request => request.Type == SftpMessageType.ReadDir ? request.Names(".", "a/b") : null,
        };
        SftpSessionSettings settings = SftpFace.Settings(limits: new RemoteLimits { MaxDirectoryEntries = 1_000 });
        await using SftpPair pair = await SftpPair.OpenAsync(new SftpPeerFiles(), options, settings);
        await Assert.ThrowsAsync<RemoteProtocolException>(() => pair.Client.NamesAsync("."));
        Assert.InRange(pair.Peer.Requests.Count(request => request.Type == SftpMessageType.ReadDir), 500, 510);
    }

    // None of these is the name of a file in the directory, and one that led out of it could end up in somebody's path.
    [Fact(Timeout = 30_000)]
    public async Task Names_that_no_file_has_are_left_out_with_one_warning()
    {
        string longest = new('n', 1_024);
        SftpServerPeerOptions options = Listing(
            false,
            [".", "../\u001Bup", "", "good"],
            ["a\0b", "/etc/passwd", longest, longest + "n", ".."]
        );
        var logger = new RecordingLogger();
        await using SftpPair pair = await SftpPair.OpenAsync(new SftpPeerFiles(), options, SftpFace.Settings(logger));
        Assert.Equal(new[] { "good", longest }, await pair.Client.NamesAsync("."));
        string warning = Assert.Single(Warnings(logger));
        Assert.Contains("5", warning, StringComparison.Ordinal);
        Assert.Contains(@"../\u001Bup", warning, StringComparison.Ordinal);

        // The answers are used up, and a listing without such names warns of nothing.
        Assert.Empty(await pair.Client.NamesAsync("."));
        Assert.Single(Warnings(logger));
    }

    // Bytes that are no UTF-8, both forms of one letter, and what a terminal, a shell or Windows would take for something else.
    [Fact(Timeout = 30_000)]
    public async Task Every_listed_name_can_be_used_as_it_is()
    {
        string[] names =
        [
            "\uDCFF\uDC80",
            "caf\uDCE9",
            "caf\u00E9",
            "cafe\u0301",
            " ",
            "a\nb",
            "\u001B[2J",
            "\u202Egnp.exe",
            "~",
            "-rf",
            "*",
            "a\\b",
            "C:x",
            "NUL",
            "\U0001F600",
            new('n', 255),
        ];
        var files = new SftpPeerFiles();
        files.AddDirectory("/home/user/folder");
        foreach (string name in names)
        {
            files.AddFile($"/home/user/folder/{name}", "hello"u8);
        }

        await using SftpPair pair = await SftpPair.OpenAsync(files);
        SftpClient client = pair.Client;
        List<SftpEntry> entries = [];
        await foreach (SftpEntry entry in client.EnumerateAsync("folder", Token))
        {
            entries.Add(entry);
        }

        Assert.Equal(
            names.Order(StringComparer.Ordinal).ToArray(),
            entries.Select(entry => entry.Name).Order(StringComparer.Ordinal).ToArray()
        );
        List<string> wrong = [];
        foreach (SftpEntry entry in entries)
        {
            string whole = $"/home/user/folder/{entry.Name}";
            bool isRight = (await client.TryGetAttributesAsync(entry.Path, cancellationToken: Token))?.Length == 5;
            await client.RenameAsync(entry.Path, "folder/moved", cancellationToken: Token);
            isRight &= files.Find(whole) is null;
            await client.RenameAsync("folder/moved", entry.Path, cancellationToken: Token);
            isRight &= files.Find(whole) is not null;
            isRight &= await client.DeleteFileAsync(entry.Path, Token);
            if (!isRight)
            {
                wrong.Add(RemoteText.Escape(entry.Name));
            }
        }

        Assert.Empty(wrong);
        Assert.Equal(["/home/user/folder"], files.Paths.ToArray());
    }

    [Fact(Timeout = 30_000)]
    public async Task Attributes_are_those_of_what_a_link_leads_to_or_its_own()
    {
        var time = new DateTimeOffset(2025, 6, 7, 8, 9, 10, TimeSpan.Zero);
        var files = new SftpPeerFiles();
        files.AddFile("/home/user/a", "hello"u8, Mode("0640"), time);
        files.AddLink("/home/user/link", "a");
        files.AddLink("/home/user/lost", "nowhere");
        await using SftpPair pair = await SftpPair.OpenAsync(files);
        SftpClient client = pair.Client;
        SftpAttributes file = await client.GetAttributesAsync("a", cancellationToken: Token);
        Assert.Equal(SftpFileType.File, file.Type);
        Assert.Equal(5L, file.Length);
        Assert.Equal(Mode("0640"), file.Permissions);
        Assert.Equal(time, file.LastWriteTime);
        Assert.Equal(file, await client.GetAttributesAsync("a", followLinks: false, Token));
        Assert.Equal(file, await client.GetAttributesAsync("link", cancellationToken: Token));
        Assert.Equal(file, await client.TryGetAttributesAsync("link", cancellationToken: Token));
        Assert.Equal(SftpFileType.SymbolicLink, (await client.GetAttributesAsync("link", followLinks: false, Token)).Type);
        Assert.Equal(SftpFileType.SymbolicLink, (await client.TryGetAttributesAsync("lost", followLinks: false, Token))?.Type);
        Assert.Equal(SftpFileType.Directory, (await client.GetAttributesAsync(".", cancellationToken: Token)).Type);

        // Nothing there: a link that leads nowhere when it is followed, and a path through a file or a missing directory.
        string[] missing = ["lost", "none", "none/a", "a/b"];
        foreach (string path in missing)
        {
            Assert.Null(await client.TryGetAttributesAsync(path, cancellationToken: Token));
            SftpException refused = await Assert.ThrowsAsync<SftpException>(() =>
                client.GetAttributesAsync(path, cancellationToken: Token)
            );
            Assert.Equal(SftpError.NoSuchFile, refused.Reason);
            Assert.Equal(path, refused.Path);
        }
    }

    [Fact(Timeout = 30_000)]
    public async Task What_a_server_does_not_send_is_null()
    {
        var files = new SftpPeerFiles();
        files.AddFile("/home/user/a", "hello"u8);
        await using SftpPair pair = await SftpPair.OpenAsync(
            files,
            new SftpServerPeerOptions { Habits = SftpServerHabits.NoPermissions }
        );
        SftpAttributes file = await pair.Client.GetAttributesAsync("a", cancellationToken: Token);
        Assert.Equal(SftpFileType.Unknown, file.Type);
        Assert.Null(file.Permissions);
        Assert.Equal(5L, file.Length);

        await using SftpPair silent = await SftpPair.OpenAsync(
            files,
            new SftpServerPeerOptions
            {
                Script = static request =>
                    request.Type == SftpMessageType.Stat
                        ? new SftpPeerAnswer(SftpPeerMessages.Attributes(request.Id, new SftpAttributes()))
                        : null,
            }
        );
        Assert.Equal(new SftpAttributes(), await silent.Client.GetAttributesAsync("a", cancellationToken: Token));
    }

    // What the server gives is what was asked for less its umask. One that passes over the bits is made to take back what goes
    // beyond them, before anybody puts a file in. Without bits the server has its way, and nobody looks.
    [Theory(Timeout = 30_000)]
    [InlineData(null, SftpServerHabits.None, "0755", new[] { "MkDir" })]
    [InlineData("0700", SftpServerHabits.None, "0700", new[] { "MkDir", "LStat" })]
    [InlineData("0777", SftpServerHabits.None, "0755", new[] { "MkDir", "LStat" })]
    [InlineData(null, SftpServerHabits.IgnoresPermissions, "0755", new[] { "MkDir" })]
    [InlineData("0777", SftpServerHabits.IgnoresPermissions, "0755", new[] { "MkDir", "LStat" })]
    [InlineData("0700", SftpServerHabits.IgnoresPermissions, "0700", new[] { "MkDir", "LStat", "SetStat" })]
    [InlineData("0711", SftpServerHabits.IgnoresPermissions, "0711", new[] { "MkDir", "LStat", "SetStat" })]
    [InlineData("0700", SftpServerHabits.NoPermissions, "0700", new[] { "MkDir", "LStat" })]
    public async Task A_new_directory_is_open_to_nobody_it_was_not_asked_for(
        string? asked,
        SftpServerHabits habits,
        string given,
        string[] requests
    )
    {
        var files = new SftpPeerFiles();
        await using SftpPair pair = await SftpPair.OpenAsync(files, new SftpServerPeerOptions { Habits = habits });
        UnixFileMode? permissions = asked is null ? null : Mode(asked);
        Assert.True(await pair.Client.CreateDirectoryAsync("/home/user/new", permissions, Token));
        Assert.Equal(requests.Select(static name => $"{name} /home/user/new").ToArray(), pair.Asked);
        SftpAttributes? made = files.Find("/home/user/new");
        Assert.Equal(SftpFileType.Directory, made?.Type);
        Assert.Equal(Mode(given), made?.Permissions);
    }

    // Somebody replaces the new directory before it is looked at. The bits were meant for it and not for what the link leads to.
    [Fact(Timeout = 30_000)]
    public async Task A_link_in_the_place_of_a_new_directory_gets_no_bits()
    {
        var files = new SftpPeerFiles();
        files.AddFile("/home/user/secret", "secret"u8, Mode("0600"));
        var options = new SftpServerPeerOptions
        {
            Script = request =>
            {
                if (request.Type == SftpMessageType.LStat)
                {
                    files.Remove("/home/user/new");
                    files.AddLink("/home/user/new", "secret");
                }

                return null;
            },
        };
        await using SftpPair pair = await SftpPair.OpenAsync(files, options);
        Assert.True(await pair.Client.CreateDirectoryAsync("/home/user/new", Mode("0700"), Token));
        Assert.Equal(["MkDir /home/user/new", "LStat /home/user/new"], pair.Asked);
        Assert.Equal(Mode("0600"), files.Find("/home/user/secret")?.Permissions);
    }

    // Files and links by the one call, directories by the other. A link goes alone, and what it leads to stays.
    [Fact(Timeout = 30_000)]
    public async Task What_is_deleted_is_gone_and_what_is_not_there_is_no_failure()
    {
        var files = new SftpPeerFiles();
        files.AddFile("/home/user/a", "a"u8);
        files.AddFile("/home/user/kept", "kept"u8);
        files.AddLink("/home/user/link", "kept");
        files.AddLink("/home/user/lost", "nowhere");
        files.AddDirectory("/home/user/folder");
        await using SftpPair pair = await SftpPair.OpenAsync(files);
        string[] others = ["a", "link", "lost"];
        foreach (string path in others)
        {
            Assert.True(await pair.Client.DeleteFileAsync(path, Token));
            Assert.False(await pair.Client.DeleteFileAsync(path, Token));
        }

        Assert.True(await pair.Client.DeleteDirectoryAsync("folder", Token));
        Assert.False(await pair.Client.DeleteDirectoryAsync("folder", Token));
        Assert.False(await pair.Client.DeleteDirectoryAsync("none/folder", Token));
        Assert.Equal(["/home/user/kept"], files.Paths.ToArray());
    }

    // The target is stored as it was given, whatever is there.
    [Theory(Timeout = 30_000)]
    [InlineData("a")]
    [InlineData("../user/none")]
    [InlineData("/etc/passwd")]
    public async Task A_link_leads_where_it_was_told_to(string target)
    {
        var files = new SftpPeerFiles();
        files.AddFile("/home/user/a", "hello"u8);
        await using SftpPair pair = await SftpPair.OpenAsync(files);
        await pair.Client.CreateSymbolicLinkAsync("link", target, Token);
        Assert.Equal(SftpFileType.SymbolicLink, files.Find("/home/user/link")?.Type);
        Assert.Equal(target, await pair.Client.ReadSymbolicLinkAsync("link", Token));
        Assert.Equal(target == "a", await pair.Client.TryGetAttributesAsync("link", cancellationToken: Token) is not null);
    }

    [Fact(Timeout = 30_000)]
    public async Task A_second_name_is_as_good_as_the_first()
    {
        var files = new SftpPeerFiles();
        files.AddFile("/home/user/a", "hello"u8);
        await using SftpPair pair = await SftpPair.OpenAsync(files);
        await pair.Client.CreateHardLinkAsync("b", "a", Token);
        Assert.True(await pair.Client.DeleteFileAsync("a", Token));
        Assert.Equal(["/home/user/b"], files.Paths.ToArray());
        Assert.Equal("hello", Encoding.UTF8.GetString(files.Read("b")));
    }

    [Theory(Timeout = 30_000)]
    [InlineData(".", "/home/user")]
    [InlineData("..", "/home")]
    [InlineData("/", "/")]
    [InlineData("folder/../a", "/home/user/a")]
    [InlineData("link", "/home/user/folder")]
    [InlineData("link/b", "/home/user/folder/b")]
    [InlineData("~", "/home/user")]
    [InlineData("~/", "/home/user")]
    [InlineData("~/link", "/home/user/folder")]
    [InlineData("./~", "/home/user/~")]
    [InlineData("./~root", "/home/user/~root")]
    public async Task A_real_path_is_whole_and_without_links(string path, string expected)
    {
        var files = new SftpPeerFiles();
        files.AddFile("/home/user/a", "a"u8);
        files.AddFile("/home/user/~", "a"u8);
        files.AddFile("/home/user/~root", "a"u8);
        files.AddFile("/home/user/folder/b", "b"u8);
        files.AddLink("/home/user/link", "folder");
        await using SftpPair pair = await SftpPair.OpenAsync(files);
        Assert.Equal(expected, await pair.Client.GetRealPathAsync(path, Token));
        Assert.Equal("RealPath", Assert.Single(pair.Asked).Split(' ')[0]);
    }

    private static UnixFileMode Mode(string octal) => (UnixFileMode)Convert.ToInt32(octal, 8);

    private static string[] Warnings(RecordingLogger logger) =>
        [.. logger.Lines.Where(static line => line.StartsWith("Warning", StringComparison.Ordinal))];

    // A server that gives these answers to the first requests for names, and then the end, in one of its two forms.
    private static SftpServerPeerOptions Listing(bool endsEmpty, params string[][] answers)
    {
        int next = 0;
        return new SftpServerPeerOptions
        {
            Script = request =>
            {
                if (request.Type != SftpMessageType.ReadDir)
                {
                    return null;
                }

                if (next < answers.Length)
                {
                    return request.Names(answers[next++]);
                }

                return endsEmpty ? request.Names() : request.Refuse(SftpError.EndOfFile);
            },
        };
    }
}
