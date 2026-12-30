using System.Buffers.Binary;
using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Tests.Remote.Ssh.Transport;

public sealed class SshServerExtensionsTests
{
    private const string Algorithms = "ssh-ed25519,ecdsa-sha2-nistp256,rsa-sha2-512,rsa-sha2-256";

    private static readonly RemoteEndpoint Endpoint = new("host.test", 22);

    // RFC 8308 section 2.5: the order means nothing, and a name that is not known is passed over with its value, which may hold
    // any bytes. The value of server-sig-algs is the name-list itself.
    [Fact]
    public void The_signature_algorithms_are_found_among_other_extensions()
    {
        (string Name, string Value) announced = ("server-sig-algs", Algorithms);
        (string Name, string Value) ping = ("ping@openssh.com", "0");
        (string Name, string Value) binary = ("no-such-thing", "\0\0\u00ff\0server-sig-algs\0");
        (string Name, string Value) empty = ("", "");
        foreach (
            byte[] message in new[]
            {
                Message(1, announced),
                Message(4, announced, ping, binary, empty),
                Message(4, empty, binary, ping, announced),
            }
        )
        {
            SshServerExtensions read = SshServerExtensions.Read(message, RemoteLimits.Default, Endpoint);

            Assert.NotNull(read.SignatureAlgorithms);
            Assert.Equal(Algorithms, string.Join(',', read.SignatureAlgorithms));
        }
    }

    // RFC 9987 section 7: the value is the version, and there is no other than "0". What a later one would mean nobody knows, so
    // it is as if the server had said nothing.
    [Theory]
    [InlineData("0", true)]
    [InlineData("", false)]
    [InlineData("1", false)]
    [InlineData("00", false)]
    [InlineData("0 ", false)]
    public void Agent_forwarding_counts_in_the_one_version_there_is(string value, bool expected)
    {
        (string Name, string Value) forward = ("agent-forward", value);
        (string Name, string Value) algorithms = ("server-sig-algs", Algorithms);
        foreach (
            byte[] message in new[]
            {
                Message(1, forward),
                Message(3, forward, ("ping@openssh.com", "0"), algorithms),
                Message(2, algorithms, forward),
            }
        )
        {
            Assert.Equal(expected, SshServerExtensions.Read(message, RemoteLimits.Default, Endpoint).AgentForward);
        }

        SshServerExtensions both = SshServerExtensions.Read(Message(2, algorithms, forward), RemoteLimits.Default, Endpoint);
        Assert.Equal(Algorithms, string.Join(',', both.SignatureAlgorithms!));
    }

    [Fact]
    public void A_server_that_does_not_name_agent_forwarding_has_not_announced_it()
    {
        Assert.False(SshServerExtensions.None.AgentForward);
        foreach (string name in new[] { "ping@openssh.com", "agent-forward@openssh.com", "agent-forwar", "Agent-Forward" })
        {
            Assert.False(SshServerExtensions.Read(Message(1, (name, "0")), RemoteLimits.Default, Endpoint).AgentForward);
        }
    }

    // An empty list says that no key is taken; no list says nothing.
    [Fact]
    public void A_list_that_was_not_announced_is_not_an_empty_one()
    {
        Assert.Null(SshServerExtensions.None.SignatureAlgorithms);
        Assert.Null(SshServerExtensions.Read(Message(0), RemoteLimits.Default, Endpoint).SignatureAlgorithms);
        Assert.Null(
            SshServerExtensions.Read(Message(1, ("ping@openssh.com", "0")), RemoteLimits.Default, Endpoint).SignatureAlgorithms
        );

        SshServerExtensions empty = SshServerExtensions.Read(Message(1, ("server-sig-algs", "")), RemoteLimits.Default, Endpoint);

        Assert.NotNull(empty.SignatureAlgorithms);
        Assert.Empty(empty.SignatureAlgorithms);
    }

