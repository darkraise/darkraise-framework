using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Remote.Testing;

// Makes certificates in OpenSSH's format (PROTOCOL.certkeys), right ones and wrong ones: `authority` signs one over `key`. What is
// not set makes a certificate for the user "user" that is valid for ever. The format is written here after its description, and
// SshCertificate is asked nothing about it, so that the two check each other. Every call signs anew, and an ECDSA authority signs
// differently each time: a test that needs the same certificate twice keeps it.
[Experimental("DRREMOTE001")]
internal sealed class CertificateBuilder(SshPublicKey key, SshPrivateKey authority)
{
    // 1 is a user's certificate and 2 a host's.
    public uint Role { get; init; } = 1;

    public ulong Serial { get; init; }

    public string KeyId { get; init; } = "test";

    public IReadOnlyList<string> Principals { get; init; } = ["user"];

    // Seconds since 1970, UTC. These two values are no bound.
    public ulong ValidAfter { get; init; }

    public ulong ValidBefore { get; init; } = ulong.MaxValue;

    // They are written as they stand here, in order or not. Data is the content of an entry's second string: nothing for an entry
    // that is only there, and for one with a value, such as force-command, the value as a string of its own.
    public IReadOnlyList<(string Name, byte[] Data)> CriticalOptions { get; init; } = [];

    public IReadOnlyList<(string Name, byte[] Data)> Extensions { get; init; } = [];

    // An algorithm of the authority's key. Null: its first.
    public SshSignatureAlgorithm? SignsWith { get; init; }

    // Sees each field by its name, in the order of the format, and returns what is written in its place: "certificate type",
    // "nonce", "key" (all fields of the key behind its type, as they are), "serial", "role", "key id", "principals", "valid after",
    // "valid before", "critical options", "extensions", "reserved", "authority key" and "signature". Of a field that is a string it
    // sees the content, and the length in front is that of what it returns. The authority signs what was written.
    public Func<string, byte[], byte[]>? Field { get; init; }

    // Bytes behind the end.
    public byte[] Behind { get; init; } = [];

    // OpenSSH's name for a certificate over a key of this type: "ssh-ed25519-cert-v01@openssh.com" over an ssh-ed25519 key, and
    // "sk-ssh-ed25519-cert-v01@openssh.com" over an sk-ssh-ed25519@openssh.com one.
    private string Type => $"{key.KeyType.Replace("@openssh.com", "", StringComparison.Ordinal)}-cert-v01@openssh.com";

    public byte[] Blob()
    {
        var plain = new WireReader(key.Blob.Span, "The certified key");
        _ = plain.ReadString();
        byte[] keyFields = plain.ReadBytes(plain.Remaining).ToArray();

        using var blob = new WireBuffer();
        WriteString(blob, "certificate type", Encoding.ASCII.GetBytes(Type));

        // An authority in use draws these at random, which makes two certificates differ in every hash.
        WriteString(blob, "nonce", [.. Enumerable.Repeat((byte)0x4E, 32)]);
        WriteFixed(blob, "key", keyFields);
        WriteFixed(blob, "serial", Number(Serial));
        WriteFixed(blob, "role", Number(Role));
        WriteString(blob, "key id", Encoding.UTF8.GetBytes(KeyId));
        WriteString(blob, "principals", Joined(Principals));
        WriteFixed(blob, "valid after", Number(ValidAfter));
        WriteFixed(blob, "valid before", Number(ValidBefore));
        WriteString(blob, "critical options", Joined(CriticalOptions));
        WriteString(blob, "extensions", Joined(Extensions));
        WriteString(blob, "reserved", []);
        WriteString(blob, "authority key", authority.PublicKey.Blob.ToArray());
        SshSignatureAlgorithm algorithm = SignsWith ?? authority.PublicKey.SignatureAlgorithms[0];
        WriteString(blob, "signature", authority.Sign(algorithm, blob.Span));
        blob.WriteBytes(Behind);
        return blob.Span.ToArray();
    }

    // Throws the SshKeyException of a certificate that SshCertificate refuses.
    public SshCertificate Certificate() => SshCertificate.FromBlob(Blob());

    // The line of a -cert.pub file, without its line break: the type, the blob in base64 and, unless it is empty, the comment.
    public string Line(string comment = "")
    {
        string line = $"{Type} {Convert.ToBase64String(Blob())}";
        return comment.Length == 0 ? line : $"{line} {comment}";
    }

    private static byte[] Number(uint value)
    {
        byte[] number = new byte[sizeof(uint)];
        BinaryPrimitives.WriteUInt32BigEndian(number, value);
        return number;
    }

    private static byte[] Number(ulong value)
    {
        byte[] number = new byte[sizeof(ulong)];
        BinaryPrimitives.WriteUInt64BigEndian(number, value);
        return number;
    }

    private static byte[] Joined(IReadOnlyList<string> texts)
    {
        using var joined = new WireBuffer();
        foreach (string text in texts)
        {
            joined.WriteText(text);
        }

        return joined.Span.ToArray();
    }

    private static byte[] Joined(IReadOnlyList<(string Name, byte[] Data)> entries)
    {
        using var joined = new WireBuffer();
        foreach ((string name, byte[] data) in entries)
        {
            joined.WriteText(name);
            joined.WriteString(data);
        }

        return joined.Span.ToArray();
    }

    private void WriteString(WireBuffer blob, string name, byte[] content) => blob.WriteString(Seen(name, content));

    private void WriteFixed(WireBuffer blob, string name, byte[] content) => blob.WriteBytes(Seen(name, content));

    private byte[] Seen(string name, byte[] content) => Field is null ? content : Field(name, content);
}
