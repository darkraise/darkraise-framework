using System.Runtime.InteropServices;
using Darkraise.Remote;

namespace Darkraise.Tests.Remote;

public sealed class WireTests
{
    private static readonly RemoteEndpoint Endpoint = new("example.org", 22);

    // The examples of RFC 4251 section 5, those of mpint that are not negative among them.
    [Fact]
    public void The_examples_of_rfc_4251_are_written_and_read()
    {
        using var buffer = new WireBuffer();
        buffer.WriteUInt32(699_921_578);
        buffer.WriteText("testing");
        buffer.WriteUnsignedMpint([]);
        buffer.WriteUnsignedMpint(Convert.FromHexString("09a378f9b2e332a7"));
        buffer.WriteUnsignedMpint([0x80]);
        buffer.WriteNameList([]);
        buffer.WriteNameList(["zlib"]);
        buffer.WriteNameList(["zlib", "none"]);

        string[] fields =
        [
            "29b7f4aa",
            "0000000774657374696e67",
            "00000000",
            "0000000809a378f9b2e332a7",
            "000000020080",
            "00000000",
            "000000047a6c6962",
            "000000097a6c69622c6e6f6e65",
        ];
        Assert.Equal(string.Concat(fields), Convert.ToHexStringLower(buffer.Span));

        var reader = new WireReader(buffer.Memory.Span, "the examples");
        Assert.Equal(699_921_578u, reader.ReadUInt32());
        Assert.Equal("testing", reader.ReadText());
        Assert.Equal("", Convert.ToHexStringLower(reader.ReadUnsignedMpint(strict: true)));
        Assert.Equal("09a378f9b2e332a7", Convert.ToHexStringLower(reader.ReadUnsignedMpint(strict: true)));
        Assert.Equal("80", Convert.ToHexStringLower(reader.ReadUnsignedMpint(strict: true)));
        Assert.Empty(reader.ReadNameList(4));
        Assert.Equal(new[] { "zlib" }, reader.ReadNameList(4));
        Assert.Equal(new[] { "zlib", "none" }, reader.ReadNameList(9));
        Assert.True(reader.End);
        reader.ExpectEnd();
    }

    [Fact]
    public void The_plain_types_are_big_endian_and_any_byte_but_zero_is_true()
    {
        using var buffer = new WireBuffer();
        buffer.WriteByte(0xFE);
        buffer.WriteBoolean(true);
        buffer.WriteBoolean(false);
        buffer.WriteUInt64(0x0102030405060708);
        buffer.WriteBytes([7, 0xFF]);
        buffer.WriteString([1, 2]);
        buffer.WriteText("é");
        Assert.Equal("fe" + "01" + "00" + "0102030405060708" + "07ff" + "000000020102" + "00000002c3a9", Hex(buffer));
        Assert.Equal(25, buffer.Length);

        var reader = new WireReader(buffer.Span, "the types");
        Assert.Equal(25, reader.Remaining);
        Assert.Equal(0xFE, reader.ReadByte());
        Assert.True(reader.ReadBoolean());
        Assert.False(reader.ReadBoolean());
        Assert.Equal(0x0102030405060708ul, reader.ReadUInt64());
        Assert.Equal(7, reader.ReadBytes(2)[0]);
        Assert.Equal("0102", Convert.ToHexStringLower(reader.ReadString()));
        Assert.False(reader.End);
        Assert.Equal("é", reader.ReadText());
        Assert.Equal(0, reader.Remaining);

        var other = new WireReader([0x80, 0, 0, 0, 1, 0xFF], "a boolean and a text");
        Assert.True(other.ReadBoolean());
        Assert.Equal("\uFFFD", other.ReadText());
    }

