using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Remote.Ssh.Authentication;

// The walk of one login through its methods, and what the login has to remember for all of them: the server's latest list of
// the methods it accepts, which keys it has judged, and the attempts. One flow uses it.
[Experimental("DRREMOTE001")]
internal sealed class SshAuthenticatorWalk(SshAuthenticator authenticator, ISshPacketLink link, SshAuthenticationOptions options)
{
    // The method that asks for nothing. Its refusal tells which methods the server accepts (RFC 4252 section 5.2).
    private const string Probe = "none";

    // How many attempts that were not tried the message of the failure explains. An agent may hold a hundred.
    private const int MaxExplained = 3;

    private readonly List<SshAuthenticationAttempt> _attempts = [];

    // Accepted in this login, whatever else the server wanted. Such a key is not offered again, so a server that is never
    // content runs out of keys.
    private readonly HashSet<SshPublicKey> _acceptedKeys = [];

    // Refused since the walk last started. The server counts each refusal, so no other method offers the key once more.
    private readonly HashSet<SshPublicKey> _refusedKeys = [];

    private string[] _acceptedMethods = [];

    // Whether a password or an answer of the user is on its way, and the server has said nothing to it yet.
    private bool _isSecretOpen;

    public SshAuthenticator Authenticator { get; } = authenticator;

    public ISshPacketLink Link { get; } = link;

    public SshAuthenticationOptions Options { get; } = options;

    public async Task<SshAuthenticationResult> RunAsync()
    {
        try
        {
            string method = await WalkAsync().ConfigureAwait(false);
            return new SshAuthenticationResult(method, _attempts);
        }
        catch (RemoteException e) when (IsRefusal(e))
        {
            throw Failure($"The connection to {Link.Endpoint} ended during the login: {e.Message}", e);
        }
    }

    // Whether the server's latest list names the method. An empty list says nothing, and any method may go on.
    public bool Accepts(string method) => _acceptedMethods.Length == 0 || _acceptedMethods.Contains(method);

    public bool HasJudged(SshPublicKey key) => _acceptedKeys.Contains(key) || _refusedKeys.Contains(key);

    // Starts a request of the method. Its own fields follow, and then SendAsync.
    public WireBuffer NewRequest(string method)
    {
        WireBuffer request = Authenticator.NewMessage();
        SshAuthenticatorMessages.WriteRequest(request, Options.UserName, method);
        return request;
    }

    // Sends the message that was written, and returns what the server makes of it. Null stands for the answer 60, which the
    // method reads itself and which only a message sent with `mayReply60` can have. `carriesSecret` is for one that the server
    // may count as a wrong password.
    public async Task<SshAuthenticationOutcome?> SendAsync(bool mayReply60, bool carriesSecret = false)
    {
        _isSecretOpen = carriesSecret;
        byte answer = await Authenticator.ExchangeAsync(mayReply60).ConfigureAwait(false);
        _isSecretOpen = false;
        switch (answer)
        {
            case SshMessage.UserAuthSuccess:
                return SshAuthenticationOutcome.Accepted;
            case SshMessage.UserAuthFailure:
                (_acceptedMethods, bool isPartialSuccess) = Authenticator.Read(
                    static (answer, limits, endpoint) => SshAuthenticatorMessages.ReadFailure(answer.Span, limits, endpoint)
                );
                return isPartialSuccess ? SshAuthenticationOutcome.PartiallyAccepted : SshAuthenticationOutcome.Refused;
            default:
                return null;
        }
    }

    // Notes an attempt, and what became of its key, and returns the outcome.
    public SshAuthenticationOutcome Record(
        string method,
        SshPublicKey? key,
        SshAuthenticationOutcome outcome,
        string? whyNotTried = null
    )
    {
        var attempt = new SshAuthenticationAttempt(method, key?.Fingerprint, outcome) { WhyNotTried = whyNotTried };
        _attempts.Add(attempt);
        if (key is not null && outcome != SshAuthenticationOutcome.NotTried)
        {
            (outcome == SshAuthenticationOutcome.Refused ? _refusedKeys : _acceptedKeys).Add(key);
        }

        SshAuthenticatorLog.Attempt(Link.Logger, Link.Endpoint, attempt);
        return outcome;
    }

