using Darkraise.Logging;

namespace Darkraise.Net.Http.Middleware;

/// <summary>
/// Writes a line for each request and each response at <see cref="LogLevel.Debug"/>, without the credentials that their URLs may
/// hold: user information, bot tokens in the path, and parameters of the query or the fragment whose name says so or that an
/// <see cref="Auth.ApiKeyAuthenticator"/> added.
/// </summary>
public sealed class LoggingMiddleware(ISimpleLogger logger) : IRequestMiddleware, IResponseMiddleware
{
    private const string RedactedMarker = "[REDACTED]";

    /// <summary>What a bot's token follows in a path segment, as in <c>/bot123:AA/getMe</c>.</summary>
    private const string BotPrefix = "bot";

    /// <summary>Parameter names that mean a credential by themselves, but are part of harmless words.</summary>
    private static readonly string[] SensitiveNames = ["auth", "key", "sig", "pwd"];

    /// <summary>What makes a parameter a credential wherever its name holds it.</summary>
    private static readonly string[] SensitiveNameParts = ["token", "secret", "password", "signature", "credential", "apikey"];

    ValueTask IRequestMiddleware.ProcessAsync(HttpRequestMessage request)
    {
        if (logger.IsEnabled(LogLevel.Debug))
            logger.Debug($"HTTP {request.Method} {RedactUri(request)}");
        return ValueTask.CompletedTask;
    }

    ValueTask IResponseMiddleware.ProcessAsync(HttpResponseMessage response)
    {
        if (logger.IsEnabled(LogLevel.Debug))
            logger.Debug(
                $"HTTP {(int)response.StatusCode} {response.StatusCode} <- {response.RequestMessage?.Method} {RedactUri(response.RequestMessage)}"
            );
        return ValueTask.CompletedTask;
    }

    private static string RedactUri(HttpRequestMessage? request)
    {
        if (request?.RequestUri is not { } uri)
            return string.Empty;

        // The client adds the parameter after the middleware of the request ran, so only the response's line has it.
        request.Options.TryGetValue(new HttpRequestOptionsKey<string>("ApiKeyParam"), out var apiKeyName);

        // The escaped form: in it "/", "?" and "#" stand only where the parts of a URL meet.
        var text = uri.IsAbsoluteUri ? uri.AbsoluteUri : uri.OriginalString;
        var fragmentStart = IndexOrEnd(text, '#', 0, text.Length);
        var queryStart = IndexOrEnd(text, '?', 0, fragmentStart);
        var schemeEnd = text.IndexOf("://", 0, queryStart, StringComparison.Ordinal);
        var authorityStart = schemeEnd < 0 ? 0 : schemeEnd + 3;
        var pathStart = schemeEnd < 0 ? 0 : IndexOrEnd(text, '/', authorityStart, queryStart);

        return string.Concat(
            string.Concat(
                text.AsSpan(0, authorityStart),
                RedactUserInfo(text[authorityStart..pathStart]),
                RedactPath(text[pathStart..queryStart])
            ),
            RedactParameters(text[queryStart..fragmentStart], apiKeyName),
            RedactParameters(text[fragmentStart..], apiKeyName)
        );
    }

    private static int IndexOrEnd(string text, char separator, int start, int end)
    {
        var index = text.IndexOf(separator, start, end - start);
        return index < 0 ? end : index;
    }

    private static string RedactUserInfo(string authority)
    {
        var at = authority.LastIndexOf('@');
        return at < 0 ? authority : string.Concat(RedactedMarker, authority.AsSpan(at));
    }

    private static string RedactPath(string path)
    {
        if (!path.Contains(BotPrefix, StringComparison.Ordinal))
            return path;

        var segments = path.Split('/');
        for (var i = 0; i < segments.Length; i++)
        {
            if (segments[i].Length > BotPrefix.Length && segments[i].StartsWith(BotPrefix, StringComparison.Ordinal))
                segments[i] = BotPrefix + RedactedMarker;
        }

        return string.Join('/', segments);
    }

    /// <summary>
    /// Masks the values in a query or a fragment, which is empty or begins with its question mark or its hash. A redirect of
    /// OAuth's implicit flow holds the access token in the fragment.
    /// </summary>
    private static string RedactParameters(string part, string? apiKeyName)
    {
        if (part.Length < 2)
            return part;

        var pairs = part[1..].Split('&');
        for (var i = 0; i < pairs.Length; i++)
        {
            var separator = pairs[i].IndexOf('=');
            if (separator > 0 && IsSensitive(pairs[i][..separator], apiKeyName))
                pairs[i] = string.Concat(pairs[i].AsSpan(0, separator + 1), RedactedMarker);
        }

        return part[0] + string.Join('&', pairs);
    }

    private static bool IsSensitive(string escapedName, string? apiKeyName)
    {
        var name = Uri.UnescapeDataString(escapedName);
        if (string.Equals(name, apiKeyName, StringComparison.OrdinalIgnoreCase))
            return true;

        // One spelling for access_token, access-token and accessToken.
        var plain = name.Replace("-", string.Empty, StringComparison.Ordinal)
            .Replace("_", string.Empty, StringComparison.Ordinal)
            .ToLowerInvariant();
        return SensitiveNames.Contains(plain) || SensitiveNameParts.Any(part => plain.Contains(part, StringComparison.Ordinal));
    }
}
