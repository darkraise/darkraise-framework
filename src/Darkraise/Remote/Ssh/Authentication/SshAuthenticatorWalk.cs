using System.Globalization;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Remote.Ssh.Authentication;

// The walk of one login through its methods, and what the login has to remember for all of them: the server's latest list of
// the methods it accepts, which keys and certificates it has judged, and the attempts. One flow uses it.
internal sealed class SshAuthenticatorWalk(SshAuthenticator authenticator, ISshPacketLink link, SshAuthenticationOptions options)
{
    // The method that asks for nothing. Its refusal tells which methods the server accepts (RFC 4252 section 5.2).
    private const string Probe = "none";

    // How many attempts that were not tried the message of the failure explains. An agent may hold a hundred.
    private const int MaxExplained = 3;

    private readonly List<SshAuthenticationAttempt> _attempts = [];

    // Accepted in this login, whatever else the server wanted, by themselves or in a certificate. A server takes a key once,
    // whichever way it is shown, so neither such a key nor a certificate over it is offered again, and a server that is never
    // content runs out of keys.
    private readonly HashSet<SshPublicKey> _acceptedKeys = [];

    // What was refused since the walk last started, as it was shown. The server counts each refusal, so no other method offers it
    // once more. A refused certificate says nothing of the key in it or of another certificate over that key.
    private readonly List<SshAuthenticatorOffer> _refused = [];

    // The single algorithms that were refused since then, each with the offer that was made with it. An offer whose key did not sign
    // with the next one is not in the list above, and whoever makes it again goes on where it stopped.
    private readonly List<(SshAuthenticatorOffer Offer, SshSignatureAlgorithm Algorithm)> _refusedAlgorithms = [];

    // The keys whose user has said no to an agent since the walk last started, by themselves or in a certificate. They have
    // said no, so no agent is asked again. A file that holds such a key may still offer it.
    private readonly HashSet<SshPublicKey> _declinedKeys = [];

    // RSA keys that were refused and might have been taken with a signature that the policy does not make.
    private readonly HashSet<SshPublicKey> _keysWithoutSha1 = [];

    // The offer that the server has refused with one algorithm while others are left, and the method that makes it. It has no
    // attempt yet.
    private (string Method, SshAuthenticatorOffer Offer)? _refusedSoFar;

    // What the signatures that the server accepted were made with, for the connection to say.
    private bool _usedSha1;
    private bool _usedShortKey;

    // How many requests the server has refused in this login, without the first one. Servers count them, and hang up at one.
    private int _refusals;

    private string[] _acceptedMethods = [];

    // The method of the request that was written last.
    private string _requested = Probe;

    // The method by which a password or an answer of the user is on its way, while the server has said nothing to it yet.
    private string? _openSecret;

    public SshAuthenticator Authenticator { get; } = authenticator;

    public ISshPacketLink Link { get; } = link;

    public SshAuthenticationOptions Options { get; } = options;

    public async Task<SshAuthenticationResult> RunAsync()
    {
        try
        {
            string method = await WalkAsync().ConfigureAwait(false);
            return new SshAuthenticationResult(method, _attempts) { UsedSha1 = _usedSha1, UsedShortKey = _usedShortKey };
        }
        catch (RemoteException e) when (IsRefusal(e))
        {
            if (_refusedSoFar is { } open)
            {
                Record(open.Method, open.Offer, SshAuthenticationOutcome.Refused);
            }
            else if (e is RemoteConnectionException && _openSecret is { } method)
            {
                // Whoever keeps passwords learns from the attempts that this one is wrong, and would send it at each connect. A
                // server that is only silent has judged nothing: it may wait for the user's approval on another device.
                Record(method, null, SshAuthenticationOutcome.Refused);
            }

            // A server hangs up in place of its last refusal.
            string when =
                _refusals == 0
                    ? "ended during the login"
                    : string.Create(CultureInfo.InvariantCulture, $"ended during the login, at try {_refusals + 1}");
            throw Failure($"The connection to {Link.Endpoint} {when}: {e.Message}", e);
        }
    }

    // Whether the server's latest list names the method. An empty list says nothing, and any method may go on.
    public bool Accepts(string method) => _acceptedMethods.Length == 0 || _acceptedMethods.Contains(method);

    // Whether the server has taken the key in this login, by itself or in a certificate, whoever showed it.
    public bool HasAccepted(SshPublicKey key) => _acceptedKeys.Contains(key);

    public bool HasJudged(SshAuthenticatorOffer offer) =>
        _acceptedKeys.Contains(offer.Key) || _refused.Exists(refused => IsSame(refused, offer));

    // Whether the server has refused the offer with this algorithm since the walk last started, whoever made it.
    public bool HasRefused(SshAuthenticatorOffer offer, SshSignatureAlgorithm algorithm) =>
        _refusedAlgorithms.Exists(refused => refused.Algorithm == algorithm && IsSame(refused.Offer, offer));

    // Whether an agent was asked in this walk to sign with the key, and its user did not want it.
    public bool HasDeclined(SshPublicKey key) => _declinedKeys.Contains(key);

    // Whether the key has had its turn, by itself or in a certificate: the server has judged it, or its user has said no. Only
    // an agent offers a security key, so for such a key it says that an agent has it.
    public bool HasOffered(SshPublicKey key) =>
        HasAccepted(key) || HasDeclined(key) || _refused.Exists(refused => refused.Key.Equals(key));

