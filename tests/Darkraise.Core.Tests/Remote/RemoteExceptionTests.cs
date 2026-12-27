using Darkraise.Remote;

namespace Darkraise.Tests.Remote;

public class RemoteExceptionTests
{
    [Theory]
    [InlineData("connection")]
    [InlineData("protocol")]
    [InlineData("host key")]
    [InlineData("authentication")]
    [InlineData("timeout")]
    public void EveryDerivedType_IsARemoteExceptionAndKeepsItsMembers(string kind)
    {
        var endpoint = new RemoteEndpoint("example.org", 22);
        var inner = new InvalidOperationException("inner");

        Exception full = Create(kind, "m", endpoint, inner);
        var remote = Assert.IsAssignableFrom<RemoteException>(full);
        Assert.Equal(ExpectedType(kind), full.GetType());
        Assert.Equal("m", remote.Message);
        Assert.Equal(endpoint, remote.Endpoint);
        Assert.Same(inner, remote.InnerException);

        var bare = Create(kind, "m", null, null);
        Assert.Equal("m", bare.Message);
        Assert.Null(bare.Endpoint);
        Assert.Null(bare.InnerException);
    }

    [Fact]
    public void IsTransient_IsFixedByTheTypeOrGivenToTheConstructor()
    {
        Assert.False(new RemoteProtocolException("m").IsTransient);
        Assert.False(new RemoteHostKeyException("m").IsTransient);
        Assert.False(new RemoteAuthenticationException("m").IsTransient);
        Assert.True(new RemoteTimeoutException("m").IsTransient);

        Assert.True(new RemoteException("m", true).IsTransient);
        Assert.False(new RemoteException("m", false).IsTransient);
        Assert.True(new RemoteConnectionException("m", true).IsTransient);
        Assert.False(new RemoteConnectionException("m", false).IsTransient);
    }

    // The module hands out streams, and code that uses a Stream catches IOException.
    [Fact]
    public void WhoeverCatchesAnIOException_CatchesEveryFailureUnchanged()
    {
        RemoteException[] failures =
        [
            new("m", true),
            Create("connection", "m", null, null),
            Create("protocol", "m", null, null),
            Create("host key", "m", null, null),
            Create("authentication", "m", null, null),
            Create("timeout", "m", null, null),
        ];

        foreach (RemoteException failure in failures)
        {
            IOException caught = Assert.ThrowsAny<IOException>(() => Throw(failure));
            Assert.Same(failure, caught);
        }

        static void Throw(Exception failure) => throw failure;
    }

    [Fact]
    public void AConnectionException_CarriesThePhaseAndTheFarEndsDisconnect()
    {
        var bare = new RemoteConnectionException("m", true);
        Assert.Null(bare.Phase);
        Assert.Null(bare.DisconnectCode);
        Assert.Null(bare.DisconnectMessage);

        var full = new RemoteConnectionException("m", false)
        {
            Phase = RemotePhase.ProxyHandshake,
            DisconnectCode = unchecked((int)0xFFFFFFFE),
            DisconnectMessage = @"Too many authentication failures\r\n",
        };
        Assert.Equal(RemotePhase.ProxyHandshake, full.Phase);
        Assert.Equal(-2, full.DisconnectCode);
        Assert.Equal(@"Too many authentication failures\r\n", full.DisconnectMessage);
    }

    [Fact]
    public void ATimeoutException_CarriesThePhase() =>
        Assert.Equal(RemotePhase.Rekeying, new RemoteTimeoutException("m") { Phase = RemotePhase.Rekeying }.Phase);

    [Fact]
    public void ATimeoutException_WithoutAPhaseSaysNone() => Assert.Null(new RemoteTimeoutException("m").Phase);

    // RFC 4253 section 11.1: 2 is SSH_DISCONNECT_PROTOCOL_ERROR, 5 SSH_DISCONNECT_MAC_ERROR.
    [Fact]
    public void AProtocolException_IsAProtocolErrorUnlessItSaysOtherwise()
    {
        var broken = new RemoteProtocolException("m");
        Assert.Equal(2, broken.CodeToSend);
        Assert.Null(broken.Limit);

        Assert.Equal(5, new RemoteProtocolException("m") { CodeToSend = 5 }.CodeToSend);
    }

    [Fact]
    public void AnExceededLimit_IsNamedWithTheValueItHas()
    {
        var endpoint = new RemoteEndpoint("example.org", 22);

        RemoteProtocolException exceeded = RemoteProtocolException.Exceeds(
            nameof(RemoteLimits.MaxTotalWindow),
            RemoteLimits.Default.MaxTotalWindow,
            endpoint
        );

        Assert.Contains("MaxTotalWindow is 268435456", exceeded.Message, StringComparison.Ordinal);
        Assert.Equal("MaxTotalWindow", exceeded.Limit);
        Assert.Equal(endpoint, exceeded.Endpoint);
        Assert.Equal(2, exceeded.CodeToSend);
        Assert.False(exceeded.IsTransient);
        Assert.Null(RemoteProtocolException.Exceeds(nameof(RemoteLimits.MaxKeyFileLength), 1, null).Endpoint);
    }

    private static RemoteException Create(string kind, string message, RemoteEndpoint? endpoint, Exception? inner) =>
        kind switch
        {
            "connection" => new RemoteConnectionException(message, false, endpoint, inner),
            "protocol" => new RemoteProtocolException(message, endpoint, inner),
            "host key" => new RemoteHostKeyException(message, endpoint, inner),
            "authentication" => new RemoteAuthenticationException(message, endpoint, inner),
            "timeout" => new RemoteTimeoutException(message, endpoint, inner),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown exception kind."),
        };

    private static Type ExpectedType(string kind) =>
        kind switch
        {
            "connection" => typeof(RemoteConnectionException),
            "protocol" => typeof(RemoteProtocolException),
            "host key" => typeof(RemoteHostKeyException),
            "authentication" => typeof(RemoteAuthenticationException),
            "timeout" => typeof(RemoteTimeoutException),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown exception kind."),
        };
}
