using System.Globalization;
using System.Runtime.InteropServices;
using Darkraise.Remote;
using Darkraise.Remote.Sftp;
using Darkraise.Remote.Sftp.Protocol;

namespace Darkraise.Tests.Remote.Sftp;

// The bytes are those of draft-ietf-secsh-filexfer-02, sections 3 to 6.
public sealed class SftpMessageTests
{
    private const UnixFileMode Mode0600 = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private const UnixFileMode Mode0644 = Mode0600 | UnixFileMode.GroupRead | UnixFileMode.OtherRead;

    // The scripted server of the other tests takes its numbers from the same enumerations, so it would answer to a wrong one.
    [Fact]
    public void Types_and_flags_have_the_numbers_of_the_protocol()
    {
        (SftpMessageType Type, int Number)[] types =
        [
            (SftpMessageType.Init, 1),
            (SftpMessageType.Version, 2),
            (SftpMessageType.Open, 3),
            (SftpMessageType.Close, 4),
            (SftpMessageType.Read, 5),
            (SftpMessageType.Write, 6),
            (SftpMessageType.LStat, 7),
            (SftpMessageType.FStat, 8),
            (SftpMessageType.SetStat, 9),
            (SftpMessageType.FSetStat, 10),
            (SftpMessageType.OpenDir, 11),
            (SftpMessageType.ReadDir, 12),
            (SftpMessageType.Remove, 13),
            (SftpMessageType.MkDir, 14),
            (SftpMessageType.RmDir, 15),
            (SftpMessageType.RealPath, 16),
            (SftpMessageType.Stat, 17),
            (SftpMessageType.Rename, 18),
            (SftpMessageType.ReadLink, 19),
            (SftpMessageType.SymLink, 20),
            (SftpMessageType.Status, 101),
            (SftpMessageType.Handle, 102),
            (SftpMessageType.Data, 103),
            (SftpMessageType.Name, 104),
            (SftpMessageType.Attributes, 105),
            (SftpMessageType.Extended, 200),
            (SftpMessageType.ExtendedReply, 201),
        ];
        Assert.All(types, row => Assert.Equal(row.Number, (int)row.Type));
        Assert.Equal(types.Length, Enum.GetValues<SftpMessageType>().Length);

        (SftpOpenFlags Flag, int Number)[] flags =
        [
            (SftpOpenFlags.Read, 0x01),
            (SftpOpenFlags.Write, 0x02),
            (SftpOpenFlags.Append, 0x04),
            (SftpOpenFlags.Create, 0x08),
            (SftpOpenFlags.Truncate, 0x10),
            (SftpOpenFlags.Exclusive, 0x20),
        ];
        Assert.All(flags, row => Assert.Equal(row.Number, (int)row.Flag));
        Assert.Equal(flags.Length, Enum.GetValues<SftpOpenFlags>().Length);
    }

    [Fact]
    public void An_INIT_has_the_version_where_others_have_their_id()
    {
        var message = new SftpMessage(SftpMessageType.Init);

        Assert.Equal("00000005" + "01" + "00000003", Hex(message.Seal(3)));

        message.Release();
    }

    [Fact]
    public void An_OPEN_is_counted_from_its_type_on()
    {
        SftpMessage message = new SftpMessage(SftpMessageType.Open)
            .Path("/a")
            .UInt32((uint)(SftpOpenFlags.Write | SftpOpenFlags.Create | SftpOpenFlags.Truncate))
            .Attributes(new SftpAttributes { Permissions = Mode0600 });

        string body = "000000022f61" + "0000001a" + "00000004" + "00000180";
        Assert.Equal("00000017" + "03" + "00000007" + body, Hex(message.Seal(7)));
        Assert.Equal(27, message.Length);

        message.Release();
    }

    [Fact]
    public void Each_writer_appends_to_the_body()
    {
        var message = new SftpMessage(SftpMessageType.Extended);
        Assert.Equal(9, message.Length);

        message.UInt32(0x0102_0304).UInt64(0x0102_0304_0506_0708).Bytes([0xAB, 0xCD]).Bytes([]).Text("é").Text("").Path("/é");

        string numbers = "01020304" + "0102030405060708";
        string strings = "00000002abcd" + "00000000" + "00000002c3a9" + "00000000" + "000000032fc3a9";
        Assert.Equal("0000002c" + "c8" + "ffffffff" + numbers + strings, Hex(message.Seal(uint.MaxValue)));
        Assert.Equal(48, message.Length);

        message.Release();
    }

