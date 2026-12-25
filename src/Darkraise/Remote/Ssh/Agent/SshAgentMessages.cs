using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Remote.Ssh.Agent;

// The two exchanges of the agent protocol (RFC 9987) that this side makes: the list of keys and a signature. A message is a
// uint32 length, a type byte and fields, and the length counts what follows it. The requests are whole messages; the readers
// take an answer without its length. Whatever is wrong with an answer is an SshAgentException, and an answer ends where its
// fields end.
[Experimental("DRREMOTE001")]
internal static class SshAgentMessages
{
    public const int LengthSize = sizeof(uint);

    private const byte Failure = 5;
    private const byte RequestIdentities = 11;
    private const byte IdentitiesAnswer = 12;
    private const byte SignRequest = 13;
    private const byte SignResponse = 14;

    // An ssh-rsa key makes three kinds of signature, and only these flags of a request tell them apart.
    private const uint RsaSha256Flag = 2;
    private const uint RsaSha512Flag = 4;

    // What an agent signs with a security key that it reaches through a browser's interface, which Windows has. The signature
    // is one of the same key all the same, and servers take it.
    private const string BrowserSecurityKeyName = "webauthn-sk-ecdsa-sha2-nistp256@openssh.com";

    private const string Answer = "The SSH agent's answer";
    private const int MaxNameLength = 64;

    // An RSA key of 16,384 bits, the longest there is here, signs in 2,068 bytes. What is much longer is no signature, and might
    // not fit into a message to the server.
    private const int MaxSignatureLength = 4_096;

    public static byte[] WriteListRequest() => [0, 0, 0, 1, RequestIdentities];

    // The agent finds its key by the blob it listed.
    public static byte[] WriteSignRequest(
        ReadOnlySpan<byte> keyBlob,
        ReadOnlySpan<byte> data,
        SshSignatureAlgorithm algorithm,
        RemoteLimits limits
    )
    {
        long length = sizeof(byte) + (3L * sizeof(uint)) + keyBlob.Length + data.Length;
        if (length > limits.MaxAgentMessageLength)
        {
            throw Exceeds(
                "There is too much to sign for one message to the SSH agent.",
                nameof(RemoteLimits.MaxAgentMessageLength),
                limits.MaxAgentMessageLength
            );
        }

        using var message = new WireBuffer(LengthSize + (int)length);
        message.WriteUInt32((uint)length);
        message.WriteByte(SignRequest);
        message.WriteString(keyBlob);
        message.WriteString(data);
        message.WriteUInt32(
            algorithm switch
            {
                SshSignatureAlgorithm.RsaSha512 => RsaSha512Flag,
                SshSignatureAlgorithm.RsaSha256 => RsaSha256Flag,
                _ => 0,
            }
        );
        return message.Span.ToArray();
    }

    // The length of an answer, held against the limit before a buffer is made for it. An answer has a type byte at least.
    public static int ReadLength(ReadOnlySpan<byte> bytes, RemoteLimits limits)
    {
        uint length = BinaryPrimitives.ReadUInt32BigEndian(bytes);
        if (length == 0)
        {
            throw new SshAgentException($"{Answer} is empty.", SshAgentError.Malformed);
        }

        if (length > limits.MaxAgentMessageLength)
        {
            throw Exceeds($"{Answer} is too long.", nameof(RemoteLimits.MaxAgentMessageLength), limits.MaxAgentMessageLength);
        }

        return (int)length;
    }

    // The keys and certificates in the agent's order, without those whose blob is no key at all.
    public static List<SshAgentIdentity> ReadIdentities(ReadOnlySpan<byte> answer, RemoteLimits limits)
    {
        try
        {
            var reader = new WireReader(answer, Answer);
            ExpectType(ref reader, IdentitiesAnswer);
            uint count = reader.ReadUInt32();
            if (count > limits.MaxAgentIdentities)
            {
                throw Exceeds(
                    "The SSH agent lists too many keys.",
                    nameof(RemoteLimits.MaxAgentIdentities),
                    limits.MaxAgentIdentities
                );
            }

            // Not sized from the count, which nothing has borne out yet.
            var identities = new List<SshAgentIdentity>();
            for (uint i = 0; i < count; i++)
            {
                ReadOnlySpan<byte> blob = reader.ReadString();
                string comment = reader.ReadText();
                if (ReadIdentity(blob, comment, limits) is { } identity)
                {
                    identities.Add(identity);
                }
            }

            reader.ExpectEnd();
            return identities;
        }
        catch (RemoteProtocolException error)
        {
            throw Malformed(error);
        }
    }

