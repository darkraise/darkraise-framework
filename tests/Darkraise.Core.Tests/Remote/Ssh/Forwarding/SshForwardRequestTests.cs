using Darkraise.Remote;
using Darkraise.Remote.Ssh.Forwarding;

namespace Darkraise.Tests.Remote.Ssh.Forwarding;

public sealed class SshForwardRequestTests
{
    private static readonly SshForwardAddress Here = SshForwardAddress.Loopback(8080);
    private static readonly SshForwardAddress There = SshForwardAddress.Tcp("db.internal", 5432);

    // The longest path that Linux has, and the longest that a request takes.
    private static readonly string LongPath = "/" + new string('a', 4095);

    [Fact]
    public void A_request_says_who_listens_and_where_the_connections_lead()
    {
        SshForwardRequest local = SshForwardRequest.Local(Here, There);
        Assert.Equal(SshForwardKind.Local, local.Kind);
        Assert.Same(Here, local.Listen);
        Assert.Same(There, local.Target);
        Assert.False(local.ReplaceSocketFile);

        SshForwardRequest remote = SshForwardRequest.Remote(Here, There);
        Assert.Equal(SshForwardKind.Remote, remote.Kind);
        Assert.Same(Here, remote.Listen);
        Assert.Same(There, remote.Target);

        SshForwardRequest proxy = SshForwardRequest.Dynamic(Here);
        Assert.Equal(SshForwardKind.Dynamic, proxy.Kind);
        Assert.Same(Here, proxy.Listen);
        Assert.Null(proxy.Target);
    }

    [Fact]
    public void Requests_for_the_same_are_equal()
    {
        Assert.Equal(SshForwardRequest.Local(Here, There), SshForwardRequest.Local(SshForwardAddress.Loopback(8080), There));
        Assert.NotEqual(SshForwardRequest.Local(Here, There), SshForwardRequest.Remote(Here, There));

        SshForwardRequest plain = SshForwardRequest.Dynamic(SshForwardAddress.UnixSocket("/run/app.sock"));
        SshForwardRequest replacing = plain with { ReplaceSocketFile = true };
        Assert.True(replacing.ReplaceSocketFile);
        Assert.NotEqual(plain, replacing);
    }

    [Fact]
    public void A_forward_listens_on_every_address_and_on_any_port_but_connects_to_one()
    {
        SshForwardAddress[] listens =
        [
            SshForwardAddress.Any(0),
            SshForwardAddress.Any(80),
            SshForwardAddress.Tcp("host", 0),
            SshForwardAddress.UnixSocket(LongPath),
        ];
        foreach (SshForwardAddress listen in listens)
        {
            Assert.Same(listen, SshForwardRequest.Local(listen, There).Listen);
            Assert.Same(listen, SshForwardRequest.Remote(listen, There).Listen);
            Assert.Same(listen, SshForwardRequest.Dynamic(listen).Listen);
        }

        SshForwardAddress[] noTargets =
        [
            SshForwardAddress.Any(80),
            SshForwardAddress.Loopback(0),
            SshForwardAddress.Tcp("host", 0),
            SshForwardAddress.UnixSocket(LongPath + "a"),
        ];
        foreach (SshForwardAddress target in noTargets)
        {
            Assert.Equal("target", Assert.Throws<ArgumentException>(() => SshForwardRequest.Local(Here, target)).ParamName);
            Assert.Equal("target", Assert.Throws<ArgumentException>(() => SshForwardRequest.Remote(Here, target)).ParamName);
        }
    }

    // The limit is one of bytes: each of these letters has two in UTF-8.
    [Fact]
    public void A_path_that_no_system_has_is_not_listened_on()
    {
        foreach (string path in new[] { LongPath + "a", "/" + new string('é', 2048) })
        {
            SshForwardAddress listen = SshForwardAddress.UnixSocket(path);
            Assert.Equal("listen", Assert.Throws<ArgumentException>(() => SshForwardRequest.Local(listen, There)).ParamName);
            Assert.Equal("listen", Assert.Throws<ArgumentException>(() => SshForwardRequest.Remote(listen, There)).ParamName);
            Assert.Equal("listen", Assert.Throws<ArgumentException>(() => SshForwardRequest.Dynamic(listen)).ParamName);
        }
    }

    [Fact]
    public void Null_is_no_address()
    {
        Assert.Equal("listen", Assert.Throws<ArgumentNullException>(() => SshForwardRequest.Local(null!, There)).ParamName);
        Assert.Equal("target", Assert.Throws<ArgumentNullException>(() => SshForwardRequest.Local(Here, null!)).ParamName);
        Assert.Equal("listen", Assert.Throws<ArgumentNullException>(() => SshForwardRequest.Remote(null!, There)).ParamName);
        Assert.Equal("target", Assert.Throws<ArgumentNullException>(() => SshForwardRequest.Remote(Here, null!)).ParamName);
        Assert.Equal("listen", Assert.Throws<ArgumentNullException>(() => SshForwardRequest.Dynamic(null!)).ParamName);
        var connection = new SshForwardConnection("127.0.0.1:51234", There);
        var failure = new RemoteConnectionException("Nobody is there.", isTransient: true);
        Assert.Equal(
            "connection",
            Assert.Throws<ArgumentNullException>(() => new SshForwardConnectionFailedEventArgs(null!, failure)).ParamName
        );
        Assert.Equal(
            "failure",
            Assert.Throws<ArgumentNullException>(() => new SshForwardConnectionFailedEventArgs(connection, null!)).ParamName
        );
        Assert.Equal("originator", Assert.Throws<ArgumentNullException>(() => new SshForwardConnection(null!, There)).ParamName);
    }

    // What the handlers are given, made as a test of an application makes it.
    [Fact]
    public void A_test_can_make_what_a_handler_is_told()
    {
        var connection = new SshForwardConnection("127.0.0.1:51234", There);
        var failure = new RemoteConnectionException("Nobody is there.", isTransient: true);

        var told = new SshForwardConnectionFailedEventArgs(connection, failure);
        var end = new SshForwardStateEventArgs(SshForwardState.Failed, boundTo: null, failure);

        Assert.Same(connection, told.Connection);
        Assert.Same(failure, told.Failure);
        Assert.Same(failure, end.Failure);
        Assert.Equal("127.0.0.1:51234", connection.Originator);
        Assert.Same(There, connection.Target);
        Assert.Equal(0, connection.BytesSent);
        Assert.Equal(0, connection.BytesReceived);
        Assert.Null(new SshForwardConnection("", target: null).Target);

        // No forward counts them, and the connection does all the same.
        connection.CountSent(3);
        connection.CountReceived(5);
        Assert.Equal(3, connection.BytesSent);
        Assert.Equal(5, connection.BytesReceived);
    }
}