    [Fact]
    public void Attributes_are_flags_and_the_members_that_are_not_null()
    {
        var access = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
        var write = new DateTimeOffset(2026, 1, 2, 10, 4, 6, TimeSpan.FromHours(7));

        Assert.Equal("00000000", AttributesOf(null));
        Assert.Equal("00000000", AttributesOf(new SftpAttributes()));
        Assert.Equal("00000001" + "0000000100000002", AttributesOf(new SftpAttributes { Length = 0x1_0000_0002 }));
        Assert.Equal("00000001" + "0000000000000000", AttributesOf(new SftpAttributes { Length = 0 }));
        Assert.Equal("00000001" + "7fffffffffffffff", AttributesOf(new SftpAttributes { Length = long.MaxValue }));
        Assert.Equal(
            "00000002" + "000003e8ffffffff",
            AttributesOf(new SftpAttributes { UserId = 1000, GroupId = uint.MaxValue })
        );
        Assert.Equal("00000002" + "0000000000000000", AttributesOf(new SftpAttributes { UserId = 0, GroupId = 0 }));
        Assert.Equal("00000004" + "000001a4", AttributesOf(new SftpAttributes { Permissions = Mode0644 }));
        Assert.Equal("00000004" + "00000fff", AttributesOf(new SftpAttributes { Permissions = (UnixFileMode)0xFFF }));
        Assert.Equal("00000004" + "00000000", AttributesOf(new SftpAttributes { Permissions = UnixFileMode.None }));
        Assert.Equal(
            "00000008" + "695735a5695735a6",
            AttributesOf(new SftpAttributes { LastAccessTime = access, LastWriteTime = write })
        );

        var all = new SftpAttributes
        {
            Type = SftpFileType.File,
            Length = 5,
            UserId = 1,
            GroupId = 2,
            Permissions = Mode0644,
            LastAccessTime = access,
            LastWriteTime = write,
        };
        Assert.Equal("0000000f" + "0000000000000005" + "0000000100000002" + "000081a4" + "695735a5695735a6", AttributesOf(all));
    }

    // The type bits of st_mode: 0100000 is a file, 0040000 a directory and 0120000 a link. The other two name no one number.
    [Theory]
    [InlineData(SftpFileType.Unknown, "000001a4")]
    [InlineData(SftpFileType.File, "000081a4")]
    [InlineData(SftpFileType.Directory, "000041a4")]
    [InlineData(SftpFileType.SymbolicLink, "0000a1a4")]
    [InlineData(SftpFileType.Other, "000001a4")]
    public void A_known_type_stands_among_the_permissions(SftpFileType type, string permissions)
    {
        Assert.Equal("00000004" + permissions, AttributesOf(new SftpAttributes { Type = type, Permissions = Mode0644 }));
        Assert.Equal("00000000", AttributesOf(new SftpAttributes { Type = type }));
    }

    // 32 bits of whole seconds since 1970 end on 7 February 2106.
    [Theory]
    [InlineData("1970-01-01T00:00:00Z", "00000000")]
    [InlineData("1970-01-01T00:00:00.999Z", "00000000")]
    [InlineData("1970-01-01T00:00:01Z", "00000001")]
    [InlineData("1970-01-01T01:00:00+01:00", "00000000")]
    [InlineData("1969-12-31T23:59:59Z", "00000000")]
    [InlineData("0001-01-01T00:00:00Z", "00000000")]
    [InlineData("2038-01-19T03:14:08Z", "80000000")]
    [InlineData("2106-02-07T06:28:15.999Z", "ffffffff")]
    [InlineData("2106-02-07T06:28:16Z", "ffffffff")]
    [InlineData("9999-12-31T23:59:59Z", "ffffffff")]
    public void A_time_is_whole_seconds_brought_into_the_range(string time, string seconds)
    {
        DateTimeOffset value = DateTimeOffset.Parse(time, CultureInfo.InvariantCulture);

        Assert.Equal(
            "00000008" + seconds + seconds,
            AttributesOf(new SftpAttributes { LastAccessTime = value, LastWriteTime = value })
        );
    }

