using System.Net.Http;

namespace Darkraise.Web.Networking;

/// <summary>Ends a step of a request, with the failure and the sentence that the page is told.</summary>
internal sealed class PageNetworkException(NetworkFailure failure, string sentence) : Exception(sentence)
{
    public NetworkFailure Failure { get; } = failure;

    // The server also has an address, not tried, on the other side of the line between the internet and the local network.
    public bool HasOtherSide { get; set; }
}

/// <summary>What the exceptions of the transport mean to a user.</summary>
internal static class PageFault
{
    private const int MaxName = 100;

    public static PageNetworkException Of(Exception error, string server)
    {
        for (Exception? e = error; e is not null; e = e.InnerException)
            if (e is PageNetworkException known)
                return new PageNetworkException(known.Failure, known.Message) { HasOtherSide = known.HasOtherSide };
            // The transport calls it a connection that failed when its own limit ends one.
            else if (e is TimeoutException)
                return TimedOut(server);
        for (Exception? e = error; e is not null; e = e.InnerException)
        {
            HttpRequestError kind = e switch
            {
                HttpRequestException request => request.HttpRequestError,
                HttpIOException io => io.HttpRequestError,
                _ => HttpRequestError.Unknown,
            };
            if (kind != HttpRequestError.Unknown)
                return Of(kind, server);
            if (e is OperationCanceledException)
                return TimedOut(server);
            if (e is InvalidDataException)
                return new(
                    NetworkFailure.BadAnswer,
                    $"The answer of {Named(server)} is compressed in a way that cannot be read."
                );
        }
        return Lost(server);
    }

    public static PageNetworkException TimedOut(string server) =>
        new(NetworkFailure.TimedOut, $"{Named(server)} took too long to answer.");

    public static PageNetworkException NotFound(string server) =>
        new(NetworkFailure.HostNotFound, $"The server {Named(server)} was not found.");

    public static PageNetworkException Unreachable(string server) =>
        new(NetworkFailure.ConnectionFailed, $"{Named(server)} cannot be reached.");

    public static PageNetworkException Offline() => new(NetworkFailure.Offline, "This computer has no network connection.");

    public static PageNetworkException RefusedLocal(string server) =>
        new(
            NetworkFailure.RefusedLocalNetwork,
            $"A page of the internet asked for {Named(server)}, which is on this computer or in the local network."
        );

    // A host is as long as a page likes, and the sentence is shown on one line.
    public static string Named(string server) => server.Length > MaxName ? $"{server.AsSpan(0, MaxName)}..." : server;

    private static PageNetworkException Lost(string server) =>
        new(NetworkFailure.ConnectionLost, $"The connection to {Named(server)} ended before the answer did.");

    private static PageNetworkException Of(HttpRequestError kind, string server) =>
        kind switch
        {
            HttpRequestError.NameResolutionError => NotFound(server),
            HttpRequestError.ConnectionError => Unreachable(server),
            HttpRequestError.ResponseEnded => Lost(server),
            HttpRequestError.ProxyTunnelError => new(
                NetworkFailure.ConnectionFailed,
                $"The proxy server gave no connection to {Named(server)}."
            ),
            // A certificate that was refused has said so with an exception of its own.
            HttpRequestError.SecureConnectionError => new(
                NetworkFailure.NoEncryption,
                $"No secure connection to {Named(server)} could be made."
            ),
            HttpRequestError.ConfigurationLimitExceeded => new(
                NetworkFailure.TooLarge,
                $"The headers of the answer of {Named(server)} are too large."
            ),
            _ => new(NetworkFailure.BadAnswer, $"{Named(server)} gave an answer that is not valid."),
        };
}