    // Notes that the server refused an RSA key with SHA-2 and may be one that has RSA with SHA-1 alone.
    public void NoteKeyWithoutSha1(SshPublicKey key) => _keysWithoutSha1.Add(key);

    // Notes that the server takes the key with SHA-2 after all, whatever else it refuses.
    public void ForgetKeyWithoutSha1(SshPublicKey key) => _keysWithoutSha1.Remove(key);

    // Notes that the server refused the offer with one algorithm, before the attempt is over. The connection may end before the
    // next answer, and the login was refused then and did not break off.
    public void NoteRefusal(string method, SshAuthenticatorOffer offer, SshSignatureAlgorithm algorithm)
    {
        _refusedSoFar = (method, offer);
        _refusedAlgorithms.Add((offer, algorithm));
    }

    // Notes that the key's user has said no to an agent.
    public void NoteDeclined(SshPublicKey key) => _declinedKeys.Add(key);

    // Notes a signature that the server accepted, for the login or for one step of it.
    public void NoteSignature(SshPublicKey key, SshSignatureAlgorithm algorithm)
    {
        _usedSha1 |= algorithm == SshSignatureAlgorithm.RsaSha1;
        _usedShortKey |= SshAlgorithms.IsLegacy(key);
    }

    // Starts a request of the method. Its own fields follow, and then SendAsync.
    public WireBuffer NewRequest(string method)
    {
        WireBuffer request = Authenticator.NewMessage();
        SshAuthenticatorMessages.WriteRequest(request, Options.UserName, method);
        _requested = method;
        return request;
    }

    // Sends the message that was written, and returns what the server makes of it. Null stands for the answer 60, which the
    // method reads itself and which only a message sent with `mayReply60` can have. `carriesSecret` is for one that the server
    // may count as a wrong password.
    public async Task<SshAuthenticationOutcome?> SendAsync(bool mayReply60, bool carriesSecret = false)
    {
        _openSecret = carriesSecret ? _requested : null;
        byte answer = await Authenticator.ExchangeAsync(mayReply60).ConfigureAwait(false);
        _openSecret = null;
        switch (answer)
        {
            case SshMessage.UserAuthSuccess:
                return SshAuthenticationOutcome.Accepted;
            case SshMessage.UserAuthFailure:
                (_acceptedMethods, bool isPartialSuccess) = Authenticator.Read(
                    static (answer, limits, endpoint) => SshAuthenticatorMessages.ReadFailure(answer.Span, limits, endpoint)
                );
                if (isPartialSuccess)
                {
                    return SshAuthenticationOutcome.PartiallyAccepted;
                }

                _refusals++;
                return SshAuthenticationOutcome.Refused;
            default:
                return null;
        }
    }

    // Notes an attempt, and what the server made of the key or the certificate that was offered, and returns the outcome.
    public SshAuthenticationOutcome Record(
        string method,
        SshAuthenticatorOffer? offer,
        SshAuthenticationOutcome outcome,
        string? whyNotTried = null
    )
    {
        _refusedSoFar = null;
        SshCertificate? certificate = offer?.Certificate;
        var attempt = new SshAuthenticationAttempt(method, offer?.Key.Fingerprint, outcome)
        {
            WhyNotTried = whyNotTried,
            CertificateId = certificate is null ? null : RemoteText.EscapeShort(certificate.KeyId),
        };
        _attempts.Add(attempt);
        if (offer is not null)
        {
            switch (outcome)
            {
                case SshAuthenticationOutcome.Accepted:
                case SshAuthenticationOutcome.PartiallyAccepted:
                    _acceptedKeys.Add(offer.Key);
                    break;
                case SshAuthenticationOutcome.Refused:
                    _refused.Add(offer);
                    break;
                default:
                    // The server has judged nothing.
                    break;
            }
        }

        SshAuthenticatorLog.Attempt(Link, attempt, certificate);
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
        return error.IsTransient ? (isLost && _openSecret is not null) || _refusals > 0 : isLost;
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

        // Servers do not count that one.
        _refusals = 0;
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
                // What the server has refused by itself it may take as the next step, and what the user has declined may be
                // the one key that is left.
                _refused.Clear();
                _refusedAlgorithms.Clear();
                _declinedKeys.Clear();
                next = 0;
            }
        }

        foreach (SshAuthenticatorMethod method in untouched)
        {
            Record(method.Name, null, SshAuthenticationOutcome.NotTried, $"The server does not accept the method {method.Name}.");
        }

        throw Failure(Describe());
    }

    private static bool IsSame(SshAuthenticatorOffer one, SshAuthenticatorOffer other) =>
        one.Blob.Span.SequenceEqual(other.Blob.Span);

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
                : $"The server accepts {RemoteText.EscapeShort(string.Join(", ", _acceptedMethods))}.";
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
        )
        {
            // A key that was accepted in the end, with the other hash or as a later step, was not refused.
            // The profile is of no use on a system that makes no such signatures, which is asked last: that may take a new key.
            LegacyMightHelp = !_keysWithoutSha1.IsSubsetOf(_acceptedKeys) && RsaSha1Signatures.IsAllowed(Options.SystemSignsSha1),
        };
    }
}