    // User and group share a flag, and so do the two times.
    [Fact]
    public void Half_of_a_pair_is_refused_before_anything_is_written()
    {
        SftpAttributes[] halves =
        [
            new() { UserId = 1 },
            new() { GroupId = 1, Length = 1 },
            new() { LastAccessTime = DateTimeOffset.UnixEpoch },
            new() { LastWriteTime = DateTimeOffset.UnixEpoch, Length = 1 },
        ];
        var message = new SftpMessage(SftpMessageType.SetStat);

        foreach (SftpAttributes half in halves)
        {
            ArgumentException refused = Assert.Throws<ArgumentException>(() => message.Attributes(half));
            Assert.Equal("attributes", refused.ParamName);
            Assert.Equal(9, message.Length);
        }

        message.Release();
    }

    // There is room for the longest piece of a file, and its last piece is shorter.
    [Fact]
    public void The_data_of_a_WRITE_is_put_straight_behind_its_header()
    {
        SftpMessage message = new SftpMessage(SftpMessageType.Write).Bytes([0xAA, 0xBB]).UInt64(0x1_0000);

        Memory<byte> room = message.Reserve(8);
        "hello"u8.CopyTo(room.Span);
        message.Commit(5);
        ReadOnlyMemory<byte> whole = message.Seal(9);

        Assert.Equal(8, room.Length);
        string body = "00000002aabb" + "0000000000010000" + "0000000568656c6c6f";
        Assert.Equal("0000001c" + "06" + "00000009" + body, Hex(whole));
        Assert.Equal(32, message.Length);
        room.Span[0] = (byte)'J';
        Assert.Equal((byte)'J', whole.Span[^5]);

        message.Release();
    }

    [Fact]
    public void Room_that_stays_empty_is_an_empty_string()
    {
        SftpMessage message = new SftpMessage(SftpMessageType.Write).Bytes([0xAA]).UInt64(0);

        message.Reserve(100);
        message.Commit(0);

        Assert.Equal("00000016" + "06" + "00000001" + "00000001aa" + "0000000000000000" + "00000000", Hex(message.Seal(1)));

        message.Release();
    }

