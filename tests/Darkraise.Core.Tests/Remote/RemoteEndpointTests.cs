using Darkraise.Remote;

namespace Darkraise.Tests.Remote;

public class RemoteEndpointTests
{
    [Fact]
    public void Constructor_RejectsAnEmptyHostAndAPortOutsideTheRange()
    {
        Assert.Throws<ArgumentException>(() => new RemoteEndpoint("", 22));
        Assert.Throws<ArgumentNullException>(() => new RemoteEndpoint(null!, 22));
        Assert.Throws<ArgumentOutOfRangeException>(() => new RemoteEndpoint("example.org", 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new RemoteEndpoint("example.org", 65536));

        var lowest = new RemoteEndpoint("example.org", 1);
        Assert.Equal("example.org", lowest.Host);
        Assert.Equal(1, lowest.Port);

        var highest = new RemoteEndpoint("example.org", 65535);
        Assert.Equal("example.org", highest.Host);
        Assert.Equal(65535, highest.Port);
    }

    [Fact]
    public void ToString_PutsAnIpv6LiteralInBrackets()
    {
        Assert.Equal("example.org:22", new RemoteEndpoint("example.org", 22).ToString());
        Assert.Equal("192.0.2.1:22", new RemoteEndpoint("192.0.2.1", 22).ToString());
        Assert.Equal("[::1]:22", new RemoteEndpoint("::1", 22).ToString());
    }

    [Fact]
    public void ToString_KeepsAHostAlreadyInBrackets()
    {
        Assert.Equal("[::1]:22", new RemoteEndpoint("[::1]", 22).ToString());
    }

    [Fact]
    public void Endpoints_WithTheSameHostAndPortAreEqual()
    {
        var first = new RemoteEndpoint("example.org", 22);
        var second = new RemoteEndpoint("example.org", 22);

        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
        Assert.NotEqual(first, new RemoteEndpoint("example.org", 23));
        Assert.NotEqual(first, new RemoteEndpoint("example.net", 22));
    }
}
