using System.Net;

namespace Darkraise.Tests.Net.Http;

/// <summary>What a request held when it reached the handler: the client empties and disposes the message afterwards.</summary>
/// <param name="Method">The method's name.</param>
/// <param name="Url">The whole URL, escaped.</param>
/// <param name="Headers">Those of the message and of its body, as they stand; several values are joined with a comma.</param>
/// <param name="Body">The body's text, or null when the message had none.</param>
internal sealed record SentRequest(string Method, string Url, IReadOnlyDictionary<string, string> Headers, string? Body);

/// <summary>Answers for a <see cref="ScriptedHandler"/> that keep what was sent.</summary>
internal sealed class SentRequests
{
    private readonly List<SentRequest> _all = [];

    public IReadOnlyList<SentRequest> All => _all;

    public Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> Answer(
        HttpStatusCode status,
        string? location = null,
        HttpContent? content = null
    ) =>
        async (request, cancellationToken) =>
        {
            _all.Add(await ReadAsync(request, cancellationToken).ConfigureAwait(false));
            var response = new HttpResponseMessage(status) { Content = content ?? new ByteArrayContent([]) };
            if (location is not null)
                response.Headers.TryAddWithoutValidation("Location", location);
            return response;
        };

    private static async Task<SentRequest> ReadAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, values) in request.Headers.NonValidated)
            headers[name] = string.Join(',', values);

        string? body = null;
        if (request.Content is { } content)
        {
            foreach (var (name, values) in content.Headers.NonValidated)
                headers[name] = string.Join(',', values);
            body = await content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        }

        return new SentRequest(request.Method.Method, request.RequestUri!.AbsoluteUri, headers, body);
    }
}
