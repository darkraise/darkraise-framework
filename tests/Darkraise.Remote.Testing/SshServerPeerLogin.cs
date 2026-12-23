using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Remote.Testing;

// The server's side of a login (RFC 4252, RFC 4256), with the user and the methods of the options. The receiving loop alone
// calls it.
[Experimental("DRREMOTE001")]
internal sealed class SshServerPeerLogin(SshServerPeerOptions options, SshServerPeerSender sender, SshServerPeerExchange exchange)
{
    private readonly HashSet<string> _passed = [];
    private bool _hasService;
    private bool _hasSaidBanner;

    // Whom keyboard-interactive was started for, while the answer to its prompt is due.
    private string? _promptedUser;

    public bool IsDone { get; private set; }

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
        string method = reader.ReadText();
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
                OnPublicKey(method, mayPass, payload, ref reader);
                break;
            case "keyboard-interactive" when isMethodOpen:
                _ = reader.ReadString();
                _ = reader.ReadString();
                reader.ExpectEnd();
                _promptedUser = user;
                Prompt();
                break;
            default:
                Judge(method, false);
                break;
        }
    }

    // A change of the password, which this server never asks for, is refused.
    private void OnPassword(string method, bool mayPass, ref WireReader reader)
    {
        bool isChange = reader.ReadBoolean();
        string password = reader.ReadText();
        if (isChange)
        {
            _ = reader.ReadString();
        }

        reader.ExpectEnd();
        Judge(method, mayPass && !isChange && password == options.Password);
    }

    // Without a signature it is the question whether the key would do. The signature is over the session id and the request
    // in front of it (RFC 4252 section 7).
    private void OnPublicKey(string method, bool mayPass, ReadOnlySpan<byte> payload, ref WireReader reader)
    {
        bool isSigned = reader.ReadBoolean();
        string name = reader.ReadText();
        ReadOnlySpan<byte> blob = reader.ReadString();
        ReadOnlySpan<byte> request = payload[..^reader.Remaining];
        ReadOnlySpan<byte> signature = isSigned ? reader.ReadString() : default;
        reader.ExpectEnd();

        SshPublicKey? key = mayPass ? FindUserKey(blob) : null;
        bool isKnown =
            SshSignatureAlgorithms.TryParse(name, out SshSignatureAlgorithm algorithm)
            && key is not null
            && key.SignatureAlgorithms.Contains(algorithm)
            && IsAnnounced(name);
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
        Judge(method, isKnown && key!.Verify(algorithm, signed.Span, signature));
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

    // What the server announced binds RSA keys, which have two algorithms. A list that names neither of the two says nothing
    // about them: OpenSSH 7.4 sent such a one and took both.
    private bool IsAnnounced(string algorithm) =>
        !IsOfRsa(algorithm) || options.SignatureAlgorithms is not { } names || names.Contains(algorithm) || !names.Any(IsOfRsa);

    private static bool IsOfRsa(string algorithm) => algorithm.StartsWith("rsa-sha2-", StringComparison.Ordinal);

    private void Prompt()
    {
        using var request = new WireBuffer();
        request.WriteByte(SshMessage.UserAuthReply60);
        request.WriteText("");
        request.WriteText("");
        request.WriteText("");
        request.WriteUInt32(1);
        request.WriteText("Password: ");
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
        Judge("keyboard-interactive", count == 1 && user == options.UserName && answer == options.Password);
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

        string[] left = [.. options.Methods.Where(name => !_passed.Contains(name))];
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