    // Whatever a length says, a reader ends at the end of what it was given.
    [Fact]
    public void A_message_cut_at_any_byte_is_malformed_and_named()
    {
        using var buffer = new WireBuffer();
        buffer.WriteByte(1);
        buffer.WriteBoolean(true);
        buffer.WriteUInt32(2);
        buffer.WriteUInt64(3);
        buffer.WriteBytes([4, 5, 6]);
        buffer.WriteString([7, 8]);
        buffer.WriteText("text");
        buffer.WriteNameList(["a", "b"]);
        buffer.WriteUnsignedMpint([0xFF]);
        byte[] message = buffer.Span.ToArray();
        ReadAll(message);

        for (int length = 0; length < message.Length; length++)
        {
            byte[] cut = message[..length];
            RemoteProtocolException broken = Assert.Throws<RemoteProtocolException>(() => ReadAll(cut));
            Assert.StartsWith("The message is malformed", broken.Message, StringComparison.Ordinal);
            Assert.Equal(Endpoint, broken.Endpoint);
            Assert.Null(broken.Limit);
        }

        Assert.Throws<RemoteProtocolException>(() => ReadAll([.. message, 0]));

        static void ReadAll(byte[] data)
        {
            var reader = new WireReader(data, "The message", Endpoint);
            reader.ReadByte();
            reader.ReadBoolean();
            reader.ReadUInt32();
            reader.ReadUInt64();
            reader.ReadBytes(3);
            reader.ReadString();
            reader.ReadText();
            reader.ReadNameList(100);
            reader.ReadUnsignedMpint();
            reader.ExpectEnd();
        }
    }

    [Fact]
    public void A_length_beyond_an_int_is_past_the_end()
    {
        foreach (string length in new[] { "7fffffff", "80000000", "ffffffff" })
        {
            byte[] data = Convert.FromHexString(length + "0102");
            Assert.Throws<RemoteProtocolException>(() =>
            {
                new WireReader(data, "a string").ReadString();
            });
        }

        Assert.Throws<RemoteProtocolException>(() =>
        {
            new WireReader([1, 2], "a count").ReadBytes(-1);
        });
    }

    // Strict refuses a second encoding of the same number; both refuse a negative one, the two of RFC 4251 among them.
    [Theory]
    [InlineData("00000000", "", "")]
    [InlineData("0000000101", "01", "01")]
    [InlineData("000000017f", "7f", "7f")]
    [InlineData("000000020080", "80", "80")]
    [InlineData("0000000300ff00", "ff00", "ff00")]
    [InlineData("0000000100", "", null)]
    [InlineData("000000020000", "", null)]
    [InlineData("00000002007f", "7f", null)]
    [InlineData("000000030000ff", "ff", null)]
    [InlineData("0000000180", null, null)]
    [InlineData("00000002edcc", null, null)]
    [InlineData("00000005ff21524111", null, null)]
    public void An_mpint_is_read_without_its_leading_zeros(string field, string? value, string? strictValue)
    {
        byte[] data = Convert.FromHexString(field);

        Assert.Equal(value, Read(strict: false));
        Assert.Equal(strictValue, Read(strict: true));

        string? Read(bool strict)
        {
            try
            {
                var reader = new WireReader(data, "a number");
                string read = Convert.ToHexStringLower(reader.ReadUnsignedMpint(strict));
                reader.ExpectEnd();
                return read;
            }
            catch (RemoteProtocolException)
            {
                return null;
            }
        }
    }

    [Theory]
    [InlineData("", "00000000")]
    [InlineData("0000", "00000000")]
    [InlineData("0001", "0000000101")]
    [InlineData("7f", "000000017f")]
    [InlineData("000080", "000000020080")]
    [InlineData("ff00", "0000000300ff00")]
    public void An_mpint_is_written_in_its_one_encoding(string bigEndian, string field)
    {
        using var buffer = new WireBuffer();

        buffer.WriteUnsignedMpint(Convert.FromHexString(bigEndian));

        Assert.Equal(field, Hex(buffer));
    }

    // RFC 4251 section 6: 1 to 64 printable characters of US-ASCII, no space among them.
    [Fact]
    public void A_name_list_leaves_out_what_is_no_name()
    {
        string longest = new('n', 64);
        string[] kept = ["aes256-gcm@openssh.com", "!", "~", longest, "aes256-gcm@openssh.com"];
        string[] dropped = ["", longest + "n", "a b", " a", "\u001B[31ma", "a\0", "\u007F", "é", "a\r\n"];
        using var buffer = new WireBuffer();
        buffer.WriteNameList([.. dropped, .. kept, .. dropped]);

        var reader = new WireReader(buffer.Span, "a list");

        Assert.Equal(kept, reader.ReadNameList(1024));
        reader.ExpectEnd();
    }

