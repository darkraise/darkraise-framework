using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Sftp;
using Darkraise.Remote.Sftp.Protocol;
using Darkraise.Tests.Remote.Connections;

namespace Darkraise.Tests.Remote.Sftp;

// The bodies are those of draft-ietf-secsh-filexfer-02 and, for the extensions, of section 4 of OpenSSH's PROTOCOL.
public sealed class SftpAnswersTests
{
    private const UnixFileMode Mode0644 =
        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead;

    // Every flag of ATTRS: 5 bytes, user 1, group 2, a file with 0644, two times, and two pairs that nobody reads.
    private const string Fields = "0000000000000005" + "0000000100000002" + "000081a4" + "695735a5695735a6";
    private const string Pairs = "00000002" + "00000000000000020102" + "0000000161" + "00000000";
    private const string Everything = "8000000f" + Fields + Pairs;

    private static readonly RemoteEndpoint Endpoint = new("example.org", 22);

    private static readonly SftpHello Plain = new(SftpExtensions.None, 32_768, 32_768, 34_000);

    private static readonly SftpAttributes AllAttributes = new()
    {
        Type = SftpFileType.File,
        Length = 5,
        UserId = 1,
        GroupId = 2,
        Permissions = Mode0644,
        LastAccessTime = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero),
        LastWriteTime = new DateTimeOffset(2026, 1, 2, 3, 4, 6, TimeSpan.Zero),
    };

    [Theory]
    [InlineData("posix-rename@openssh.com", "1", SftpExtensions.PosixRename)]
    [InlineData("statvfs@openssh.com", "2", SftpExtensions.StatVfs)]
    [InlineData("fstatvfs@openssh.com", "2", SftpExtensions.FStatVfs)]
    [InlineData("hardlink@openssh.com", "1", SftpExtensions.HardLink)]
    [InlineData("fsync@openssh.com", "1", SftpExtensions.FSync)]
    [InlineData("lsetstat@openssh.com", "1", SftpExtensions.LSetStat)]
    [InlineData("limits@openssh.com", "1", SftpExtensions.Limits)]
    [InlineData("expand-path@openssh.com", "1", SftpExtensions.ExpandPath)]
    [InlineData("copy-data", "1", SftpExtensions.CopyData)]
    [InlineData("home-directory", "1", SftpExtensions.HomeDirectory)]
    [InlineData("users-groups-by-id@openssh.com", "1", SftpExtensions.UsersGroupsById)]
    public void An_extension_counts_in_the_version_the_module_knows(string name, string version, SftpExtensions extension)
    {
        Assert.Equal(extension, Announced(name, version));
        Assert.Equal(SftpExtensions.None, Announced(name.ToUpperInvariant(), version));
        foreach (string other in new[] { "", "0", "3", "01", "1.0", " " + version, version == "1" ? "2" : "1" })
        {
            Assert.Equal(SftpExtensions.None, Announced(name, other));
            Assert.Equal(extension, Announced(name, other, name, version));
            Assert.Equal(extension, Announced(name, version, name, other));
        }
    }

    [Fact]
    public void Every_extension_is_found_among_others()
    {
        // As OpenSSH's server announces them, and what other servers have before and behind them.
        string known =
            "posix-rename@openssh.com 1 statvfs@openssh.com 2 fstatvfs@openssh.com 2 hardlink@openssh.com 1 fsync@openssh.com 1"
            + " lsetstat@openssh.com 1 limits@openssh.com 1 expand-path@openssh.com 1 copy-data 1 home-directory 1"
            + " users-groups-by-id@openssh.com 1";
        string[] before = ["vendor-id", "\0\0\0\u0001x", "versions", "2,3,4,5,6", "newline", "\r\n"];
        string[] behind = ["check-file", "md5,sha1", "", ""];

        Assert.Equal((SftpExtensions)0x7FF, Announced([.. before, .. known.Split(' '), .. behind]));
        Assert.Equal(SftpExtensions.None, Announced([.. before, .. behind]));
        Assert.Equal(SftpExtensions.None, Announced());
    }

    [Theory]
    [InlineData(0u)]
    [InlineData(2u)]
    [InlineData(4u)]
    [InlineData(6u)]
    [InlineData(uint.MaxValue)]
    public void Another_version_of_the_protocol_is_refused_and_named(uint version)
    {
        RemoteProtocolException refused = Assert.Throws<RemoteProtocolException>(() =>
            SftpAnswers.Version(version, [], RemoteLimits.Default, Endpoint)
        );

        Assert.Contains($"version {version} ", refused.Message, StringComparison.Ordinal);
        Assert.Equal(Endpoint, refused.Endpoint);
    }

    // What a server does not say, or says with 0, is 32 KiB for a READ and a WRITE and 34,000 bytes for a message.
    [Theory]
    [InlineData(0ul, 0ul, 0ul, 32_768, 32_768, 34_000)]
    // OpenSSH's.
    [InlineData(262_144ul, 261_120ul, 261_120ul, 261_120, 261_120, 262_144)]
    // A WRITE has 281 bytes beside its data when its handle has 256.
    [InlineData(0ul, 261_120ul, 261_120ul, 261_120, 33_719, 34_000)]
    [InlineData(40_000ul, 100_000ul, 100_000ul, 100_000, 39_719, 40_000)]
    [InlineData(100_000ul, 0ul, 0ul, 32_768, 32_768, 100_000)]
    [InlineData(1ul, 1ul, 1ul, 512, 512, 34_000)]
    [InlineData(33_999ul, 511ul, 513ul, 512, 513, 34_000)]
    [InlineData(262_145ul, 261_121ul, 261_121ul, 261_120, 261_120, 262_144)]
    [InlineData(ulong.MaxValue, ulong.MaxValue, ulong.MaxValue, 261_120, 261_120, 262_144)]
    public void The_servers_limits_count_between_the_modules_own(
        ulong message,
        ulong read,
        ulong write,
        int maxRead,
        int maxWrite,
        int maxMessage
    )
    {
        SftpHello hello = Plain with { Extensions = SftpExtensions.Limits | SftpExtensions.FSync };

        SftpHello settled = SftpAnswers.Limits(Numbers(message, read, write, 1_019), hello, RemoteLimits.Default, Endpoint);

        Assert.Equal(new SftpHello(hello.Extensions, maxRead, maxWrite, maxMessage), settled);
    }

    [Fact]
    public void The_modules_longest_message_bounds_what_is_asked_of_a_server()
    {
        var least = new RemoteLimits { MaxSftpMessageLength = 34_000 };
        var more = new RemoteLimits { MaxSftpMessageLength = 1_048_576 };
        byte[] boundless = Numbers(ulong.MaxValue, ulong.MaxValue, ulong.MaxValue, ulong.MaxValue);

        Assert.Equal(Plain, SftpAnswers.Version(3, [], RemoteLimits.Default));
        Assert.Equal(Plain, SftpAnswers.Version(3, [], least));
        Assert.Equal(new SftpHello(SftpExtensions.None, 32_976, 32_976, 34_000), SftpAnswers.Limits(boundless, Plain, least));
        Assert.Equal(
            new SftpHello(SftpExtensions.None, 1_047_552, 1_047_552, 1_048_576),
            SftpAnswers.Limits(boundless, Plain, more)
        );
    }

    [Fact]
    public void A_handle_is_kept_as_it_came_up_to_256_bytes()
    {
        byte[] longest = [.. Enumerable.Range(0, 256).Select(value => (byte)value)];

        Assert.Equal(longest, SftpAnswers.Handle(Bytes(longest), Endpoint));
        Assert.Empty(SftpAnswers.Handle(Bytes([]), Endpoint));
        AssertMalformed(() => SftpAnswers.Handle(Bytes(new byte[257]), Endpoint), "257 bytes");
        AssertMalformed(() => SftpAnswers.Handle(Bytes(new byte[100_000]), Endpoint), "100000 bytes");
    }

    [Fact]
    public void The_answer_to_a_question_for_a_path_is_a_NAME_of_one()
    {
        byte[] resolved = Body(buffer =>
        {
            buffer.WriteUInt32(1);
            WriteEntry(buffer, "/home/é"u8, "drwxr-xr-x /home/é"u8, Everything);
        });

        byte[] invalid = [0x61, 0xFF];
        byte[] empty = [];
        Assert.Equal("/home/é", SftpAnswers.Name(resolved, Endpoint));
        Assert.Equal("a\uDCFF", SftpAnswers.Name(Listing(invalid), Endpoint));
        Assert.Equal("", SftpAnswers.Name(Listing(empty), Endpoint));
        AssertMalformed(() => SftpAnswers.Name(Listing(), Endpoint), "0 names");
        AssertMalformed(() => SftpAnswers.Name(Listing(invalid, empty), Endpoint), "2 names");
        AssertMalformed(() => SftpAnswers.Name([0xFF, 0xFF, 0xFF, 0xFF], Endpoint), "4294967295 names");
    }

    [Fact]
    public void Attributes_are_those_that_the_flags_announce()
    {
        DateTimeOffset? access = AllAttributes.LastAccessTime;
        DateTimeOffset? write = AllAttributes.LastWriteTime;

        Assert.Equal(new SftpAttributes(), Attributes("00000000"));
        Assert.Equal(new SftpAttributes { Length = 0x1_0000_0002 }, Attributes("00000001" + "0000000100000002"));
        Assert.Equal(new SftpAttributes { UserId = 7, GroupId = uint.MaxValue }, Attributes("00000002" + "00000007ffffffff"));
        Assert.Equal(
            new SftpAttributes { Type = SftpFileType.File, Permissions = Mode0644 },
            Attributes("00000004" + "000081a4")
        );
        Assert.Equal(
            new SftpAttributes { LastAccessTime = access, LastWriteTime = write },
            Attributes("00000008" + "695735a5695735a6")
        );
        Assert.Equal(new SftpAttributes(), Attributes("80000000" + Pairs));
        Assert.Equal(AllAttributes, Attributes("0000000f" + Fields));
        Assert.Equal(AllAttributes, Attributes(Everything));
        // Bits that the protocol does not define announce nothing.
        Assert.Equal(AllAttributes, Attributes("7fffffff" + Fields));
        Assert.Equal(new SftpAttributes(), Attributes("7ffffff0"));
    }

    // The type bits of st_mode: a pipe, a character device, a directory, a block device, a file, a link, a socket, and two that
    // stand for nothing.
    [Theory]
    [InlineData(0x1000u, SftpFileType.Other)]
    [InlineData(0x2000u, SftpFileType.Other)]
    [InlineData(0x4000u, SftpFileType.Directory)]
    [InlineData(0x6000u, SftpFileType.Other)]
    [InlineData(0x8000u, SftpFileType.File)]
    [InlineData(0xA000u, SftpFileType.SymbolicLink)]
    [InlineData(0xC000u, SftpFileType.Other)]
    [InlineData(0xF000u, SftpFileType.Other)]
    [InlineData(0x0000u, SftpFileType.Other)]
    public void The_type_stands_above_the_twelve_bits_of_the_permissions(uint bits, SftpFileType type)
    {
        foreach (uint above in new[] { 0u, 0xFFFF_0000u })
        {
            byte[] body = Body(buffer =>
            {
                buffer.WriteUInt32(4);
                buffer.WriteUInt32(above | bits | 0xFFF);
            });

            SftpAttributes read = SftpAnswers.Attributes(body, Endpoint);

            Assert.Equal(type, read.Type);
            Assert.Equal((UnixFileMode)0xFFF, read.Permissions);
        }
    }

    [Fact]
    public void A_length_that_no_file_can_have_is_none()
    {
        Assert.Equal(long.MaxValue, Attributes("00000005" + "7fffffffffffffff" + "000081a4").Length);
        foreach (string length in new[] { "8000000000000000", "ffffffffffffffff" })
        {
            SftpAttributes read = Attributes("00000005" + length + "000081a4");
            Assert.Null(read.Length);
            Assert.Equal(SftpFileType.File, read.Type);
        }
    }

    [Fact]
    public void A_time_is_32_bits_without_a_sign()
    {
        SftpAttributes ends = Attributes("00000008" + "00000000" + "ffffffff");

        Assert.Equal(DateTimeOffset.UnixEpoch, ends.LastAccessTime);
        Assert.Equal(new DateTimeOffset(2106, 2, 7, 6, 28, 15, TimeSpan.Zero), ends.LastWriteTime);
    }

    [Fact]
    public void A_listing_gives_its_entries_in_the_servers_order()
    {
        byte[] body = Body(buffer =>
        {
            buffer.WriteUInt32(3);
            WriteEntry(buffer, "b"u8, "-rw-r--r-- b"u8, Everything);
            WriteEntry(buffer, "a"u8, "drwxr-xr-x a"u8, "00000004" + "000041ed");
            WriteEntry(buffer, [0x63, 0xFF], [], "00000000");
        });
        var entries = new List<SftpEntry> { new("/", "earlier", new SftpAttributes()) };

        int arrived = SftpAnswers.Entries(body, "/dir/", entries, new SftpRefusedNames(), Endpoint);

        Assert.Equal(3, arrived);
        Assert.Equal("/earlier /dir/b /dir/a /dir/c\uDCFF", string.Join(' ', entries.Select(entry => entry.Path)));
        Assert.Equal(AllAttributes, entries[1].Attributes);
        Assert.Equal("-rw-r--r-- b", entries[1].LongName);
        Assert.Equal(SftpFileType.Directory, entries[2].Attributes.Type);
        Assert.Equal("drwxr-xr-x a", entries[2].LongName);
        Assert.Equal(new SftpAttributes(), entries[3].Attributes);
        Assert.Equal("", entries[3].LongName);
        Assert.Equal(0, SftpAnswers.Entries(Listing(), "/dir", entries, new SftpRefusedNames(), Endpoint));
        Assert.Equal(4, entries.Count);
    }

    // What is only odd is handed on: whoever makes a local name of it has to look at it.
    [Fact]
    public void A_name_that_no_file_can_have_is_left_out_and_counted()
    {
        string[] impossible = ["a/b", "", "/", "../x", "/etc/passwd", "a\0", "\0", new('n', 1_025), new('é', 513)];
        string[] odd =
        [
            new('n', 1_024),
            new('é', 512),
            "...",
            ".a",
            " ",
            "-rf",
            @"..\x",
            "C:x",
            "NUL",
            "a\n\u001B[31m",
            "\u202Ex",
        ];
        string[] listed = [".", .. impossible, "..", .. odd, "."];
        var refused = new SftpRefusedNames();
        var entries = new List<SftpEntry>();

        byte[] body = Listing([.. listed.Select(name => Encoding.UTF8.GetBytes(name))]);
        int arrived = SftpAnswers.Entries(body, "/dir", entries, refused, Endpoint);

        Assert.Equal(listed.Length, arrived);
        Assert.Equal(odd, entries.Select(entry => entry.Name).ToArray());
        Assert.Equal(impossible.Length, refused.Count);
        Assert.Equal("a/b", refused.First);
    }

    [Fact]
    public void One_line_tells_of_the_names_that_were_left_out()
    {
        var logger = new RecordingLogger();
        var refused = new SftpRefusedNames();
        SftpAnswers.Entries(Listing("."u8.ToArray(), ".."u8.ToArray()), "/dir", [], refused, Endpoint);
        refused.Log(logger, "/dir");
        Assert.Empty(logger.Lines);

        refused.Add("\u001B[31m/etc");
        refused.Add("second/name");
        refused.Log(logger, "/dir\n");
        refused.Log(null, "/dir");

        string line = Assert.Single(logger.Lines);
        Assert.StartsWith("Warning: ", line, StringComparison.Ordinal);
        Assert.Contains(@"""/dir\n""", line, StringComparison.Ordinal);
        Assert.Contains(@" 2, the first of them ""\u001B[31m/etc""", line, StringComparison.Ordinal);
        Assert.DoesNotContain("second", line, StringComparison.Ordinal);
    }

    // The rest of a character that was cut through would come out as bytes that are none.
    [Theory]
    [InlineData("x")]
    [InlineData("é")]
    [InlineData("€")]
    [InlineData("😀")]
    public void A_long_name_is_cut_behind_1024_bytes_and_never_inside_a_character(string character)
    {
        int size = Encoding.UTF8.GetByteCount(character);
        for (int before = 1_024 - size - 1; before <= 1_024; before++)
        {
            string head = new('-', before);
            int rest = 1_024 - before - size;
            string expected = rest < 0 ? head : head + character + new string('=', rest);

            string line = head + character + new string('=', 100);
            Assert.Equal(expected, LongNameOf(Encoding.UTF8.GetBytes(line)));
            Assert.Equal(expected, LongNameOf(Encoding.UTF8.GetBytes(expected)));
        }
    }

    [Fact]
    public void A_long_name_without_a_character_is_cut_all_the_same()
    {
        byte[] line = new byte[100_000];
        line.AsSpan().Fill(0x80);

        Assert.InRange(LongNameOf(line).Length, 1_021, 1_024);
    }

    // An entry of a NAME has 12 bytes at least, a pair in ATTRS 8.
    [Fact]
    public void A_count_is_held_against_the_bytes_that_are_there()
    {
        string entry = "00000000" + "00000000" + "00000000";
        string pair = "00000000" + "00000000";
        Assert.Equal(1, Entries("00000001" + entry));
        Assert.Equal(2, Entries("00000002" + entry + entry));
        Assert.Equal(new SftpAttributes(), Attributes("80000000" + "00000001" + pair));

        long allocated = AllocatedBytes.Of(() =>
        {
            AssertMalformed(() => Entries("00000002" + entry), "2 items in 12 bytes");
            AssertMalformed(() => Entries("ffffffff" + entry), "4294967295 items in 12 bytes");
            AssertMalformed(() => Attributes("80000000" + "00000002" + pair), "2 items in 8 bytes");
            AssertMalformed(() => Attributes("80000000" + "ffffffff" + pair), "4294967295 items in 8 bytes");
        });
        Assert.True(allocated < 1024 * 1024, $"{allocated} bytes allocated");

        static int Entries(string hex) =>
            SftpAnswers.Entries(Convert.FromHexString(hex), "/", [], new SftpRefusedNames(), Endpoint);
    }

    // bsize, frsize, blocks, bfree, bavail, files, ffree, favail, fsid, flag, namemax.
    [Fact]
    public void The_sizes_of_a_volume_count_its_fragments()
    {
        var expected = new SftpVolume
        {
            TotalBytes = 4_096_000,
            FreeBytes = 2_457_600,
            AvailableBytes = 2_048_000,
            TotalFiles = 2_000,
            AvailableFiles = 1_400,
            MaxNameLength = 255,
        };

        Assert.Equal(expected, Volume(1_048_576, 4_096, 1_000, 600, 500, 2_000, 1_500, 1_400, 7, 0, 255));
        Assert.Equal(expected, Volume(1_048_576, 4_096, 1_000, 600, 500, 2_000, 1_500, 1_400, 7, 2, 255));
        SftpVolume locked = expected with { IsReadOnly = true };
        Assert.Equal(locked, Volume(1_048_576, 4_096, 1_000, 600, 500, 2_000, 1_500, 1_400, 7, 3, 255));
        // Some servers send 0 for the length of a fragment and count blocks.
        Assert.Equal(expected, Volume(4_096, 0, 1_000, 600, 500, 2_000, 1_500, 1_400, 7, 0, 255));
    }

    [Theory]
    [InlineData(4_096ul, 2_251_799_813_685_247ul, 9_223_372_036_854_771_712L)]
    [InlineData(4_096ul, 2_251_799_813_685_248ul, long.MaxValue)]
    [InlineData(4_294_967_296ul, 4_294_967_296ul, long.MaxValue)]
    [InlineData(ulong.MaxValue, ulong.MaxValue, long.MaxValue)]
    [InlineData(1ul, ulong.MaxValue, long.MaxValue)]
    [InlineData(4_096ul, 0ul, 0L)]
    public void A_size_that_is_too_large_is_the_largest(ulong fragment, ulong count, long bytes)
    {
        SftpVolume volume = Volume(fragment, fragment, count, count, count, 1, 1, count, 0, 0, count);

        Assert.Equal(bytes, volume.TotalBytes);
        Assert.Equal(bytes, volume.FreeBytes);
        Assert.Equal(bytes, volume.AvailableBytes);
        Assert.Equal((long)Math.Min(count, long.MaxValue), volume.AvailableFiles);
        Assert.Equal((long)Math.Min(count, long.MaxValue), volume.MaxNameLength);
    }

    // A file system that makes room for files as they come has no number of them.
    [Theory]
    [InlineData(0ul)]
    [InlineData(ulong.MaxValue)]
    public void A_volume_that_does_not_count_its_files_says_so(ulong files)
    {
        SftpVolume volume = Volume(4_096, 4_096, 10, 5, 5, files, 3, 3, 0, 0, 255);

        Assert.Null(volume.TotalFiles);
        Assert.Null(volume.AvailableFiles);
    }

    [Fact]
    public void Owners_are_named_in_the_order_of_their_numbers()
    {
        byte[] body = Owners(Texts("root", "", "é"), Texts("wheel"));

        (string[] users, string[] groups) = SftpAnswers.Owners(body, 3, 1, Endpoint);
        (string[] nobody, string[] nothing) = SftpAnswers.Owners(Owners([], []), 0, 0, Endpoint);

        Assert.Equal(["root", "", "é"], users);
        Assert.Equal(["wheel"], groups);
        Assert.Empty(nobody);
        Assert.Empty(nothing);
    }

    // With one name missing or left over, the others could belong to somebody else.
    [Theory]
    [InlineData(2, 1)]
    [InlineData(4, 1)]
    [InlineData(3, 0)]
    [InlineData(3, 2)]
    [InlineData(1_000, 1)]
    public void As_many_owners_are_named_as_were_asked_for(int users, int groups)
    {
        byte[] body = Owners(Texts("root", "", "é"), Texts("wheel"));

        AssertMalformed(() => SftpAnswers.Owners(body, users, groups, Endpoint));
    }

    [Theory]
    [InlineData(0u, SftpError.None)]
    [InlineData(1u, SftpError.EndOfFile)]
    [InlineData(2u, SftpError.NoSuchFile)]
    [InlineData(3u, SftpError.PermissionDenied)]
    [InlineData(4u, SftpError.Failure)]
    [InlineData(5u, SftpError.BadMessage)]
    [InlineData(6u, SftpError.NoConnection)]
    [InlineData(7u, SftpError.ConnectionLost)]
    [InlineData(8u, SftpError.OperationUnsupported)]
    [InlineData(11u, SftpError.FileAlreadyExists)]
    [InlineData(9u, (SftpError)9)]
    [InlineData(10u, SftpError.NoSuchFile)]
    [InlineData(uint.MaxValue, (SftpError)(-1))]
    public void A_code_is_kept_whether_it_has_a_name_or_not(uint code, SftpError reason)
    {
        Assert.Equal(reason, SftpAnswers.Code(Status(code, "words"), Endpoint));
        Assert.Equal(reason, SftpAnswers.Code(Status(code, null), Endpoint));
        Assert.Equal(reason, SftpAnswers.Refusal(Status(code, null), "open", "/a", Endpoint).Reason);
    }

    // The server's own words are told where they say more than the code, whose standard texts are OpenSSH's.
    [Theory]
    [InlineData(3u, "Permission denied", "permission denied.")]
    [InlineData(3u, null, "permission denied.")]
    [InlineData(3u, "", "permission denied.")]
    [InlineData(3u, "PERMISSION DENIED.", "permission denied.")]
    [InlineData(1u, "End of file", "end of file.")]
    [InlineData(2u, "No such file", "no such file.")]
    [InlineData(2u, "No such file or directory", "no such file.")]
    [InlineData(4u, "Failure", "failure.")]
    [InlineData(5u, "Bad message", "bad message.")]
    [InlineData(6u, "No connection", "no connection.")]
    [InlineData(7u, "Connection lost", "connection lost.")]
    [InlineData(8u, "Operation unsupported", "operation unsupported.")]
    [InlineData(11u, "File already exists", "file already exists.")]
    [InlineData(4u, "No space left on device", @"failure. It says: ""No space left on device"".")]
    [InlineData(2u, "Permission denied", @"no such file. It says: ""Permission denied"".")]
    [InlineData(4u, "a\r\n\u001B[2J", @"failure. It says: ""a\r\n\u001B[2J"".")]
    [InlineData(9u, null, "code 9.")]
    [InlineData(9u, "Invalid handle", @"code 9. It says: ""Invalid handle"".")]
    [InlineData(10u, null, "no such file.")]
    [InlineData(10u, "No such path", @"no such file. It says: ""No such path"".")]
    [InlineData(uint.MaxValue, null, "code 4294967295.")]
    public void A_refusal_says_what_was_refused_and_why(uint code, string? said, string reason)
    {
        SftpException refusal = SftpAnswers.Refusal(Status(code, said), "open", "/etc/shadow", Endpoint);

        Assert.Equal(@"The server refused to open ""/etc/shadow"": " + reason, refusal.Message);
        Assert.Equal("/etc/shadow", refusal.Path);
        Assert.Equal(RemoteText.Escape(said ?? ""), refusal.ServerMessage);
        Assert.Equal(Endpoint, refusal.Endpoint);
        Assert.False(refusal.IsTransient);
    }

    [Fact]
    public void A_refusal_escapes_the_path_it_shows_and_keeps_the_one_it_was_given()
    {
        SftpException refusal = SftpAnswers.Refusal(Status(4, null), "list", "/a\u001B[2J\"b", Endpoint);
        SftpException other = SftpAnswers.Refusal(Status(8, null), "name the owners of files", null, Endpoint);

        Assert.Equal(@"The server refused to list ""/a\u001B[2J""b"": failure.", refusal.Message);
        Assert.Equal("/a\u001B[2J\"b", refusal.Path);
        Assert.Equal("The server refused to name the owners of files: operation unsupported.", other.Message);
        Assert.Null(other.Path);
    }

    [Fact]
    public void A_server_that_talks_without_end_is_cut_short()
    {
        SftpException refusal = SftpAnswers.Refusal(Status(4, new string('x', 100_000)), "open", "/a", Endpoint);

        Assert.InRange(refusal.ServerMessage.Length, 256, 300);
        Assert.InRange(refusal.Message.Length, 256, 400);
    }

    // The code alone is a whole STATUS, and so is one without the language of its message.
    [Fact]
    public void A_STATUS_may_end_behind_its_code_or_its_message()
    {
        byte[] status = Status(4, "words");
        for (int length = 0; length < status.Length; length++)
        {
            byte[] cut = status[..length];
            if (length == 4)
            {
                Assert.Equal("", SftpAnswers.Refusal(cut, "open", "/a", Endpoint).ServerMessage);
                continue;
            }

            AssertMalformed(() => SftpAnswers.Refusal(cut, "open", "/a", Endpoint));
        }

        byte[] language = [.. status, 0, 0, 0, 2, 0x65, 0x6E];
        Assert.Equal("words", SftpAnswers.Refusal(status, "open", "/a", Endpoint).ServerMessage);
        Assert.Equal("words", SftpAnswers.Refusal(language, "open", "/a", Endpoint).ServerMessage);
        Assert.Equal("words", SftpAnswers.Refusal([.. status, 0xFF], "open", "/a", Endpoint).ServerMessage);
    }

    [Fact]
    public void Half_an_extension_is_malformed()
    {
        byte[] body = Texts("limits@openssh.com", "1");
        for (int length = 1; length < body.Length; length++)
        {
            byte[] cut = body[..length];
            AssertMalformed(() => SftpAnswers.Version(3, cut, RemoteLimits.Default, Endpoint));
        }
    }

    [Fact]
    public void A_body_that_ends_early_is_malformed_and_one_that_goes_on_is_not()
    {
        foreach ((string what, Func<byte[], object?> read, byte[] body) in Answers())
        {
            Assert.NotNull(read(body));
            Assert.Null(Record.Exception(() => read([.. body, 0, 0, 0, 1, 0xFF])));
            for (int length = 0; length < body.Length; length++)
            {
                byte[] cut = body[..length];
                Exception? thrown = Record.Exception(() => read(cut));
                Assert.True(thrown is RemoteProtocolException, $"{what} cut at {length}: {thrown?.GetType().Name ?? "read"}");
            }
        }
    }

    // Each length and each count of a body is among its bytes, so this gives each of them a wrong value.
    [Fact]
    public void No_body_does_worse_than_to_be_malformed()
    {
        var wrong = new List<string>();
        foreach ((string what, Func<byte[], object?> read, byte[] body) in Answers())
        {
            for (int i = 0; i < body.Length; i++)
            {
                foreach (byte value in new byte[] { 0x00, 0x01, 0x7F, 0x80, 0xFF })
                {
                    byte[] changed = [.. body];
                    changed[i] = value;
                    Try(what, read, changed);
                }
            }

            // Mostly zeros, because a body of random bytes ends at its first length.
            var random = new Random(20_261_223);
            for (int i = 0; i < 500; i++)
            {
                byte[] noise = new byte[random.Next(200)];
                for (int j = 0; j < noise.Length; j++)
                {
                    noise[j] = (byte)(random.Next(4) == 0 ? random.Next(256) : 0);
                }

                Try(what, read, noise);
            }
        }

        Assert.True(wrong.Count == 0, string.Join(", ", wrong.Take(10)));

        void Try(string what, Func<byte[], object?> read, byte[] body)
        {
            Exception? thrown = Record.Exception(() => read(body));
            if (thrown is not null and not RemoteProtocolException)
            {
                wrong.Add($"{what} {Convert.ToHexStringLower(body)}: {thrown.GetType().Name}");
            }
        }
    }

    // One good body for each reader whose body has an end.
    private static (string What, Func<byte[], object?> Read, byte[] Body)[] Answers()
    {
        byte[] name = Body(buffer =>
        {
            buffer.WriteUInt32(1);
            WriteEntry(buffer, "/home/a"u8, "drwxr-xr-x a"u8, Everything);
        });
        byte[] listing = Body(buffer =>
        {
            buffer.WriteUInt32(2);
            WriteEntry(buffer, "a"u8, "-rw-r--r-- a"u8, Everything);
            WriteEntry(buffer, "a/b"u8, "-rw-r--r-- b"u8, Everything);
        });
        return
        [
            ("limits", body => SftpAnswers.Limits(body, Plain, RemoteLimits.Default, Endpoint), Numbers(262_144, 261_120, 1, 0)),
            ("handle", body => SftpAnswers.Handle(body, Endpoint), Bytes([0, 0, 0, 1])),
            ("name", body => SftpAnswers.Name(body, Endpoint), name),
            ("attributes", body => SftpAnswers.Attributes(body, Endpoint), Convert.FromHexString(Everything)),
            ("entries", body => SftpAnswers.Entries(body, "/", [], new SftpRefusedNames(), Endpoint), listing),
            ("volume", body => SftpAnswers.Volume(body, Endpoint), Numbers(4_096, 4_096, 10, 5, 5, 9, 3, 3, 1, 1, 255)),
            ("owners", body => SftpAnswers.Owners(body, 2, 1, Endpoint), Owners(Texts("a", "bc"), Texts("d"))),
            ("code", body => SftpAnswers.Code(body, Endpoint), [0, 0, 0, 4]),
        ];
    }

    private static SftpExtensions Announced(params ReadOnlySpan<string> texts) =>
        SftpAnswers.Version(3, Texts(texts), RemoteLimits.Default, Endpoint).Extensions;

    private static SftpAttributes Attributes(string hex) => SftpAnswers.Attributes(Convert.FromHexString(hex), Endpoint);

    private static SftpVolume Volume(params ReadOnlySpan<ulong> numbers) => SftpAnswers.Volume(Numbers(numbers), Endpoint);

    private static string LongNameOf(ReadOnlySpan<byte> line)
    {
        using var buffer = new WireBuffer();
        buffer.WriteUInt32(1);
        WriteEntry(buffer, "a"u8, line, "00000000");
        var entries = new List<SftpEntry>();
        SftpAnswers.Entries(buffer.Span, "/", entries, new SftpRefusedNames(), Endpoint);
        return Assert.Single(entries).LongName;
    }

    private static void AssertMalformed(Func<object?> read, string fault = "")
    {
        RemoteProtocolException breach = Assert.Throws<RemoteProtocolException>(read);
        Assert.StartsWith("The SFTP server's ", breach.Message, StringComparison.Ordinal);
        Assert.Contains(" is malformed: ", breach.Message, StringComparison.Ordinal);
        Assert.Contains(fault, breach.Message, StringComparison.Ordinal);
        Assert.Equal(Endpoint, breach.Endpoint);
    }

    private static byte[] Body(Action<WireBuffer> write)
    {
        using var buffer = new WireBuffer();
        write(buffer);
        return buffer.Span.ToArray();
    }

    private static byte[] Bytes(byte[] value) => Body(buffer => buffer.WriteString(value));

    private static byte[] Texts(params ReadOnlySpan<string> texts)
    {
        using var buffer = new WireBuffer();
        foreach (string text in texts)
        {
            buffer.WriteText(text);
        }

        return buffer.Span.ToArray();
    }

    private static byte[] Numbers(params ReadOnlySpan<ulong> numbers)
    {
        using var buffer = new WireBuffer();
        foreach (ulong number in numbers)
        {
            buffer.WriteUInt64(number);
        }

        return buffer.Span.ToArray();
    }

    private static byte[] Owners(byte[] users, byte[] groups) =>
        Body(buffer =>
        {
            buffer.WriteString(users);
            buffer.WriteString(groups);
        });

    // Without a message it ends behind its code, and never says in what language it speaks.
    private static byte[] Status(uint code, string? message) =>
        Body(buffer =>
        {
            buffer.WriteUInt32(code);
            if (message is not null)
            {
                buffer.WriteText(message);
            }
        });

    // A NAME whose entries have neither a long name nor attributes.
    private static byte[] Listing(params ReadOnlySpan<byte[]> names)
    {
        using var buffer = new WireBuffer();
        buffer.WriteUInt32((uint)names.Length);
        foreach (byte[] name in names)
        {
            WriteEntry(buffer, name, [], "00000000");
        }

        return buffer.Span.ToArray();
    }

    private static void WriteEntry(WireBuffer buffer, ReadOnlySpan<byte> name, ReadOnlySpan<byte> longName, string attributes)
    {
        buffer.WriteString(name);
        buffer.WriteString(longName);
        buffer.WriteBytes(Convert.FromHexString(attributes));
    }
}
