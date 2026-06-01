using Darkraise.Logging;

namespace Darkraise.Net.Http.Middleware;

public sealed class LoggingMiddleware(ISimpleLogger logger) : IRequestMiddleware, IResponseMiddleware
{
    ValueTask IRequestMiddleware.ProcessAsync(HttpRequestMessage request)
    {
        logger.Debug($"HTTP {request.Method} {RedactUri(request.RequestUri)}");
        return ValueTask.CompletedTask;
    }

    ValueTask IResponseMiddleware.ProcessAsync(HttpResponseMessage response)
    {
        logger.Debug(
            $"HTTP {(int)response.StatusCode} {response.StatusCode} <- {response.RequestMessage?.Method} {RedactUri(response.RequestMessage?.RequestUri)}"
        );
        return ValueTask.CompletedTask;
    }

    private static string RedactUri(Uri? uri)
    {
        if (uri is null)
            return string.Empty;

        var uriString = uri.ToString();
        var botIndex = uriString.IndexOf("/bot", StringComparison.Ordinal);
        if (botIndex < 0)
            return uriString;

        var afterBot = botIndex + 4;
        var slashIndex = uriString.IndexOf('/', afterBot);
        if (slashIndex < 0)
            return string.Concat(uriString.AsSpan(0, afterBot), "[REDACTED]");

        return string.Concat(uriString.AsSpan(0, afterBot), "[REDACTED]", uriString.AsSpan(slashIndex));
    }
}
