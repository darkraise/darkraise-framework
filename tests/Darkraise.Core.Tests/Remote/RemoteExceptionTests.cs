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
