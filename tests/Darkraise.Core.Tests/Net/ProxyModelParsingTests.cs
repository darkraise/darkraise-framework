using Darkraise.Net.Models;

namespace Darkraise.Tests.Net;

public class ProxyModelParsingTests
{
    [Theory]
    [InlineData("100.64.0.1")] // carrier-grade NAT
    [InlineData("192.0.2.5")] // documentation range
    [InlineData("198.18.0.1")] // benchmarking range
    [InlineData("224.0.0.1")] // multicast
    [InlineData("255.255.255.255")] // broadcast
    [InlineData("fc00::1")] // IPv6 unique local
    [InlineData("fe80::1")] // IPv6 link-local
    [InlineData("::")] // IPv6 unspecified
    [InlineData("::ffff:10.0.0.1")] // IPv4-mapped private address
    public void IsPrivateOrReservedAddress_CoversReservedRanges(string host)
    {
        Assert.True(ProxyModel.IsPrivateOrReservedAddress(host));
    }

    [Theory]
    [InlineData("8.8.8.8")]
    [InlineData("2001:4860:4860::8888")]
    public void IsPrivateOrReservedAddress_AllowsPublicAddresses(string host)
    {
        Assert.False(ProxyModel.IsPrivateOrReservedAddress(host));
    }

    [Fact]
    public void TryParse_BracketedIPv6_KeepsTheWholeAddress()
    {
        Assert.True(ProxyModel.TryParse("[2001:4860:4860::8888]:8080", out var proxy));

        Assert.Equal("2001:4860:4860::8888", proxy!.Host);
        Assert.Equal(8080, proxy.Port);
    }

    [Fact]
    public void TryParse_BracketedPrivateIPv6_IsRejected()
    {
        Assert.False(ProxyModel.TryParse("[fc00::1]:8080", out _));
    }

    [Fact]
    public void TryParse_UnbracketedIPv6_IsRejectedAsAmbiguous()
    {
        // Splitting on the last colon would have yielded the host "fc00:" and slipped past
        // the reserved-range check.
        Assert.False(ProxyModel.TryParse("fc00::1:8080", out _));
    }

    [Fact]
    public void TryParse_PlainIPv4_StillWorks()
    {
        Assert.True(ProxyModel.TryParse("8.8.8.8:3128", out var proxy));

        Assert.Equal("8.8.8.8", proxy!.Host);
        Assert.Equal(3128, proxy.Port);
    }
}
