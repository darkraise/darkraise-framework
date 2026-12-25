using Darkraise.Remote;
using Darkraise.Remote.Ssh.Forwarding;

namespace Darkraise.Tests.Remote.Ssh.Forwarding;

public sealed class SshForwardAddressTests
{
    [Fact]
    public void Each_kind_of_address_says_what_it_is()
    {
        (SshForwardAddress Address, string? Host, int Port, string? Path, string Text)[] rows =
        [
            (SshForwardAddress.Loopback(8080), "localhost", 8080, null, "localhost:8080"),
            (SshForwardAddress.Any(8080), "*", 8080, null, "*:8080"),
            (SshForwardAddress.Tcp("db.internal", 5432), "db.internal", 5432, null, "db.internal:5432"),
            (SshForwardAddress.Tcp("192.0.2.7", 80), "192.0.2.7", 80, null, "192.0.2.7:80"),
            (SshForwardAddress.Tcp("::1", 80), "::1", 80, null, "[::1]:80"),
            (SshForwardAddress.Tcp("[::1]", 80), "::1", 80, null, "[::1]:80"),
            (SshForwardAddress.Tcp("[fe80::1%eth0]", 0), "fe80::1%eth0", 0, null, "[fe80::1%eth0]:0"),
            (SshForwardAddress.UnixSocket("/run/app.sock"), null, 0, "/run/app.sock", "/run/app.sock"),
        ];
        foreach ((SshForwardAddress address, string? host, int port, string? path, string text) in rows)
        {
            Assert.Equal(host, address.Host);
            Assert.Equal(port, address.Port);
            Assert.Equal(path, address.Path);
            Assert.Equal(text, address.ToString());
        }
    }

    // Port 0 asks whoever listens for a free one.
    [Fact]
    public void A_port_is_from_0_to_65535()
    {
        Func<int, SshForwardAddress>[] kinds =
        [
            SshForwardAddress.Loopback,
            SshForwardAddress.Any,
            port => SshForwardAddress.Tcp("example.org", port),
        ];
        foreach (Func<int, SshForwardAddress> create in kinds)
        {
            Assert.Equal(0, create(0).Port);
            Assert.Equal(65_535, create(65_535).Port);
            foreach (int port in new[] { int.MinValue, -1, 65_536, int.MaxValue })
            {
                Assert.Equal("port", Assert.Throws<ArgumentOutOfRangeException>(() => create(port)).ParamName);
            }
        }
    }

    // RemoteEndpointTests holds the rules for a host one by one.
    [Fact]
    public void A_host_is_taken_where_an_endpoint_takes_it()
    {
        string[] hosts =
        [
            "example.org",
            "example.org.",
            "localhost",
            "127.1",
            "a-b_c.example",
            "b\u00FCcher.example",
            "::",
            "[::]",
            "::ffff:192.0.2.7",
            "fe80::1%7",
            new string('a', 255),
            new string('a', 256),
            "*",
            "",
            " ",
            "a b",
            "a,b",
            "a\nb",
            "a\0b",
            "a@b",
            "a/b",
            "a\u200Bb",
            "-oProxyCommand=x",
            "example.org:22",
            "[::1]:22",
            "[example.org]",
            "[[::1]]",
            "[]",
        ];
        var wrong = new List<string>();
        foreach (string host in hosts)
        {
            bool isTaken = Record.Exception(() => new RemoteEndpoint(host, 22)) is null;
            Exception? refusal = Record.Exception(() => SshForwardAddress.Tcp(host, 22));
            if (isTaken ? refusal is not null : refusal is not ArgumentException)
            {
                wrong.Add($"\"{RemoteText.Escape(host, 32)}\": {refusal?.GetType().Name ?? "taken"}");
            }
        }

        Assert.True(wrong.Count == 0, string.Join("; ", wrong));
        Assert.Equal("host", Assert.Throws<ArgumentNullException>(() => SshForwardAddress.Tcp(null!, 22)).ParamName);
    }

    // "*" would listen on every address where its reader meant a host, so only the factory with that name makes it.
    [Fact]
    public void Every_address_and_none_are_no_hosts()
    {
        Assert.Throws<ArgumentException>(() => SshForwardAddress.Tcp("*", 80));
        Assert.Throws<ArgumentException>(() => SshForwardAddress.Tcp("", 80));
    }

    [Fact]
    public void A_path_is_kept_as_it_is()
    {
        foreach (
            string path in new[] { "/run/app.sock", "app.sock", @"C:\Temp\app.sock", "/tmp/caf\u00E9 1", "/tmp/\u001B[2J\n" }
        )
        {
            SshForwardAddress address = SshForwardAddress.UnixSocket(path);

            Assert.Equal(path, address.Path);
            Assert.Equal(path, address.ToString());
        }
    }

    // A system reads a path to its first U+0000, and would make or open another socket than the text names.
    [Fact]
    public void A_path_is_not_empty_and_holds_no_zero()
    {
        Assert.Equal("path", Assert.Throws<ArgumentNullException>(() => SshForwardAddress.UnixSocket(null!)).ParamName);
        foreach (string path in new[] { "", "\0", "/run/app.sock\0", "/run/\0app.sock", "\0app" })
        {
            Assert.Equal("path", Assert.Throws<ArgumentException>(() => SshForwardAddress.UnixSocket(path)).ParamName);
        }
    }

    [Fact]
    public void Two_addresses_are_equal_when_they_are_written_alike()
    {
        Assert.Equal(SshForwardAddress.Tcp("localhost", 80), SshForwardAddress.Loopback(80));
        Assert.Equal(SshForwardAddress.Tcp("[::1]", 80), SshForwardAddress.Tcp("::1", 80));
        Assert.Equal(SshForwardAddress.Tcp("[::1]", 80).GetHashCode(), SshForwardAddress.Tcp("::1", 80).GetHashCode());
        Assert.Equal(SshForwardAddress.UnixSocket("/run/a"), SshForwardAddress.UnixSocket("/run/a"));

        Assert.NotEqual(SshForwardAddress.Loopback(80), SshForwardAddress.Loopback(81));
        Assert.NotEqual(SshForwardAddress.Loopback(80), SshForwardAddress.Any(80));
        Assert.NotEqual(SshForwardAddress.UnixSocket("/run/a"), SshForwardAddress.UnixSocket("/run/A"));
        Assert.NotEqual(SshForwardAddress.UnixSocket("localhost"), SshForwardAddress.Loopback(0));
    }

    // An init accessor would let a with expression put in what the factories refuse.
    [Fact]
    public void Nothing_of_an_address_can_be_set()
    {
        Assert.False(typeof(SshForwardAddress).GetProperty(nameof(SshForwardAddress.Host))!.CanWrite);
        Assert.False(typeof(SshForwardAddress).GetProperty(nameof(SshForwardAddress.Port))!.CanWrite);
        Assert.False(typeof(SshForwardAddress).GetProperty(nameof(SshForwardAddress.Path))!.CanWrite);
    }
}
