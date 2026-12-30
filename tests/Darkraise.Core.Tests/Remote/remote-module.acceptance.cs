using Darkraise.Remote;

namespace Darkraise.Tests.Remote;

// Acceptance tests A13 and A14 of the Remote module design, written from its text.
public class RemoteModuleAcceptanceTests
{
    [Fact]
    public void a13_an_empty_host_is_refused()
    {
        Assert.ThrowsAny<ArgumentException>(() => new RemoteEndpoint("", 22));
    }

    [Fact]
    public void a13_port_zero_and_port_65536_are_refused()
    {
        Assert.ThrowsAny<ArgumentException>(() => new RemoteEndpoint("example.org", 0));
        Assert.ThrowsAny<ArgumentException>(() => new RemoteEndpoint("example.org", 65536));
        Assert.ThrowsAny<ArgumentException>(() => new RemoteEndpoint("example.org", -1));
    }

    [Fact]
    public void a13_ports_1_and_65535_are_accepted()
    {
        var lowest = new RemoteEndpoint("example.org", 1);
        var highest = new RemoteEndpoint("example.org", 65535);

        Assert.Equal("example.org", lowest.Host);
        Assert.Equal(1, lowest.Port);
        Assert.Equal("example.org", highest.Host);
        Assert.Equal(65535, highest.Port);
    }

    [Fact]
    public void a13_to_string_gives_host_and_port_and_brackets_an_ipv6_literal()
    {
        Assert.Equal("example.org:22", new RemoteEndpoint("example.org", 22).ToString());
        Assert.Equal("[::1]:22", new RemoteEndpoint("::1", 22).ToString());
        Assert.Equal("[2001:db8::1]:2222", new RemoteEndpoint("2001:db8::1", 2222).ToString());
    }

    [Fact]
    public void a13_two_endpoints_with_the_same_host_and_port_are_equal()
    {
        var first = new RemoteEndpoint("example.org", 22);
        var same = new RemoteEndpoint("example.org", 22);

        Assert.Equal(first, same);
        Assert.True(first.Equals(same));
        Assert.True(first == same);
        Assert.Equal(first.GetHashCode(), same.GetHashCode());
        Assert.NotEqual(first, new RemoteEndpoint("example.org", 23));
        Assert.NotEqual(first, new RemoteEndpoint("example.com", 22));
    }

    [Fact]
    public void a14_each_derived_type_is_a_remote_exception_and_keeps_its_message_inner_exception_and_endpoint()
    {
        var endpoint = new RemoteEndpoint("example.org", 22);
        var inner = new InvalidOperationException("inner");
        RemoteException[] full =
        [
            new RemoteConnectionException("message", false, endpoint, inner),
            new RemoteProtocolException("message", endpoint, inner),
            new RemoteHostKeyException("message", endpoint, inner),
            new RemoteAuthenticationException("message", endpoint, inner),
            new RemoteTimeoutException("message", endpoint, inner),
        ];

        foreach (RemoteException exception in full)
        {
            Assert.IsAssignableFrom<RemoteException>(exception);
            Assert.IsAssignableFrom<Exception>(exception);
            Assert.Equal("message", exception.Message);
            Assert.Same(inner, exception.InnerException);
            Assert.Equal(endpoint, exception.Endpoint);
        }
        Assert.Equal(5, full.Select(exception => exception.GetType()).Distinct().Count());
        Assert.All(full, exception => Assert.NotEqual(typeof(RemoteException), exception.GetType()));
    }

    [Fact]
    public void a14_the_endpoint_and_the_inner_exception_are_optional()
    {
        RemoteException[] bare =
        [
            new RemoteException("message", true),
            new RemoteConnectionException("message", true),
            new RemoteProtocolException("message"),
            new RemoteHostKeyException("message"),
            new RemoteAuthenticationException("message"),
            new RemoteTimeoutException("message"),
        ];

        foreach (RemoteException exception in bare)
        {
            Assert.Equal("message", exception.Message);
            Assert.Null(exception.InnerException);
            Assert.Null(exception.Endpoint);
        }
    }

    [Fact]
    public void a14_is_transient_is_false_for_protocol_host_key_and_authentication_and_true_for_timeout()
    {
        Assert.False(new RemoteProtocolException("message").IsTransient);
        Assert.False(new RemoteHostKeyException("message").IsTransient);
        Assert.False(new RemoteAuthenticationException("message").IsTransient);
        Assert.True(new RemoteTimeoutException("message").IsTransient);
    }

    [Fact]
    public void a14_the_base_and_the_connection_exception_report_what_the_constructor_was_given()
    {
        Assert.True(new RemoteException("message", true).IsTransient);
        Assert.False(new RemoteException("message", false).IsTransient);
        Assert.True(new RemoteConnectionException("message", true).IsTransient);
        Assert.False(new RemoteConnectionException("message", false).IsTransient);
    }
}
