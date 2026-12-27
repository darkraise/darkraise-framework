using System.Diagnostics;
using System.Net;

namespace Darkraise.Net.Http.Internal;

/// <summary>
/// Follows redirects as .NET's own handler does, and takes from the request what belongs to one origin when a step goes to
/// another. The .NET handler drops <c>Authorization</c> and <c>Proxy-Authorization</c> alone, and lets nobody look in
/// between two steps.
/// </summary>
/// <remarks>
/// One message makes the whole way, so what is taken from it stays away, also when a later step comes back to the first
/// origin, and the last response's <see cref="HttpResponseMessage.RequestMessage"/> has the URL it came from.
/// </remarks>
internal sealed class RedirectHandler(HttpMessageHandler inner, int maxRedirects) : DelegatingHandler(inner)
{
    /// <summary>The names of the headers that the authenticator wrote into a request.</summary>
    public static readonly HttpRequestOptionsKey<IReadOnlyCollection<string>> CredentialHeaders = new(
        "Darkraise.Net.Http.CredentialHeaders"
    );

    /// <summary>
    /// Set once a server has dealt with the request and answered with where to look: a 300, 301, 302 or 303, whether the method
    /// becomes GET or stays. It holds for every later step too. A 307 or 308 does not set it, because it asks for the same
    /// request elsewhere.
    /// </summary>
    public static readonly HttpRequestOptionsKey<bool> WasActedOn = new("Darkraise.Net.Http.WasActedOn");

    /// <summary>
    /// The same in the <see cref="Exception.Data"/> of an <see cref="HttpRequestException"/>, which does not name its request.
    /// </summary>
    public const string WasActedOnData = "Darkraise.Net.Http.WasActedOn";

    private static readonly string[] OriginHeaders = ["Cookie", "Host"];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        // The inner handler writes the trace headers of a step into the message, and leaves alone those that it finds there.
        // Those of one step therefore go before the next, unless the caller wrote them.
        string[] traceHeaders =
        [
            .. DistributedContextPropagator.Current.Fields.Where(name => !request.Headers.NonValidated.Contains(name)),
        ];

        var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
        for (var step = 1; step <= maxRedirects && FindTarget(request.RequestUri!, response) is { } target; step++)
        {
            var status = response.StatusCode;
            response.Dispose();
            Remove(request, traceHeaders);
            MoveTo(request, target, status);
            try
            {
                response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
            }
            catch (HttpRequestException ex) when (IsActedOn(request))
            {
                ex.Data[WasActedOnData] = true;
                throw;
            }
        }

        // The retry policy looks for the mark there.
        response.RequestMessage ??= request;
        return response;
    }

    /// <summary>Whether a server has dealt with the request before the last step; see <see cref="WasActedOn"/>.</summary>
    public static bool IsActedOn(HttpRequestMessage? request) =>
        request is not null && request.Options.TryGetValue(WasActedOn, out var isActedOn) && isActedOn;

    /// <summary>The URL the response sends the client to, or null when it is the answer.</summary>
    private static Uri? FindTarget(Uri current, HttpResponseMessage response)
    {
        if (
            response.StatusCode
            is not (
                HttpStatusCode.MultipleChoices
                or HttpStatusCode.Moved
                or HttpStatusCode.Found
                or HttpStatusCode.SeeOther
                or HttpStatusCode.TemporaryRedirect
                or HttpStatusCode.PermanentRedirect
            )
        )
            return null;

        // The server wrote the location: one that gives no URL, as "//host:99999/" does, is no redirect and no exception.
        if (response.Headers.Location is not { } location || !Uri.TryCreate(current, location, out var target))
            return null;

        var isSecure = target.Scheme == Uri.UriSchemeHttps;
        if (!isSecure && (target.Scheme != Uri.UriSchemeHttp || current.Scheme == Uri.UriSchemeHttps))
            return null;
        if (!HasUsableHost(target))
            return null;

        // A location without a fragment has that of the URL it answers (RFC 9110, section 10.2.2).
        return
            target.Fragment.Length == 0
            && current.Fragment.Length > 0
            && Uri.TryCreate(target.AbsoluteUri + current.Fragment, UriKind.Absolute, out var whole)
            ? whole
            : target;
    }

    /// <summary>A host with a character that no name may hold is found only when its name for the network is asked for.</summary>
    private static bool HasUsableHost(Uri target)
    {
        try
        {
            return target.IdnHost.Length > 0;
        }
        catch (UriFormatException)
        {
            return false;
        }
    }

    private static void MoveTo(HttpRequestMessage request, Uri target, HttpStatusCode status)
    {
        request.Headers.Authorization = null;
        request.Headers.ProxyAuthorization = null;
        if (!UriOrigin.MayCarryCredentials(request.RequestUri!, target))
        {
            Remove(request, OriginHeaders);
            if (request.Options.TryGetValue(CredentialHeaders, out var credentials))
                Remove(request, credentials);
        }

        request.RequestUri = target;
        if (status is not (HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect))
            request.Options.Set(WasActedOn, true);
        if (!BecomesGet(request.Method, status))
            return;

        request.Method = HttpMethod.Get;
        request.Content = null;
        // The mark belongs to the body, and .NET refuses a chunked request that has none.
        if (request.Headers.TransferEncodingChunked == true)
            request.Headers.TransferEncodingChunked = false;
    }

    /// <summary>RFC 9110, section 15.4: what browsers did with a POST became the rule, and 303 asks for it.</summary>
    private static bool BecomesGet(HttpMethod method, HttpStatusCode status) =>
        status switch
        {
            HttpStatusCode.MultipleChoices or HttpStatusCode.Moved or HttpStatusCode.Found => method == HttpMethod.Post,
            HttpStatusCode.SeeOther => method != HttpMethod.Get && method != HttpMethod.Head,
            _ => false,
        };

    private static void Remove(HttpRequestMessage request, IEnumerable<string> names)
    {
        foreach (var name in names)
        {
            // Remove throws for a name that belongs to the other collection; Contains does not.
            if (request.Headers.NonValidated.Contains(name))
                request.Headers.Remove(name);
            if (request.Content is { } content && content.Headers.NonValidated.Contains(name))
                content.Headers.Remove(name);
        }
    }
}
