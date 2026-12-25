using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Remote.Ssh.Authentication;

// The messages of the login: 50 to 53 of RFC 4252, 60 and 61, which mean something else in each method, and the request for the
// service that comes before them (RFC 4253 section 10). A reader takes a whole payload. What does not have the form of its
// message, or goes on behind its last field, is a RemoteProtocolException, but for two forms that servers in use send.
[Experimental("DRREMOTE001")]
internal static class SshAuthenticatorMessages
{
    public const string LoginService = "ssh-userauth";

    // OpenSSH's form of a signed request with a key, which ends with the host's key (PROTOCOL section 3.1). The method is
    // publickey all the same: the query goes under that name, and so do the server's lists.
    public const string HostBoundPublicKey = "publickey-hostbound-v00@openssh.com";

    // What a login leads to. Every request names it, although there is no other.
    private const string ConnectionService = "ssh-connection";

    public static void WriteServiceRequest(WireBuffer message)
    {
        message.WriteByte(SshMessage.ServiceRequest);
        message.WriteText(LoginService);
    }

    // The part that the requests of all methods have in common. The method's own fields follow.
    public static void WriteRequest(WireBuffer message, string userName, string method)
    {
        message.WriteByte(SshMessage.UserAuthRequest);
        message.WriteText(userName);
        message.WriteText(ConnectionService);
        message.WriteText(method);
    }

    // The fields of a public key request, but for what ends a signed one: the host's key in OpenSSH's form, and the
    // signature. For a certificate `algorithm` is the certificate's, and `blob` is the certificate.
    public static void WriteKey(WireBuffer message, bool isSigned, string algorithm, ReadOnlySpan<byte> blob)
    {
        message.WriteBoolean(isSigned);
        message.WriteText(algorithm);
        message.WriteString(blob);
    }

    // Another thread may dispose of the secret meanwhile. It is read once more behind the copy, which throws then, so that a
    // cleared password never goes to the server as one.
    public static void WriteSecret(WireBuffer message, RemoteSecret secret)
    {
        message.WriteString(secret.Span);
        _ = secret.Span;
    }

    // One answer for each prompt, in the order of the prompts. A request without prompts wants a message without answers.
    public static void WriteAnswers(WireBuffer message, ReadOnlySpan<RemoteSecret> answers)
    {
        message.WriteByte(SshMessage.UserAuthInfoResponse);
        message.WriteUInt32((uint)answers.Length);
        foreach (RemoteSecret answer in answers)
        {
            WriteSecret(message, answer);
        }
    }

    // The name of the service, or null: some old servers send none.
    public static string? ReadServiceAccept(ReadOnlySpan<byte> payload, RemoteEndpoint endpoint)
    {
        WireReader reader = Open(payload, "SERVICE_ACCEPT", endpoint);
        if (reader.End)
        {
            return null;
        }

        string service = reader.ReadText();
        reader.ExpectEnd();
        return service;
    }

    public static void ReadSuccess(ReadOnlySpan<byte> payload, RemoteEndpoint endpoint) =>
        Open(payload, "USERAUTH_SUCCESS", endpoint).ExpectEnd();

    // The methods that can go on, and whether the server has accepted the request and wants more.
    public static (string[] Methods, bool IsPartialSuccess) ReadFailure(
        ReadOnlySpan<byte> payload,
        RemoteLimits limits,
        RemoteEndpoint endpoint
    )
    {
        WireReader reader = Open(payload, "USERAUTH_FAILURE", endpoint);
        string[] methods = reader.ReadNameList(limits.MaxNameListLength);
        bool isPartialSuccess = reader.ReadBoolean();
        reader.ExpectEnd();
        return (methods, isPartialSuccess);
    }

    // The text. What follows the language is ignored, because Huawei's devices send something there.
    public static string ReadBanner(ReadOnlySpan<byte> payload, RemoteEndpoint endpoint)
    {
        WireReader reader = Open(payload, "USERAUTH_BANNER", endpoint);
        string text = reader.ReadText();
        _ = reader.ReadString();
        return text;
    }

    // The blob of the key that the server would take. The algorithm in front of it is not looked at: some servers name the type
    // of the key there.
    public static byte[] ReadPublicKeyOk(ReadOnlySpan<byte> payload, RemoteEndpoint endpoint)
    {
        WireReader reader = Open(payload, "USERAUTH_PK_OK", endpoint);
        _ = reader.ReadString();
        byte[] blob = reader.ReadString().ToArray();
        reader.ExpectEnd();
        return blob;
    }

    // What the server says about the password that has to be changed.
    public static string ReadPasswordChange(ReadOnlySpan<byte> payload, RemoteEndpoint endpoint)
    {
        WireReader reader = Open(payload, "USERAUTH_PASSWD_CHANGEREQ", endpoint);
        string prompt = reader.ReadText();
        _ = reader.ReadString();
        reader.ExpectEnd();
        return prompt;
    }

    // The list grows with the prompts that are there and is never sized by their number, which is the server's.
    public static (string Name, string Instruction, List<SshInteractivePrompt> Prompts) ReadInteractiveRequest(
        ReadOnlySpan<byte> payload,
        RemoteLimits limits,
        RemoteEndpoint endpoint
    )
    {
        WireReader reader = Open(payload, "USERAUTH_INFO_REQUEST", endpoint);
        string name = reader.ReadText();
        string instruction = reader.ReadText();
        _ = reader.ReadString();
        uint count = reader.ReadUInt32();
        if (count > limits.MaxAuthenticationPrompts)
        {
            throw RemoteProtocolException.Exceeds(
                nameof(RemoteLimits.MaxAuthenticationPrompts),
                limits.MaxAuthenticationPrompts,
                endpoint
            );
        }

        var prompts = new List<SshInteractivePrompt>();
        for (; count > 0; count--)
        {
            string text = reader.ReadText();
            prompts.Add(new SshInteractivePrompt(text, echo: reader.ReadBoolean()));
        }

        reader.ExpectEnd();
        return (name, instruction, prompts);
    }

    // Behind the number, which the caller has looked at.
    private static WireReader Open(ReadOnlySpan<byte> payload, string what, RemoteEndpoint endpoint)
    {
        var reader = new WireReader(payload, what, endpoint);
        _ = reader.ReadByte();
        return reader;
    }
}