    [Fact]
    public void A_name_list_longer_than_the_limit_has_passed_it()
    {
        using var buffer = new WireBuffer();
        buffer.WriteNameList(["zlib", "none"]);
        byte[] list = buffer.Span.ToArray();

        // The second is not even there: a length alone passes the limit.
        foreach (byte[] data in new[] { list, Convert.FromHexString("ffffffff") })
        {
            RemoteProtocolException passed = Assert.Throws<RemoteProtocolException>(() =>
            {
                new WireReader(data, "a list", Endpoint).ReadNameList(8);
            });
            Assert.Equal(nameof(RemoteLimits.MaxNameListLength), passed.Limit);
            Assert.Contains("MaxNameListLength is 8", passed.Message, StringComparison.Ordinal);
            Assert.Equal(Endpoint, passed.Endpoint);
        }
    }

    [Fact]
    public void A_buffer_that_grows_keeps_what_was_written_and_clears_the_array_it_leaves()
    {
        using var buffer = new WireBuffer(16);
        buffer.WriteBytes([1, 2, 3, 4]);
        byte[] outgrown = ArrayOf(buffer);
        byte[] more = new byte[3 * outgrown.Length];
        more.AsSpan().Fill(5);

        buffer.WriteBytes(more);

        Assert.NotSame(outgrown, ArrayOf(buffer));
        Assert.False(outgrown.AsSpan().ContainsAnyExcept((byte)0));
        Assert.Equal([1, 2, 3, 4, .. more], buffer.Span.ToArray());
        Assert.Equal(4 + more.Length, buffer.Length);
    }

    [Fact]
    public void Reset_clears_what_it_drops()
    {
        using var buffer = new WireBuffer();
        buffer.WriteString([1, 2, 3]);
        byte[] array = ArrayOf(buffer);

        buffer.Reset();

        Assert.Equal(0, buffer.Length);
        Assert.False(array.AsSpan(0, 7).ContainsAnyExcept((byte)0));
        buffer.WriteByte(9);
        Assert.Equal("09", Hex(buffer));
    }

    // The bytes behind what was written may be an earlier user's of the array, or an earlier message's.
    [Fact]
    public void Dispose_clears_the_whole_array_and_ends_the_buffer()
    {
        var buffer = new WireBuffer();
        buffer.WriteByte(1);
        byte[] array = ArrayOf(buffer);
        array[^1] = 0xA5;

        buffer.Dispose();

        Assert.False(array.AsSpan().ContainsAnyExcept((byte)0));
        Assert.Equal(0, buffer.Length);
        Assert.Throws<ObjectDisposedException>(() => buffer.WriteByte(1));
        buffer.Dispose();
    }

    [Fact]
    public void A_request_for_a_buffer_is_seen_before_it_is_granted()
    {
        var requested = new List<long>();
        RemoteBuffers.RequestedForTests = requested.Add;
        try
        {
            byte[] rented = RemoteBuffers.Rent(1000);
            Assert.True(rented.Length >= 1000);
            Assert.Equal([1000L], requested);

            rented.AsSpan().Fill(0xA5);
            RemoteBuffers.Return(rented, clear: true);
            Assert.False(rented.AsSpan().ContainsAnyExcept((byte)0));

            using var buffer = new WireBuffer(100);
            buffer.WriteBytes(new byte[5000]);
            Assert.Contains(100L, requested);
            Assert.Contains(requested, length => length >= 5000);

            RemoteBuffers.RequestedForTests = static _ => throw new InvalidOperationException("over the cap");
            Assert.Throws<InvalidOperationException>(() => RemoteBuffers.Rent(1));
        }
        finally
        {
            RemoteBuffers.RequestedForTests = null;
        }
    }

    private static string Hex(WireBuffer buffer) => Convert.ToHexStringLower(buffer.Span);

    // The array behind the buffer. Once returned it lies in this thread's own part of the pool, so no test beside this one
    // writes into it.
    private static byte[] ArrayOf(WireBuffer buffer)
    {
        Assert.True(MemoryMarshal.TryGetArray(buffer.Memory, out ArraySegment<byte> segment));
        return segment.Array!;
    }
}
