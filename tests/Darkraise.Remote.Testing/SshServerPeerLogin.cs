using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Remote.Testing;

// The server's side of a login (RFC 4252, RFC 4256), with the user and the methods of the options. The receiving loop alone
// calls it, but for RefusedAlgorithms.
[Experimental("DRREMOTE001")]
internal sealed class SshServerPeerLogin(SshServerPeerOptions options, SshServerPeerSender sender, SshServerPeerExchange exchange)
{
    // OpenSSH's own way to log in with a key, which names the host key in front of the signature.
    private const string HostBound = "publickey-hostbound-v00@openssh.com";

    private readonly IReadOnlyList<string> _algorithms =
        options.LoginAlgorithms ?? [.. SshAlgorithms.Modern.UserKeys.Select(static algorithm => SshAlgorithms.NameOf(algorithm))];

    private readonly HashSet<string> _passed = [];

    // The lock is for this list alone.
    private readonly Lock _gate = new();
    private readonly List<string> _refused = [];

    private bool _hasService;
    private bool _hasSaidBanner;

    private int _refusedPasswords;

    // Whom keyboard-interactive was started for, while the answer to its prompt is due.
    private string? _promptedUser;

    // That prompt is the one for the code.
    private bool _isCodeDue;

    public bool IsDone { get; private set; }

    // The names in the refused requests to log in with a key, in their order. A copy.
    public IReadOnlyList<string> RefusedAlgorithms
    {
        get
        {
            lock (_gate)
            {
                return [.. _refused];
            }
        }
    }

    // SERVICE_REQUEST, USERAUTH_REQUEST or USERAUTH_INFO_RESPONSE.
    public void OnPacket(ReadOnlySpan<byte> payload)
    {
        var reader = new WireReader(payload, "The client's login message");
        switch (reader.ReadByte())
        {
            case SshMessage.ServiceRequest:
                OnServiceRequest(ref reader);
                break;
            case SshMessage.UserAuthRequest when IsDone:
                // RFC 4252 section 5.1: what a client sent before it heard of its success is ignored.
                break;
            case SshMessage.UserAuthRequest:
                Require(_hasService, "a login request before it asked for the service");
                OnRequest(payload, ref reader);
                break;
            default:
                Require(_promptedUser is not null, "answers that nobody asked for");
                OnAnswers(ref reader, _promptedUser);
                break;
        }

        sender.Flush();
    }

    private static void Require([DoesNotReturnIf(false)] bool isRight, string fault)
    {
        if (!isRight)
        {
            throw new RemoteProtocolException($"The client broke the protocol: it sent {fault}.");
        }
    }

    private void OnServiceRequest(ref WireReader reader)
    {
        string service = reader.ReadText();
        reader.ExpectEnd();
        Require(!_hasService && service == "ssh-userauth", $"a request for the service '{RemoteText.Escape(service)}'");
        _hasService = true;
        using var accept = new WireBuffer();
        accept.WriteByte(SshMessage.ServiceAccept);
        accept.WriteText(service);
        sender.Enqueue(accept.Span);
    }

    // A request ends the one before it, a prompt included. Whether the user is known the answers do not say.
    private void OnRequest(ReadOnlySpan<byte> payload, ref WireReader reader)
    {
        _promptedUser = null;
        string user = reader.ReadText();
        string service = reader.ReadText();
        string name = reader.ReadText();

        // It is the method "publickey" in all but its form.
        bool isHostBound = options.AnnouncesHostBound && name == HostBound;
        string method = isHostBound ? "publickey" : name;
        SayBanner();
        bool isMethodOpen = options.Methods.Contains(method) && !_passed.Contains(method);
        bool mayPass = isMethodOpen && user == options.UserName && service == "ssh-connection";
        switch (method)
        {
            case "none":
                reader.ExpectEnd();
                Judge(method, mayPass);
                break;
            case "password":
                OnPassword(method, mayPass, ref reader);
                break;
            case "publickey":
                OnPublicKey(method, mayPass, isHostBound, payload, ref reader);
                break;
            case "keyboard-interactive" when isMethodOpen:
                _ = reader.ReadString();
                _ = reader.ReadString();
                reader.ExpectEnd();
                _promptedUser = user;
                _isCodeDue = false;
                Prompt("Password: ");
                break;
            default:
                Judge(method, false);
                break;
        }
    }

    // A change of the password is refused by a server that has not asked for one, and one to another password than the options
    // name is asked for again (RFC 4252 section 8).
    private void OnPassword(string method, bool mayPass, ref WireReader reader)
    {
        bool isChange = reader.ReadBoolean();
        string password = reader.ReadText();
        string? changed = isChange ? reader.ReadText() : null;
        reader.ExpectEnd();
        bool isRight = mayPass && password == options.Password;
        if (isRight && options.NewPassword is { } expected && changed != expected)
        {
            using var question = new WireBuffer();
            question.WriteByte(SshMessage.UserAuthReply60);
            question.WriteText("The password has expired.");
            question.WriteText("");
            sender.Enqueue(question.Span);
            return;
        }

        Judge(method, isRight && isChange == options.NewPassword is not null);
    }

