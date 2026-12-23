using Darkraise.Remote;
using Darkraise.Remote.Connections;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>remote-connections-proxies</c> target: a selector byte, a chunk byte, then what a proxy sends until its tunnel
/// stands, and what the tunnel carries behind that. The selector modulo 3 picks the proxy: 0 is a SOCKS5 proxy that may ask
/// for a user name and a password, 1 a SOCKS5 proxy that is offered none, 2 an HTTP proxy that answers a CONNECT. The chunk
/// byte is the number of bytes handed over at a time, 0 for all of them at once.
/// </summary>
/// <remarks>
/// The bytes are read twice, in those chunks and then as a route reads them, never more at a time than the answer wants. Both
/// ways have to end alike and at the same byte, for a route that reads one byte too many takes it out of the tunnel.
/// </remarks>
public static class RemoteProxiesTarget
{
    /// <summary>libfuzzer-dotnet's input ceiling: a larger input returns before the readers.</summary>
    public const int MaxInputBytes = 1_048_576;

    // MaxProxyResponseLength of a run, which is its default. A buffer doubles until it holds that much, and no further.
    private const int Limit = 16_384;

    public static FuzzTarget Target { get; } =
        new(
            "remote-connections-proxies",
            [RemoteRun.Prefix],
            [
                "tests/Darkraise.Imaging.Testing/Fuzzing/RemoteProxiesTarget.cs",
                "src/Darkraise/Remote/Connections",
                "src/Darkraise/Remote/RemoteAuthenticationException.cs",
                "src/Darkraise/Remote/RemoteConnectionException.cs",
                "src/Darkraise/Remote/RemotePhase.cs",
                .. RemoteRun.SharedSources,
            ],
            RemoteRun.Budgets(Limit),
            null,
            false,
            Run,
            RemoteRun.IsExpected
        );

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length < 2 || input.Length > MaxInputBytes)
        {
            return;
        }

        context.MarkIdentifyDone();
        RemoteRun.Counted(() =>
        {
            int proxy = input.Span[0] % 3;
            int chunk = input.Span[1] == 0 ? int.MaxValue : input.Span[1];
            ReadOnlySpan<byte> sent = input.Span[2..];
            (int taken, RemoteException? failure) = Read(proxy, sent, chunk);
            (int read, RemoteException? sameFailure) = Read(proxy, sent, chunk: 0);
            if (failure?.GetType() != sameFailure?.GetType() || failure?.Message != sameFailure?.Message)
            {
                throw new InvalidOperationException("The proxy's answers end in another way when they come in other pieces.");
            }

            if (failure is not null)
            {
                throw failure;
            }

            if (taken != read)
            {
                throw new InvalidOperationException("The proxy's answers end at another byte when they come in other pieces.");
            }

            if (taken > Limit)
            {
                throw new InvalidOperationException("The proxy's answers are longer than MaxProxyResponseLength.");
            }
        });
    }

    // Returns how many bytes the answers took, or how reading them failed. Without a chunk size it reads as a route does.
    private static (int Taken, RemoteException? Failure) Read(int proxy, ReadOnlySpan<byte> sent, int chunk)
    {
        // Built per run, never in a static initializer: under a campaign, instrumented code may run only once the fuzzer's
        // trace map exists.
        var endpoint = new RemoteEndpoint("proxy.example", 1080);
        var target = new RemoteEndpoint("host.example", 22);
        var limits = new RemoteLimits { MaxProxyResponseLength = Limit };
        ReadOnlySpan<byte> rest = sent;
        try
        {
            if (proxy == 2)
            {
                using var answer = new HttpConnectRouteAnswer(endpoint, target, limits);
                rest = Feed(answer, rest, chunk);
                if (answer.Wanted == 0 && !EndsInAnEmptyLine(sent[..^rest.Length]))
                {
                    throw new InvalidOperationException("The proxy's answer does not end at its empty line.");
                }

                return (sent.Length - rest.Length, null);
            }

            bool wantsLogin;
            using (var choice = Socks5RouteAnswer.ToGreeting(endpoint, target, limits, offersPassword: proxy == 0))
            {
                rest = Feed(choice, rest, chunk);
                wantsLogin = choice.Method == Socks5RouteAnswer.PasswordLogin;
            }

            if (wantsLogin)
            {
                using var login = Socks5RouteAnswer.ToLogin(endpoint, target, limits);
                rest = Feed(login, rest, chunk);
            }

            using var reply = Socks5RouteAnswer.ToConnect(endpoint, target, limits);
            rest = Feed(reply, rest, chunk);
            return (sent.Length - rest.Length, null);
        }
        catch (RemoteException e)
        {
            return (0, e);
        }
    }

    // Hands the answer its bytes until it is complete or there are no more, and returns those behind it.
    private static ReadOnlySpan<byte> Feed(ProxyAnswer answer, ReadOnlySpan<byte> sent, int chunk)
    {
        while (answer.Wanted > 0 && !sent.IsEmpty)
        {
            int size = Math.Min(chunk == 0 ? answer.Wanted : chunk, sent.Length);
            int taken = answer.Take(sent[..size]);
            if (taken == 0 || (chunk == 0 && taken < size))
            {
                throw new InvalidOperationException("The answer wanted a byte that does not belong to it.");
            }

            sent = sent[taken..];
        }

        return sent;
    }

    private static bool EndsInAnEmptyLine(ReadOnlySpan<byte> answer) => answer.EndsWith("\n\r\n"u8) || answer.EndsWith("\n\n"u8);
}
