using Darkraise.Net.Models;

namespace Darkraise.Tests.Net;

public sealed class ProxyModelTests
{
    [Theory]
    [InlineData("8.8.8.8:3128", "8.8.8.8", 3128, "http://8.8.8.8:3128/")]
    [InlineData("proxy-1.example:1", "proxy-1.example", 1, "http://proxy-1.example:1/")]
    [InlineData("[2001:4860:4860::8888]:65535", "2001:4860:4860::8888", 65535, "http://[2001:4860:4860::8888]:65535/")]
    public void A_parsed_proxy_becomes_a_web_proxy_and_its_text_reads_back(string text, string host, int port, string address)
    {
        Assert.True(ProxyModel.TryParse(text, out var proxy));

        Assert.Equal(host, proxy!.Host);
        Assert.Equal(port, proxy.Port);
        Assert.Equal(address, proxy.ToWebProxy().Address!.AbsoluteUri);
        Assert.Equal(text, proxy.ToString());
    }

    [Fact]
    public void Brackets_that_a_host_has_already_are_not_doubled()
    {
        var proxy = new ProxyModel { Host = "[2001:4860:4860::8888]", Port = 8080 };

        Assert.Equal("[2001:4860:4860::8888]:8080", proxy.ToString());
        Assert.Equal("http://[2001:4860:4860::8888]:8080/", proxy.ToWebProxy().Address!.AbsoluteUri);
    }

    [Theory]
    [InlineData("localhost.")]
    [InlineData("foo.localhost")]
    [InlineData("A.B.LocalHost.")]
    [InlineData("10.0.0.1.")]
    [InlineData("[::1%1]")]
    [InlineData("[::1%lo]")]
    [InlineData("[fe80::1%25eth0]")]
    [InlineData("[::ffff:127.0.0.1%1]")]
    public void Names_of_this_machine_and_an_address_with_a_dot_behind_are_private(string host)
    {
        Assert.True(ProxyModel.IsPrivateOrReservedAddress(host));
        Assert.False(ProxyModel.TryParse(host + ":3128", out _));
    }

    [Theory]
    [InlineData("")]
    [InlineData(".")]
    [InlineData("notlocalhost")]
    [InlineData("localhost.example")]
    [InlineData("proxy.example.")]
    [InlineData("8.8.8.8.")]
    public void Names_that_only_look_like_them_are_not(string host)
    {
        Assert.False(ProxyModel.IsPrivateOrReservedAddress(host));
    }
}