    // Without a signature it is the question whether the key would do. The signature is over the session id and the request
    // in front of it (RFC 4252 section 7), the host key of a host-bound one included.
    private void OnPublicKey(string method, bool mayPass, bool isHostBound, ReadOnlySpan<byte> payload, ref WireReader reader)
    {
        bool isSigned = reader.ReadBoolean();
        string name = reader.ReadText();
        ReadOnlySpan<byte> blob = reader.ReadString();
        if (isHostBound)
        {
            bool isOurs = reader.ReadString().SequenceEqual(exchange.HostKeyBlob.Span);
            Require(isOurs, "a login that is bound to another host key than it was shown");
        }

        ReadOnlySpan<byte> request = payload[..^reader.Remaining];
        ReadOnlySpan<byte> signature = isSigned ? reader.ReadString() : default;
        reader.ExpectEnd();

        // A certificate goes under a name of its own, and its signature names the plain algorithm.
        bool isNamed =
            SshSignatureAlgorithms.TryParse(name, out SshSignatureAlgorithm algorithm, out bool isCertificate)
            && _algorithms.Contains(SshAlgorithms.NameOf(algorithm));
        SshPublicKey? key =
            !mayPass || !isNamed ? null
            : isCertificate ? FindCertifiedKey(blob)
            : FindUserKey(blob);
        bool isKnown = key is not null && key.SignatureAlgorithms.Contains(algorithm) && IsAnnounced(algorithm, isCertificate);
        if (isKnown && !isSigned)
        {
            using var wouldDo = new WireBuffer();
            wouldDo.WriteByte(SshMessage.UserAuthReply60);
            wouldDo.WriteText(name);
            wouldDo.WriteString(blob);
            sender.Enqueue(wouldDo.Span);
            return;
        }

        using var signed = new WireBuffer();
        signed.WriteString(exchange.SessionId.Span);
        signed.WriteBytes(request);
        bool isAccepted = isKnown && key!.Verify(algorithm, signed.Span, signature);
        if (!isAccepted)
        {
            lock (_gate)
            {
                _refused.Add(name);
            }
        }

        Judge(method, isAccepted);
    }

    private SshPublicKey? FindUserKey(ReadOnlySpan<byte> blob)
    {
        foreach (SshPublicKey key in options.UserKeys)
        {
            if (key.Blob.Span.SequenceEqual(blob))
            {
                return key;
            }
        }

        return null;
    }

    // The key that a certificate lets in, or null. OpenSSH asks the same of one (PROTOCOL.certkeys).
    private SshPublicKey? FindCertifiedKey(ReadOnlySpan<byte> blob)
    {
        SshCertificate certificate;
        try
        {
            certificate = SshCertificate.FromBlob(blob, options.Limits);
        }
        catch (SshKeyException)
        {
            return null;
        }

        DateTimeOffset now = options.Time.GetUtcNow();
        bool isIssued =
            certificate.IsSignatureVerified
            && certificate.Role == SshCertificateRole.User
            && options.UserAuthorities.Contains(certificate.Authority);
        bool isValid =
            (certificate.ValidAfter is not { } start || start <= now) && (certificate.ValidBefore is not { } end || now < end);
        return isIssued && isValid && certificate.CriticalOptions.Count == 0 && certificate.Principals.Contains(options.UserName)
            ? certificate.Key
            : null;
    }

    // What the server announced binds RSA keys, which have two algorithms. A list that names neither of the two says nothing
    // about them: OpenSSH 7.4 sent such a one and took both, but no certificate under either, whose names came later.
    private bool IsAnnounced(SshSignatureAlgorithm algorithm, bool isCertificate)
    {
        string name = SshAlgorithms.NameOf(algorithm);
        return !IsOfRsa(name)
            || options.SignatureAlgorithms is not { } names
            || names.Contains(name)
            || (!isCertificate && !names.Any(IsOfRsa));
    }

    private static bool IsOfRsa(string algorithm) => algorithm.StartsWith("rsa-sha2-", StringComparison.Ordinal);

    private void Prompt(string text)
    {
        using var request = new WireBuffer();
        request.WriteByte(SshMessage.UserAuthReply60);
        request.WriteText("");
        request.WriteText("");
        request.WriteText("");
        request.WriteUInt32(1);
        request.WriteText(text);
        request.WriteBoolean(false);
        sender.Enqueue(request.Span);
    }

    private void OnAnswers(ref WireReader reader, string user)
    {
        _promptedUser = null;
        uint count = reader.ReadUInt32();
        string? answer = null;
        for (uint i = 0; i < count; i++)
        {
            answer = reader.ReadText();
        }

        reader.ExpectEnd();
        bool isRight = count == 1 && user == options.UserName && answer == (_isCodeDue ? options.Code : options.Password);
        if (isRight && !_isCodeDue && options.Code is not null)
        {
            _promptedUser = user;
            _isCodeDue = true;
            Prompt("Code: ");
            return;
        }

        Judge("keyboard-interactive", isRight);
    }

    private void SayBanner()
    {
        if (options.Banner is not { } text || _hasSaidBanner)
        {
            return;
        }

        _hasSaidBanner = true;
        using var banner = new WireBuffer();
        banner.WriteByte(SshMessage.UserAuthBanner);
        banner.WriteText(text);
        banner.WriteText("");
        sender.Enqueue(banner.Span);
    }

    // The verdict on one request. "none" is not a method that a server may name (RFC 4252 section 5.2).
    private void Judge(string method, bool isAccepted)
    {
        if (isAccepted)
        {
            _passed.Add(method);
        }
        else if (method == "password")
        {
            _refusedPasswords++;
        }

        bool isPasswordOver = _refusedPasswords >= options.PasswordTries;
        string[] left = [.. options.Methods.Where(name => !_passed.Contains(name) && !(isPasswordOver && name == "password"))];
        if (isAccepted && (left.Length == 0 || !options.RequiresAllMethods))
        {
            IsDone = true;
            sender.Enqueue([SshMessage.UserAuthSuccess]);
            return;
        }

        using var refusal = new WireBuffer();
        refusal.WriteByte(SshMessage.UserAuthFailure);
        refusal.WriteNameList(left.Where(static name => name != "none"));
        refusal.WriteBoolean(isAccepted);
        sender.Enqueue(refusal.Span);
    }
}
