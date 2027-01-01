using System.Globalization;

namespace Darkraise.Web.Networking;

// What another origin's server has to agree to (Fetch, CORS protocol): the question before a request that a form could not
// send, and what of an answer the page is given.
public sealed partial class HttpPageNetwork
{
    private static readonly TimeSpan ShortAgreement = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan LongAgreement = TimeSpan.FromHours(2);

    private readonly AgreementCache _agreements;

    /// <exception cref="PageNetworkException">The server does not take the step.</exception>
    private async Task AskFirstAsync(PageStep step, PageExchange exchange)
    {
        if (step.Type != NetworkResponseType.Cors)
            return;
        string[] names = CrossOriginRules.UnsafeNames(PageRequestHeaders.OfPage(step));
        if (!step.Request.AsksFirst && names.Length == 0 && CrossOriginRules.IsSafe(step.Method))
            return;
        bool withCredentials = step.Request.Credentials == NetworkCredentials.Include;
        var key = new AgreementKey(
            AnswerCache.PartitionOf(step.Request, step.Text, withCredentials),
            step.InitiatorText,
            step.Text
        );
        if (_agreements.Covers(key, step.Method, names))
            return;
        PageStep question = step.Question();
        using StepAnswer answer = await SendAsync(question, _headers.ForQuestion(step, names), exchange).ConfigureAwait(false);
        string[]? methods = CrossOriginRules.ListOf(answer.Headers, "Access-Control-Allow-Methods");
        string[]? headers = CrossOriginRules.ListOf(answer.Headers, "Access-Control-Allow-Headers");
        bool isAgreed =
            answer.Status is >= 200 and < 300
            && CrossOriginRules.Allows(step.InitiatorText, withCredentials, answer.Headers)
            && methods is not null
            && headers is not null
            && (
                CrossOriginRules.IsSafe(step.Method)
                || methods.Contains(step.Method, StringComparer.Ordinal)
                || !withCredentials && methods.Contains("*")
            )
            && names.All(name =>
                headers.Contains(name, StringComparer.OrdinalIgnoreCase)
                || !withCredentials && name != "authorization" && headers.Contains("*")
            );
        if (!isAgreed || methods is null || headers is null)
            throw Unread(step, "does not take this request of another site");
        _agreements.Keep(
            key,
            methods.Prepend(step.Method).Where(IsMeant),
            names.Concat(headers).Where(IsMeant),
            AgeOf(answer.Headers)
        );

        // With cookies it is a name like any other, and no request has it.
        bool IsMeant(string word) => !withCredentials || word != "*";
    }

    private static TimeSpan AgeOf(IEnumerable<NetworkHeader> headers) =>
        CrossOriginRules.Joined(headers, "Access-Control-Max-Age") is { } text
        && double.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out double seconds)
            ? TimeSpan.FromSeconds(Math.Clamp(seconds, 0, LongAgreement.TotalSeconds))
            : ShortAgreement;

    private static bool MayRead(PageStep step, IEnumerable<NetworkHeader> headers) =>
        step.Type != NetworkResponseType.Cors
        || CrossOriginRules.Allows(step.InitiatorText, step.Request.Credentials == NetworkCredentials.Include, headers);

    private static PageNetworkException? FaultOf(PageStep step, NetworkResponse answer)
    {
        if (!MayRead(step, answer.Headers))
            return Unread(step, "did not let the page read its answer");
        if (
            step.Type == NetworkResponseType.Opaque
            && CrossOriginRules.IsKeptFrom(step.Request.Initiator!.Origin, step.Origin, answer.Headers)
        )
            return Unread(step, "does not give its files to other sites");
        return step.Request.Redirect == NetworkRedirect.Error && IsRedirect(answer.Status)
            ? new PageNetworkException(
                NetworkFailure.RefusedRedirect,
                $"{PageFault.Named(step.Host)} sends the request on to another address, which the page did not want."
            )
            : null;
    }

    private static PageNetworkException Unread(PageStep step, string what) =>
        new(NetworkFailure.RefusedCrossOrigin, $"{PageFault.Named(step.Host)} {what}.");

    private static NetworkResponse Unfollowed(PageStep step, NetworkResponse answer) =>
        new(answer.Address, 0, Stream.Null)
        {
            Length = 0,
            Method = answer.Method,
            Type = NetworkResponseType.OpaqueRedirect,
            IsRedirected = step.Redirects > 0,
            IsLocalNetwork = answer.IsLocalNetwork,
            HasLeftOrigin = answer.HasLeftOrigin,
        };

    // The answer without what the page's scripts may not read of it, when it is for them.
    private static NetworkResponse ForPage(PageStep step, NetworkResponse answer)
    {
        bool isScripts = step.Request.Destination == NetworkDestination.Fetch;
        if (isScripts && step.Type == NetworkResponseType.Opaque)
        {
            answer.Dispose();
            // Nor where it came from: a redirect tells whether the user is signed in there.
            return new NetworkResponse(step.Request.Address, 0, Stream.Null)
            {
                Length = 0,
                Method = step.Request.Method,
                Type = NetworkResponseType.Opaque,
                IsLocalNetwork = answer.IsLocalNetwork,
            };
        }
        return new NetworkResponse(answer.Address, answer.Status, answer.Body, answer)
        {
            StatusText = answer.StatusText,
            Headers =
                isScripts && step.Type == NetworkResponseType.Cors
                    ? CrossOriginRules.Exposed(answer.Headers, step.Request.Credentials == NetworkCredentials.Include)
                    : answer.Headers,
            MediaType = answer.MediaType,
            Charset = answer.Charset,
            Length = answer.Length,
            Method = answer.Method,
            Type = step.Type,
            IsRedirected = step.Redirects > 0,
            IsLocalNetwork = answer.IsLocalNetwork,
            HasLeftOrigin = answer.HasLeftOrigin,
            LimitBody = answer.LimitBody,
        };
    }
}