    // Behind the filled bytes lies what the buffer held for somebody else, and none of it may reach the server.
    [Fact]
    public void No_more_is_committed_than_was_reserved()
    {
        var message = new SftpMessage(SftpMessageType.Write);

        Assert.Throws<ArgumentOutOfRangeException>(() => message.Commit(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => message.Reserve(-1));
        message.Reserve(8);
        Assert.Throws<ArgumentOutOfRangeException>(() => message.Commit(9));
        Assert.Throws<ArgumentOutOfRangeException>(() => message.Commit(-1));
        message.Commit(8);
        Assert.Throws<ArgumentOutOfRangeException>(() => message.Commit(8));

        Assert.Equal(9 + 4 + 8, message.Length);
        message.Release();
    }

    [Fact]
    public void Nothing_goes_behind_reserved_room_before_it_is_committed()
    {
        var message = new SftpMessage(SftpMessageType.Write);
        message.Reserve(8);

        foreach (Action write in Writers(message))
        {
            Assert.Throws<InvalidOperationException>(write);
        }

        message.Commit(0);
        message.UInt32(1);
        Assert.Equal("0000000d" + "06" + "00000002" + "00000000" + "00000001", Hex(message.Seal(2)));

        message.Release();
    }

    [Fact]
    public void A_message_that_fits_its_room_rents_once()
    {
        const int Data = 32 * 1024;
        byte[] handle = new byte[256];
        var requested = new List<long>();
        RemoteBuffers.RequestedForTests = requested.Add;
        try
        {
            SftpMessage message = new SftpMessage(SftpMessageType.Write, 4 + 256 + 8 + 4 + Data).Bytes(handle).UInt64(0);
            message.Reserve(Data);
            message.Commit(Data);
            Assert.Equal(281 + Data, message.Seal(1).Length);
            message.Release();
        }
        finally
        {
            RemoteBuffers.RequestedForTests = null;
        }

        Assert.Equal([281L + Data], requested);
    }

    [Fact]
    public void A_message_that_grows_keeps_its_bytes_and_gives_back_the_array_it_leaves_cleared()
    {
        SftpMessage message = new SftpMessage(SftpMessageType.Write, room: 7).Bytes([1, 2, 3]);
        byte[] outgrown = ArrayOf(message);
        byte[] more = new byte[3 * outgrown.Length];
        more.AsSpan().Fill(5);

        message.Bytes(more);
        byte[] rented = RemoteBuffers.Rent(outgrown.Length);

        Assert.Same(outgrown, rented);
        Assert.False(outgrown.AsSpan().ContainsAnyExcept((byte)0));
        Assert.NotSame(outgrown, ArrayOf(message));
        Assert.Equal([0, 0, 0, 3, 1, 2, 3, 0, 0, 0, (byte)more.Length, .. more], message.Seal(0).Span[9..].ToArray());

        RemoteBuffers.Return(rented);
        message.Release();
    }

    // An array that went back twice would be handed to two owners. The bytes of a file may lie behind what was committed.
    [Fact]
    public void Release_clears_the_whole_array_gives_it_back_once_and_ends_the_message()
    {
        var message = new SftpMessage(SftpMessageType.Close);
        byte[] array = ArrayOf(message);
        array[^1] = 0xA5;

        message.Release();
        message.Release();
        byte[] first = RemoteBuffers.Rent(array.Length);
        byte[] second = RemoteBuffers.Rent(array.Length);

        Assert.False(array.AsSpan().ContainsAnyExcept((byte)0));
        Assert.Same(array, first);
        Assert.NotSame(first, second);
        foreach (Action write in Writers(message))
        {
            Assert.Throws<ObjectDisposedException>(write);
        }

        RemoteBuffers.Return(first);
        RemoteBuffers.Return(second);
    }

    // A public method passes its path on, and the exception has to name that method's own parameter.
    [Fact]
    public void A_path_that_cannot_be_sent_is_refused_under_the_callers_name_for_it()
    {
        var message = new SftpMessage(SftpMessageType.Rename);
        string newPath = "a\0b";
        string missing = null!;

        Assert.Equal("newPath", Assert.Throws<ArgumentException>(() => message.Path(newPath)).ParamName);
        Assert.Equal("missing", Assert.Throws<ArgumentNullException>(() => message.Path(missing)).ParamName);
        Assert.Equal("target", Assert.Throws<ArgumentException>(() => message.Path("", "target")).ParamName);
        Assert.Equal("value", Assert.Throws<ArgumentException>(() => message.Text("a\0")).ParamName);
        Assert.Equal("value", Assert.Throws<ArgumentNullException>(() => message.Text(missing)).ParamName);
        Assert.Equal(9, message.Length);

        message.Release();
    }

    private static string AttributesOf(SftpAttributes? attributes)
    {
        SftpMessage message = new SftpMessage(SftpMessageType.SetStat).Attributes(attributes);
        string body = Convert.ToHexStringLower(message.Seal(0).Span[9..]);
        message.Release();
        return body;
    }

    private static Action[] Writers(SftpMessage message) =>
        [
            () => message.UInt32(1),
            () => message.UInt64(1),
            () => message.Bytes([1]),
            () => message.Text("a"),
            () => message.Path("/a"),
            () => message.Attributes(),
            () => message.Attributes(new SftpAttributes { Length = 1 }),
            () => message.Reserve(1),
            () => message.Seal(1),
        ];

    // The array behind the message. Once returned it lies in this thread's own part of the pool, which hands it out first.
    private static byte[] ArrayOf(SftpMessage message)
    {
        Assert.True(MemoryMarshal.TryGetArray(message.Seal(0), out ArraySegment<byte> segment));
        return segment.Array!;
    }

    private static string Hex(ReadOnlyMemory<byte> bytes) => Convert.ToHexStringLower(bytes.Span);
}