    // The signature blob, whatever it holds.
    public static byte[] ReadSignature(ReadOnlySpan<byte> answer)
    {
        try
        {
            var reader = new WireReader(answer, Answer);
            ExpectType(ref reader, SignResponse);
            byte[] signature = reader.ReadString().ToArray();
            reader.ExpectEnd();
            return signature;
        }
        catch (RemoteProtocolException error)
        {
            throw Malformed(error);
        }
    }

    // A signature blob starts with the name of its algorithm. An agent that does not know the flags signs with SHA-1
    // whatever it was asked for, and some hold keys that they sign with in a way of their own. A signature with a certified key
    // carries the plain name too. What stands behind the name is passed on as it is: the server judges it.
    public static void ExpectAlgorithm(ReadOnlySpan<byte> signature, SshSignatureAlgorithm algorithm)
    {
        if (signature.Length > MaxSignatureLength)
        {
            throw new SshAgentException("The SSH agent's signature is too long.", SshAgentError.Malformed);
        }

        string wanted = SshSignatureAlgorithms.NameOf(algorithm);
        try
        {
            var reader = new WireReader(signature, "The SSH agent's signature");
            ReadOnlySpan<byte> name = reader.ReadString();
            bool isRight =
                Ascii.Equals(name, wanted)
                || (algorithm == SshSignatureAlgorithm.SecurityKeyEcdsaNistP256 && Ascii.Equals(name, BrowserSecurityKeyName));
            if (!isRight)
            {
                throw new SshAgentException(
                    $"The SSH agent signed with '{RemoteText.Escape(name, MaxNameLength)}' and not with '{wanted}'.",
                    SshAgentError.Malformed
                );
            }
        }
        catch (RemoteProtocolException error)
        {
            throw Malformed(error);
        }
    }

    // An agent says no with the same byte to every request, and gives no reason.
    private static void ExpectType(ref WireReader reader, byte expected)
    {
        byte type = reader.ReadByte();
        if (type == Failure)
        {
            throw new SshAgentException("The SSH agent refused the request.", SshAgentError.Refused);
        }

        if (type != expected)
        {
            throw new SshAgentException(
                string.Create(CultureInfo.InvariantCulture, $"{Answer} is a message of type {type}, not of type {expected}."),
                SshAgentError.Malformed
            );
        }
    }

    private static SshAgentIdentity? ReadIdentity(ReadOnlySpan<byte> blob, string comment, RemoteLimits limits)
    {
        SshPublicKey key;
        try
        {
            key = SshPublicKey.FromBlob(blob);
        }
        catch (SshKeyException)
        {
            return null;
        }

        return ReadCertificate(blob, key.KeyType, limits) is { } certificate
            ? new SshAgentIdentity(certificate.Key, comment, certificate)
            : new SshAgentIdentity(key, comment);
    }

    // Null for a plain key, and for a certificate that is damaged, which stays a key of a type that nobody can use.
    private static SshCertificate? ReadCertificate(ReadOnlySpan<byte> blob, string type, RemoteLimits limits)
    {
        if (!SshCertificate.KeyTypes.Contains(type))
        {
            return null;
        }

        try
        {
            return SshCertificate.FromBlob(blob, limits);
        }
        catch (SshKeyException)
        {
            return null;
        }
    }

    private static SshAgentException Malformed(RemoteProtocolException error) =>
        new(error.Message, SshAgentError.Malformed, error);

    private static SshAgentException Exceeds(string what, string limit, int value)
    {
        RemoteProtocolException error = RemoteProtocolException.Exceeds(limit, value, endpoint: null);
        return new SshAgentException($"{what} {error.Message}", SshAgentError.Malformed, error);
    }
}
