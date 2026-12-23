using System.Buffers.Binary;
using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Tests.Remote.Ssh.Transport;

public sealed class KexInitTests
{
    // Every list is another one, so that two that change places show.
    private static readonly string[] TenLists =
    [
        "kex-a,kex-b",
        "key-a,key-b,key-c",
        "cipher-up-a,cipher-up-b",
        "cipher-down",
        "mac-up",
        "mac-down-a,mac-down-b",
        "zip-up,none",
        "zip-down",
        "en",
        "de,fr",
    ];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_kexinit_is_the_message_of_rfc_4253_section_7_1(bool firstPacketFollows)
    {
        var lists = new KexLists
        {
            KeyExchanges = ["kex-a", "kex-b"],
            HostKeys = ["key-a", "key-b", "key-c"],
            CiphersToServer = ["cipher-up-a", "cipher-up-b"],
            CiphersToClient = ["cipher-down"],
            MacsToServer = ["mac-up"],
            MacsToClient = ["mac-down-a", "mac-down-b"],
            CompressionToServer = ["zip-up", "none"],
            CompressionToClient = ["zip-down"],
        };

        KexInit created = KexInit.Create(lists, firstPacketFollows);

        byte[] expected = Message([.. TenLists[..8], "", ""], follows: firstPacketFollows ? (byte)1 : (byte)0);
        created.Payload.Span.Slice(1, 16).CopyTo(expected.AsSpan(1));
        Assert.Equal(expected, created.Payload.ToArray());
        Assert.Equal(lists, created.Lists);
        Assert.Equal(firstPacketFollows, created.FirstPacketFollows);
    }

    // All 32 messages have the same byte in one of the places once in 2^244 runs.
    [Fact]
    public void Each_kexinit_has_sixteen_random_bytes_of_its_own()
    {
        KexLists lists = KexLists.Offer(SshAlgorithms.Modern, [], ChaChaPlace.AsListed);
        byte[][] payloads = [.. Enumerable.Range(0, 32).Select(_ => KexInit.Create(lists).Payload.ToArray())];

        for (int at = 1; at <= 16; at++)
        {
            Assert.True(payloads.Select(payload => payload[at]).Distinct().Count() > 1, $"byte {at} is always the same");
        }

        Assert.All(payloads, payload => Assert.True(payload.AsSpan(17).SequenceEqual(payloads[0].AsSpan(17))));
    }

    // RFC 4251 section 5: any value but 0 is true. The reserved number is not looked at, as OpenSSH does not either.
    [Theory]
    [InlineData((byte)0, 0u, false)]
    [InlineData((byte)1, 0u, true)]
    [InlineData((byte)0xFF, 0u, true)]
    [InlineData((byte)0, 0xDEADBEEFu, false)]
    public void A_kexinit_is_read_field_by_field(byte follows, uint reserved, bool firstPacketFollows)
    {
        byte[] received = Message(TenLists, follows, reserved);
        byte[] sent = [.. received];

        KexInit read = KexInit.Read(received, RemoteLimits.Default);

        // The buffer it came in belongs to the next packet now.
        received.AsSpan().Clear();
        Assert.Equal(sent, read.Payload.ToArray());
        Assert.Equal(firstPacketFollows, read.FirstPacketFollows);
        Assert.Equal(TenLists[0], string.Join(',', read.Lists.KeyExchanges));
        Assert.Equal(TenLists[1], string.Join(',', read.Lists.HostKeys));
        Assert.Equal(TenLists[2], string.Join(',', read.Lists.CiphersToServer));
        Assert.Equal(TenLists[3], string.Join(',', read.Lists.CiphersToClient));
        Assert.Equal(TenLists[4], string.Join(',', read.Lists.MacsToServer));
        Assert.Equal(TenLists[5], string.Join(',', read.Lists.MacsToClient));
        Assert.Equal(TenLists[6], string.Join(',', read.Lists.CompressionToServer));
        Assert.Equal(TenLists[7], string.Join(',', read.Lists.CompressionToClient));
    }

