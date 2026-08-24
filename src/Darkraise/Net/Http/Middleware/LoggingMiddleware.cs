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

    /// <summary>
    /// Query-string parameter names whose values are credentials. Matching is case-insensitive
    /// and covers the common spellings rather than trying to be exhaustive.
    /// </summary>
    private static readonly string[] SensitiveQueryKeys =
    [
        "api_key",
        "apikey",
        "access_token",
        "auth",
        "key",
        "password",
        "secret",
        "sig",
        "signature",
        "token",
    ];

    private const string RedactedMarker = "[REDACTED]";

    private static string RedactUri(Uri? uri)
    {
        if (uri is null)
            return string.Empty;

        return RedactQuery(RedactBotToken(uri.ToString()));
    }

    private static string RedactBotToken(string uriString)
    {
        var botIndex = uriString.IndexOf("/bot", StringComparison.Ordinal);
        if (botIndex < 0)
            return uriString;

        var afterBot = botIndex + 4;
        var slashIndex = uriString.IndexOf('/', afterBot);
        if (slashIndex < 0)
            return string.Concat(uriString.AsSpan(0, afterBot), RedactedMarker);

        return string.Concat(uriString.AsSpan(0, afterBot), RedactedMarker, uriString.AsSpan(slashIndex));
    }

    private static string RedactQuery(string uriString)
    {
        var queryIndex = uriString.IndexOf('?');
        if (queryIndex < 0)
            return uriString;

        var fragmentIndex = uriString.IndexOf('#', queryIndex);
        var queryEnd = fragmentIndex < 0 ? uriString.Length : fragmentIndex;
        var query = uriString[(queryIndex + 1)..queryEnd];

        if (query.Length == 0)
            return uriString;

        var pairs = query.Split('&');
        var changed = false;

        for (var i = 0; i < pairs.Length; i++)
        {
            var separator = pairs[i].IndexOf('=');
            if (separator <= 0)
                continue;

            var name = pairs[i][..separator];
            if (!SensitiveQueryKeys.Contains(name, StringComparer.OrdinalIgnoreCase))
                continue;

            pairs[i] = string.Concat(name, "=", RedactedMarker);
            changed = true;
        }

        if (!changed)
            return uriString;

        return string.Concat(uriString.AsSpan(0, queryIndex + 1), string.Join('&', pairs), uriString.AsSpan(queryEnd));
    }
}
