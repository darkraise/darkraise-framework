using System.Net;
using System.Net.Sockets;
using Darkraise.Net;
using Darkraise.Tests.Net.Routing;

namespace Darkraise.Tests.Net;

// No name leaves the process: each lookup is the test's.
public sealed class DnsHelperTests
{
    private const string Host = "host.test";
    private const string Literal = "192.0.2.9";

    private static readonly IPAddress Address = IPAddress.Parse(Literal);

    private static readonly DnsLookup Answering = new(
        (host, _) => Task.FromResult(host == Host ? new[] { Address, IPAddress.Loopback } : []),
        (address, _) => Task.FromResult("name of " + address)
    );

    private static readonly DnsLookup Failing = new(
        (_, _) => throw new SocketException((int)SocketError.HostNotFound),
        (_, _) => Task.FromException<string>(new SocketException((int)SocketError.HostNotFound))
    );

    [Fact]
    public async Task A_host_name_gives_its_first_address()
    {
        AssertIs(Host, await DnsHelper.ResolveAsync(Host, Answering, CancellationToken.None));
        AssertIs(Host, await DnsHelper.TryResolveAsync(Host, Answering, CancellationToken.None));
        Assert.Equal(Address, await DnsHelper.ResolveHostnameAsync(Host, Answering, CancellationToken.None));
    }

    [Fact]
    public async Task An_address_gives_its_name()
    {
        const string Name = "name of " + Literal;

        AssertIs(Name, await DnsHelper.ResolveAsync(Literal, Answering, CancellationToken.None));
        AssertIs(Name, await DnsHelper.TryResolveAsync(Literal, Answering, CancellationToken.None));
        Assert.Equal(Name, await DnsHelper.ResolveAddressAsync(Address, Answering, CancellationToken.None));
    }

    [Fact]
    public async Task An_address_without_a_name_is_no_failure()
    {
        AssertIs(null, await DnsHelper.ResolveAsync(Literal, Failing, CancellationToken.None));
        AssertIs(null, await DnsHelper.TryResolveAsync(Literal, Failing, CancellationToken.None));
        Assert.Equal(Literal, await DnsHelper.ResolveAddressAsync(Address, Failing, CancellationToken.None));
        Assert.Equal(Address, await DnsHelper.ResolveHostnameAsync(Literal, Failing, CancellationToken.None));
    }

    // The two methods differ, and their documentation says so.
    [Fact]
    public async Task An_unknown_host_throws_what_the_documentation_names()
    {
        var resolve = await Assert.ThrowsAsync<ArgumentException>(() =>
            DnsHelper.ResolveAsync(Host, Failing, CancellationToken.None)
        );

        Assert.IsType<SocketException>(resolve.InnerException);
        await Assert.ThrowsAsync<SocketException>(() => DnsHelper.ResolveHostnameAsync(Host, Failing, CancellationToken.None));
        Assert.Null(await DnsHelper.TryResolveAsync(Host, Failing, CancellationToken.None));
    }

    [Fact]
    public async Task A_host_without_an_address_is_an_ArgumentException()
    {
        const string Empty = "empty.test";

        await Assert.ThrowsAsync<ArgumentException>(() => DnsHelper.ResolveAsync(Empty, Answering, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            DnsHelper.ResolveHostnameAsync(Empty, Answering, CancellationToken.None)
        );
        Assert.Null(await DnsHelper.TryResolveAsync(Empty, Answering, CancellationToken.None));
    }

    // The system looks at the token only before a reverse lookup begins.
    [Fact]
    public async Task A_reverse_lookup_that_hangs_ends_with_the_token_as_an_address_without_a_name()
    {
        var never = new TaskCompletionSource<string>();
        var hanging = new DnsLookup((_, _) => throw new NotSupportedException(), (_, _) => never.Task);
        using var caller = new CancellationTokenSource();
        var resolve = DnsHelper.ResolveAsync(Literal, hanging, caller.Token);
        var tryResolve = DnsHelper.TryResolveAsync(Literal, hanging, caller.Token);
        var name = DnsHelper.ResolveAddressAsync(Address, hanging, caller.Token);
        Assert.False(resolve.IsCompleted || tryResolve.IsCompleted || name.IsCompleted);

        await caller.CancelAsync();

        await ScriptedRoute.Limited(Task.WhenAll(resolve, tryResolve, name));
        AssertIs(null, await resolve);
        AssertIs(null, await tryResolve);
        Assert.Equal(Literal, await name);
    }

    [Fact]
    public Task A_reverse_lookup_that_was_given_up_on_and_then_fails_is_observed() =>
        LateFailure.IsObservedAsync(async late =>
        {
            var name = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var slow = new DnsLookup((_, _) => throw new NotSupportedException(), (_, _) => name.Task);
            using var caller = new CancellationTokenSource();
            var resolve = DnsHelper.ResolveAddressAsync(Address, slow, caller.Token);

            await caller.CancelAsync();

            await ScriptedRoute.Limited(resolve);
            name.SetException(late);
        });

    [Fact]
    public async Task The_token_reaches_the_lookup_of_a_host_name()
    {
        var hanging = new DnsLookup(
            async (_, token) =>
            {
                await Task.Delay(Timeout.Infinite, token);
                return [];
            },
            (_, _) => throw new NotSupportedException()
        );
        using var caller = new CancellationTokenSource();
        var hostname = DnsHelper.ResolveHostnameAsync(Host, hanging, caller.Token);
        var tryResolve = DnsHelper.TryResolveAsync(Host, hanging, caller.Token);

        await caller.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ScriptedRoute.Limited(hostname));
        await ScriptedRoute.Limited(tryResolve);
        Assert.Null(await tryResolve);
    }

    private static void AssertIs(string? hostname, (string? Hostname, IPAddress Address)? actual)
    {
        var (name, address) = Assert.NotNull(actual);
        Assert.Equal(hostname, name);
        Assert.Equal(Address, address);
    }
}