    // Whether the end of the link, or a server that answers no more, is the last word on this login. Servers hang up on a user
    // whom they have refused too often, and not all of them say so. A link that is lost before any refusal, while a person types
    // the password, is no refused login. Neither is what a callback throws, which may have lost a connection of its own. One that
    // is lost where the answer to a password should be is: some servers hang up on a wrong one without a word. Whoever took
    // either for a passing fault would send the password again and again, until the account is locked.
    private bool IsRefusal(RemoteException error)
    {
        if (!ReferenceEquals(error, Authenticator.Cause) && !ReferenceEquals(error, Authenticator.Expired))
        {
            return false;
        }

        bool isLost = error is RemoteConnectionException;
        return error.IsTransient
            ? (isLost && _isSecretOpen) || _attempts.Exists(static one => one.Outcome == SshAuthenticationOutcome.Refused)
            : isLost;
    }

    // Returns the name of the method that let the user in.
    private async Task<string> WalkAsync()
    {
        await Authenticator.RequestServiceAsync().ConfigureAwait(false);
        _ = NewRequest(Probe);
        if (await SendAsync(mayReply60: false).ConfigureAwait(false) == SshAuthenticationOutcome.Accepted)
        {
            return Succeeded(Probe);
        }

        SshAuthenticatorMethod[] methods = [.. Options.Methods.Select(method => method.Begin(this))];
        var untouched = new List<SshAuthenticatorMethod>(methods);
        int next = 0;
        while (next < methods.Length)
        {
            SshAuthenticatorMethod method = methods[next++];
            if (!Accepts(method.Name))
            {
                continue;
            }

            untouched.Remove(method);
            SshAuthenticationOutcome outcome = await method.TakeTurnAsync().ConfigureAwait(false);
            if (outcome == SshAuthenticationOutcome.Accepted)
            {
                return Succeeded(method.Name);
            }

            if (outcome == SshAuthenticationOutcome.PartiallyAccepted)
            {
                // What the server has refused by itself it may take as the next step.
                _refusedKeys.Clear();
                next = 0;
            }
        }

        foreach (SshAuthenticatorMethod method in untouched)
        {
            Record(method.Name, null, SshAuthenticationOutcome.NotTried, $"The server does not accept the method {method.Name}.");
        }

        throw Failure(Describe());
    }

    private string Succeeded(string method)
    {
        SshAuthenticatorLog.Authenticated(Link.Logger, Link.Endpoint, method);
        return method;
    }

    private string Describe()
    {
        string tried = "no method was given";
        if (_attempts.Count > 0)
        {
            int refused = _attempts.Count(attempt => attempt.Outcome == SshAuthenticationOutcome.Refused);
            tried = string.Create(
                CultureInfo.InvariantCulture,
                $"nothing is left to try, and the server refused {refused} of {_attempts.Count} attempts"
            );
        }

        // The names are printable US-ASCII, but there may be many.
        string accepted =
            _acceptedMethods.Length == 0
                ? "The server names no method that it accepts."
                : $"The server accepts {RemoteText.Escape(string.Join(", ", _acceptedMethods))}.";
        return $"The login to {Link.Endpoint} failed: {tried}. {accepted}";
    }

    private SshAuthenticationException Failure(string message, RemoteException? cause = null)
    {
        IEnumerable<string> reasons = _attempts.Select(attempt => attempt.WhyNotTried).OfType<string>().Take(MaxExplained);
        return new SshAuthenticationException(
            string.Join(' ', reasons.Prepend(message)),
            _attempts,
            _acceptedMethods,
            Link.Endpoint,
            cause
        );
    }
}