    // OpenSSH's PROTOCOL section 3.1: the value is the version, and there is no other than "0". What a later one would mean
    // nobody knows, so it is as if the server had said nothing.
    [Theory]
    [InlineData("0", true)]
    [InlineData("", false)]
    [InlineData("1", false)]
    [InlineData("00", false)]
    [InlineData("0 ", false)]
    [InlineData("\0", false)]
    public void A_login_bound_to_the_host_key_counts_in_the_one_version_there_is(string value, bool expected)
    {
        (string Name, string Value) hostBound = ("publickey-hostbound@openssh.com", value);
        (string Name, string Value) algorithms = ("server-sig-algs", Algorithms);
        foreach (
            byte[] message in new[]
            {
                Message(1, hostBound),
                Message(3, hostBound, ("ping@openssh.com", "0"), algorithms),
                Message(2, algorithms, hostBound),
            }
        )
        {
            Assert.Equal(expected, SshServerExtensions.Read(message, RemoteLimits.Default, Endpoint).HostBoundPublicKey);
        }

        SshServerExtensions both = SshServerExtensions.Read(Message(2, algorithms, hostBound), RemoteLimits.Default, Endpoint);
        Assert.Equal(Algorithms, string.Join(',', both.SignatureAlgorithms!));
        byte[] whole = Message(1, hostBound);
        for (int length = 0; length < whole.Length; length++)
        {
            Assert.Throws<RemoteProtocolException>(() =>
                SshServerExtensions.Read(whole.AsSpan(0, length), RemoteLimits.Default, Endpoint)
            );
        }
    }

    // The method that a client then asks for has -v00 in its name, and the extension has not.
    [Fact]
    public void A_server_that_does_not_name_the_host_bound_login_has_not_announced_it()
    {
        Assert.False(SshServerExtensions.None.HostBoundPublicKey);
        foreach (
            string name in new[]
            {
                "ping@openssh.com",
                "publickey-hostbound",
                "publickey-hostbound-v00@openssh.com",
                "publickey-hostbound@openssh.co",
                "Publickey-Hostbound@openssh.com",
            }
        )
        {
            Assert.False(SshServerExtensions.Read(Message(1, (name, "0")), RemoteLimits.Default, Endpoint).HostBoundPublicKey);
        }
    }

    [Fact]
    public void A_message_that_ends_early_or_goes_on_is_refused()
    {
        byte[] message = Message(3, ("server-sig-algs", Algorithms), ("agent-forward", "0"), ("ping@openssh.com", "0"));
        for (int length = 0; length < message.Length; length++)
        {
            RemoteProtocolException cut = Assert.Throws<RemoteProtocolException>(() =>
                SshServerExtensions.Read(message.AsSpan(0, length), RemoteLimits.Default, Endpoint)
            );
            Assert.Equal(Endpoint, cut.Endpoint);
        }

        Assert.Throws<RemoteProtocolException>(() => SshServerExtensions.Read([.. message, 0], RemoteLimits.Default, Endpoint));
    }

    // The count is the peer's number: nothing is sized by it, and it has to be the number of entries.
    [Theory]
    [InlineData(0u)]
    [InlineData(2u)]
    [InlineData(uint.MaxValue)]
    public void A_count_that_is_not_that_of_the_entries_is_refused(uint count)
    {
        byte[] message = Message(count, ("server-sig-algs", Algorithms));

        Assert.Throws<RemoteProtocolException>(() => SshServerExtensions.Read(message, RemoteLimits.Default, Endpoint));
    }

    [Fact]
    public void The_list_is_held_to_the_limit_and_an_unknown_value_is_not()
    {
        var limits = new RemoteLimits { MaxNameListLength = 20 };
        string value = "ssh-ed25519,ssh-rsas";
        Assert.Equal(20, value.Length);
        Assert.NotNull(SshServerExtensions.Read(Message(1, ("server-sig-algs", value)), limits, Endpoint).SignatureAlgorithms);
        Assert.Null(SshServerExtensions.Read(Message(1, ("other", value + "x")), limits, Endpoint).SignatureAlgorithms);

        RemoteProtocolException refused = Assert.Throws<RemoteProtocolException>(() =>
            SshServerExtensions.Read(Message(1, ("server-sig-algs", value + "x")), limits, Endpoint)
        );

        Assert.Equal(nameof(RemoteLimits.MaxNameListLength), refused.Limit);
        Assert.Equal(Endpoint, refused.Endpoint);
    }

    // byte 7, uint32 count, then `string name, string value` for each entry (RFC 8308 section 2.3).
    private static byte[] Message(uint count, params (string Name, string Value)[] extensions)
    {
        List<byte> message = [7, .. BigEndian(count)];
        foreach ((string name, string value) in extensions)
        {
            message.AddRange(BigEndian((uint)name.Length));
            message.AddRange(Encoding.Latin1.GetBytes(name));
            message.AddRange(BigEndian((uint)value.Length));
            message.AddRange(Encoding.Latin1.GetBytes(value));
        }

        return [.. message];
    }

    private static byte[] BigEndian(uint value)
    {
        byte[] bytes = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        return bytes;
    }
}