    [Fact]
    public void What_was_created_reads_back()
    {
        KexInit created = KexInit.Create(KexLists.Offer(SshAlgorithms.Modern, ["ssh-rsa"], ChaChaPlace.BehindGcm));

        KexInit read = KexInit.Read(created.Payload.Span, RemoteLimits.Default);

        Assert.Equal(created.Lists.KeyExchanges, read.Lists.KeyExchanges);
        Assert.Equal(created.Lists.HostKeys, read.Lists.HostKeys);
        Assert.Equal(created.Lists.CiphersToServer, read.Lists.CiphersToServer);
        Assert.Equal(created.Lists.CiphersToClient, read.Lists.CiphersToClient);
        Assert.Equal(created.Lists.MacsToServer, read.Lists.MacsToServer);
        Assert.Equal(created.Lists.MacsToClient, read.Lists.MacsToClient);
        Assert.Equal("none", Assert.Single(read.Lists.CompressionToServer));
        Assert.Equal("none", Assert.Single(read.Lists.CompressionToClient));
        Assert.False(read.FirstPacketFollows);
    }

    [Fact]
    public void A_kexinit_that_ends_early_or_goes_on_is_refused()
    {
        byte[] message = Message(TenLists);
        var endpoint = new RemoteEndpoint("host.test", 22);
        for (int length = 0; length < message.Length; length++)
        {
            RemoteProtocolException cut = Assert.Throws<RemoteProtocolException>(() =>
                KexInit.Read(message.AsSpan(0, length), RemoteLimits.Default, endpoint)
            );
            Assert.Equal(endpoint, cut.Endpoint);
            Assert.Null(cut.Limit);
        }

        Assert.Throws<RemoteProtocolException>(() => KexInit.Read([.. message, 0], RemoteLimits.Default));
    }

    // The languages count too, although nothing keeps them.
    [Fact]
    public void Each_of_the_ten_lists_is_held_to_the_limit()
    {
        var limits = new RemoteLimits { MaxNameListLength = 100 };
        for (int i = 0; i < 10; i++)
        {
            string[] lists = [.. TenLists];
            lists[i] = string.Join(',', new string('a', 60), new string('b', 39));
            Assert.Equal(100, lists[i].Length);
            Assert.Equal(17 + (4 * 10) + lists.Sum(list => list.Length) + 5, KexInit.Read(Message(lists), limits).Payload.Length);

            lists[i] += "b";
            RemoteProtocolException refused = Assert.Throws<RemoteProtocolException>(() => KexInit.Read(Message(lists), limits));
            Assert.Equal(nameof(RemoteLimits.MaxNameListLength), refused.Limit);
        }

        byte[] huge = Message(TenLists);
        BinaryPrimitives.WriteUInt32BigEndian(huge.AsSpan(17), uint.MaxValue);
        Assert.Equal(
            nameof(RemoteLimits.MaxNameListLength),
            Assert.Throws<RemoteProtocolException>(() => KexInit.Read(huge, RemoteLimits.Default)).Limit
        );
    }

    // RFC 4251 section 6: a name has 1 to 64 printable characters. Another one can match nothing and would only reach a log
    // line. The exchange hash takes the message as it was sent all the same.
    [Fact]
    public void A_name_that_is_none_is_left_out_of_the_lists_and_stays_in_the_payload()
    {
        string longest = new('x', 64);
        string[] lists = [.. TenLists];
        lists[0] = $"first,,two words,\u001b[2J,{longest}y,{longest},last";
        byte[] message = Message(lists);

        KexInit read = KexInit.Read(message, RemoteLimits.Default);

        Assert.Equal($"first,{longest},last", string.Join(',', read.Lists.KeyExchanges));
        Assert.Equal(message, read.Payload.ToArray());
    }

    // The message, put together here from the text of the RFC and not with the module's writer.
    private static byte[] Message(string[] lists, byte follows = 0, uint reserved = 0)
    {
        List<byte> message = [20, .. Enumerable.Range(0xC0, 16).Select(value => (byte)value)];
        foreach (string list in lists)
        {
            message.AddRange(BigEndian((uint)list.Length));
            message.AddRange(Encoding.ASCII.GetBytes(list));
        }

        message.Add(follows);
        message.AddRange(BigEndian(reserved));
        return [.. message];
    }

    private static byte[] BigEndian(uint value)
    {
        byte[] bytes = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        return bytes;
    }
}
