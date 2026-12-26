using System.Diagnostics.CodeAnalysis;
using System.Text;
using Darkraise.Remote.Ssh.Keys.Parsers;

namespace Darkraise.Remote.Ssh.Keys;

/// <summary>
/// A certificate of OpenSSH: a public key together with what an authority says about it, signed by the authority. A host proves
/// with it that it is the host it says it is, and a user logs in with it. It does not change and may be used from any thread.
/// </summary>
/// <remarks>
/// <para>
/// Reading one checks its form and its signature and nothing else. Whether the authority is trusted, whom the certificate is for
/// and whether it is valid now is another question: <see cref="HostKeyContext.CheckCertificate"/> answers it for a host, and at a
/// login the server does.
/// </para>
/// <para>
/// <see cref="KeyId"/>, <see cref="Principals"/> and <see cref="CriticalOptions"/> are untrusted text: pass each through
/// <see cref="RemoteText.Escape(string, int, bool)"/> before showing or logging it.
/// </para>
/// </remarks>
[Experimental("DRREMOTE001")]
public sealed class SshCertificate
{
    private const uint UserRole = (uint)SshCertificateRole.User;
    private const uint HostRole = (uint)SshCertificateRole.Host;

    // The last second that a DateTimeOffset can be.
    private static readonly ulong LastSecond = (ulong)DateTimeOffset.MaxValue.ToUnixTimeSeconds();

    private readonly byte[] _blob;

    // The authority signs every byte in front of its signature's length, with which the blob ends.
    private readonly int _signedLength;

    private SshCertificate(byte[] blob, int signedLength, SshPublicKey key, SshPublicKey authority)
    {
        _blob = blob;
        _signedLength = signedLength;
        Key = key;
        Authority = authority;
    }

    /// <summary>
    /// The types of the certificates this module reads, such as <c>ssh-ed25519-cert-v01@openssh.com</c>. A verifier of an
    /// application returns them from <see cref="IHostKeyVerifier.GetKnownKeyTypesAsync"/>, in front of the types of the keys it
    /// knows, for a host that one of its authorities covers: only then does a host that has a key as well show its certificate.
    /// </summary>
    public static IReadOnlyList<string> KeyTypes { get; } = [.. SshSignatureAlgorithms.ForCertificates.Select(TypeOf).Distinct()];

    /// <summary>
    /// The certified key, as a plain key. Its fingerprint is what <c>ssh-keygen -l</c> prints for the certificate.
    /// </summary>
    public SshPublicKey Key { get; }

    /// <summary>
    /// The key that signed the certificate, or that the certificate says has signed it: see <see cref="IsSignatureVerified"/>.
    /// </summary>
    public SshPublicKey Authority { get; }

    /// <summary>Whether the certificate is a user's or a host's.</summary>
    public SshCertificateRole Role { get; private init; }

    /// <summary>The number the authority gave the certificate, 0 when it gave none.</summary>
    public ulong Serial { get; private init; }

    /// <summary>
    /// What the authority calls the certificate. A server writes it to its log at a login. It is untrusted text: pass it through
    /// <see cref="RemoteText.Escape(string, int, bool)"/> before showing or logging it.
    /// </summary>
    public string KeyId { get; private init; } = "";

    /// <summary>
    /// Whom the certificate is for: the names of accounts, or the names and addresses of hosts, in which <c>*</c> stands for any
    /// run of characters and <c>?</c> for one. An empty list names no host, and for a login the server judges it. They are
    /// untrusted text: pass each through <see cref="RemoteText.Escape(string, int, bool)"/> before showing or logging it.
    /// </summary>
    public IReadOnlyList<string> Principals { get; private init; } = [];

    /// <summary>
    /// The names of the critical options, such as <c>force-command</c>. Whoever judges the certificate refuses it when it does
    /// not know one of them. They are untrusted text: pass each through <see cref="RemoteText.Escape(string, int, bool)"/> before
    /// showing or logging it.
    /// </summary>
    public IReadOnlyList<string> CriticalOptions { get; private init; } = [];

    /// <summary>
    /// The first moment at which the certificate is valid, or null when it has no such bound. One that lies beyond the last
    /// moment .NET knows is that moment.
    /// </summary>
    public DateTimeOffset? ValidAfter { get; private init; }

    /// <summary>
    /// The moment from which on the certificate is valid no longer, or null when it has no such bound. One that lies beyond the
    /// last moment .NET knows is that moment.
    /// </summary>
    public DateTimeOffset? ValidBefore { get; private init; }

    /// <summary>The certificate as it stands in SSH messages and, in base64, in files.</summary>
    public ReadOnlyMemory<byte> Blob => _blob;

    /// <summary>
    /// Whether <see cref="Authority"/> has signed the certificate. A certificate whose signature is wrong is not read at all, so
    /// this is false only where this module cannot check the signature: for an authority of a type it does not know, for an RSA
    /// one that signed with SHA-1, and for a security key that signed through a browser.
    /// </summary>
    /// <remarks>
    /// While it is false nobody vouches for anything in the certificate, <see cref="Authority"/> included, because anyone on the
    /// path can write one that names somebody else's authority. Do not show it as issued by that authority. It never vouches for
    /// a host, and it can still be presented at a login, where the server alone judges it.
    /// </remarks>
    public bool IsSignatureVerified => AuthorityAlgorithm is not null;

    // What the signature of the authority was verified with, null when it was not. FromBlob sets it before anybody has the
    // certificate.
    internal SshSignatureAlgorithm? AuthorityAlgorithm { get; private set; }

    /// <summary>Reads a certificate from its blob, which is copied, and verifies its signature.</summary>
    /// <param name="blob">The certificate as it stands in an SSH message.</param>
    /// <param name="limits">
    /// The limits to read within, or null for <see cref="RemoteLimits.Default"/>. The one that counts here is
    /// <see cref="RemoteLimits.MaxCertificateEntries"/>.
    /// </param>
    /// <returns>The certificate. <see cref="IsSignatureVerified"/> says whether its signature could be verified.</returns>
    /// <exception cref="SshKeyException">
    /// The bytes are no certificate, or its signature does not hold (<see cref="SshKeyError.Malformed"/>). It is of a type this
    /// module does not know, or a plain key (<see cref="SshKeyError.Unsupported"/>). It passes a limit
    /// (<see cref="SshKeyError.TooLarge"/>). Its key or that of its authority is an RSA key of fewer than 1,024 bits
    /// (<see cref="SshKeyError.TooSmall"/>).
    /// </exception>
    public static SshCertificate FromBlob(ReadOnlySpan<byte> blob, RemoteLimits? limits = null)
    {
        SshCertificate certificate = ReadUnverified(blob, limits ?? RemoteLimits.Default);
        certificate.AuthorityAlgorithm = certificate.VerifyAuthority();
        return certificate;
    }

    /// <summary>Reads a certificate from the text of a <c>-cert.pub</c> file, as <c>ssh-keygen</c> writes it.</summary>
    /// <param name="text">
    /// The text. Its first line that is neither blank nor a comment, which starts with <c>#</c>, holds the type of the
    /// certificate, the blob in base64 and, optionally, a comment, with spaces or tabs between them. What follows is ignored.
    /// </param>
    /// <param name="limits">
    /// The limits to read within, or null for <see cref="RemoteLimits.Default"/>. Those that count here are
    /// <see cref="RemoteLimits.MaxKeyFileLength"/> and <see cref="RemoteLimits.MaxCertificateEntries"/>.
    /// </param>
    /// <returns>The certificate. <see cref="IsSignatureVerified"/> says whether its signature could be verified.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
    /// <exception cref="SshKeyException">
    /// The text holds no such line, its type is not the one in the blob, or the blob is refused as <see cref="FromBlob"/> says.
    /// </exception>
    public static SshCertificate Parse(string text, RemoteLimits? limits = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        limits ??= RemoteLimits.Default;
        if (text.Length > limits.MaxKeyFileLength)
        {
            throw KeyFileErrors.TooLarge(
                nameof(RemoteLimits.MaxKeyFileLength),
                limits.MaxKeyFileLength,
                "the text of the certificate is longer"
            );
        }

        ReadOnlySpan<char> line = FirstLineOf(text);
        int typeLength = line.IndexOfAny(' ', '\t');
        if (typeLength < 0 || line.Contains('\r'))
        {
            throw KeyFileErrors.Malformed("A certificate is one line: its type, white space and base64.");
        }

        ReadOnlySpan<char> encoded = line[typeLength..].TrimStart(" \t");
        int encodedLength = encoded.IndexOfAny(' ', '\t');
        if (encodedLength >= 0)
        {
            encoded = encoded[..encodedLength];
        }

        byte[] blob = new byte[encoded.Length / 4 * 3];
        if (!Convert.TryFromBase64Chars(encoded, blob, out int blobLength))
        {
            throw KeyFileErrors.Malformed("The blob of a certificate is not valid base64.");
        }

        SshCertificate certificate = FromBlob(blob.AsSpan(0, blobLength), limits);
        string type = SshSignatureAlgorithms.CertificateTypeOf(certificate.Key.KeyType);
        return line[..typeLength].SequenceEqual(type)
            ? certificate
            : throw KeyFileErrors.Malformed(
                $"The line names another type of certificate than its blob, which holds one of type {type}."
            );
    }

    // Reads a file as ssh-keygen writes it beside a key, or says why it cannot. Both are null when there is no such file. For
    // whom the certificate is and which key it certifies is looked at by the caller, who knows which key the file belongs to.
    internal static async Task<(SshCertificate? Certificate, Exception? Failure)> ReadFileAsync(
        string path,
        RemoteLimits limits,
        CancellationToken cancellationToken
    )
    {
        try
        {
            using SecretBuffer file = await SshPrivateKey.ReadFileAsync(path, limits, cancellationToken).ConfigureAwait(false);
            return (Parse(Encoding.UTF8.GetString(file.Span), limits), null);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return (null, null);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Whatever is wrong with the file, the key it stands beside is as good as without it.
            return (null, e);
        }
    }

    // The certificate without its signature verified: a revocation counts whoever has signed what it names.
    internal static SshCertificate ReadUnverified(ReadOnlySpan<byte> blob, RemoteLimits limits)
    {
        try
        {
            var reader = new WireReader(blob, "The certificate");
            SshSignatureAlgorithm algorithm = ReadType(ref reader);
            // The nonce, which only makes the signed bytes unpredictable.
            _ = reader.ReadString();
            SshPublicKey key = ReadKey(blob, ref reader, algorithm);
            ulong serial = reader.ReadUInt64();
            uint role = reader.ReadUInt32();
            if (role is not (UserRole or HostRole))
            {
                throw KeyFileErrors.Malformed("The certificate is neither a user's nor a host's.");
            }

            string keyId = ReadText(reader.ReadString(), "The key id");
            List<string> principals = ReadPrincipals(reader.ReadString(), limits);
            ulong validAfter = reader.ReadUInt64();
            ulong validBefore = reader.ReadUInt64();
            List<string> criticalOptions = ReadOptions(reader.ReadString(), "critical options", limits);
            _ = ReadOptions(reader.ReadString(), "extensions", limits);
            // Reserved, and ignored whatever it holds, as OpenSSH does.
            _ = reader.ReadString();
            SshPublicKey authority = ReadAuthority(reader.ReadString());
            int signedLength = blob.Length - reader.Remaining;
            _ = reader.ReadString();
            reader.ExpectEnd();
            return new SshCertificate(blob.ToArray(), signedLength, key, authority)
            {
                Role = (SshCertificateRole)role,
                Serial = serial,
                KeyId = keyId,
                Principals = [.. principals],
                CriticalOptions = [.. criticalOptions],
                ValidAfter = validAfter == 0 ? null : TimeOf(validAfter),
                ValidBefore = validBefore == ulong.MaxValue ? null : TimeOf(validBefore),
            };
        }
        catch (RemoteProtocolException e)
        {
            throw KeyFileErrors.Malformed(e.Message, e);
        }
    }

    // The algorithm that stands for the type of the certificate: RSA has two, and the first is as good as the second here.
    private static SshSignatureAlgorithm ReadType(ref WireReader reader)
    {
        ReadOnlySpan<byte> type = reader.ReadString();
        foreach (SshSignatureAlgorithm algorithm in SshSignatureAlgorithms.ForCertificates)
        {
            if (Ascii.Equals(type, TypeOf(algorithm)))
            {
                return algorithm;
            }
        }

        throw KeyFileErrors.Unsupported("The type of the certificate", type);
    }

    // The fields of the certified key stand as in its plain blob behind the type. How many they are the key's reader knows.
    private static SshPublicKey ReadKey(ReadOnlySpan<byte> blob, ref WireReader reader, SshSignatureAlgorithm algorithm)
    {
        ReadOnlySpan<byte> fields = blob[^reader.Remaining..];
        _ = SshPublicKeyMaterial.Read(algorithm, ref reader);
        using var plain = new WireBuffer();
        plain.WriteText(SshSignatureAlgorithms.KeyTypeOf(algorithm));
        plain.WriteBytes(fields[..^reader.Remaining]);
        return SshPublicKey.FromBlob(plain.Span);
    }

    // A certificate cannot sign another one: there are no chains.
    private static SshPublicKey ReadAuthority(ReadOnlySpan<byte> blob)
    {
        SshPublicKey authority;
        try
        {
            authority = SshPublicKey.FromBlob(blob);
        }
        catch (SshKeyException e) when (e.ShortRsaKeySize is not null)
        {
            // Without the size, which would be taken for that of the certified key.
            throw new SshKeyException(e.Message, e.Reason, e);
        }

        return KeyTypes.Contains(authority.KeyType)
            ? throw KeyFileErrors.Malformed("The authority of the certificate is a certificate itself.")
            : authority;
    }

    private static List<string> ReadPrincipals(ReadOnlySpan<byte> list, RemoteLimits limits)
    {
        var principals = new List<string>();
        var reader = new WireReader(list, "The certificate's list of principals");
        while (!reader.End)
        {
            RequireRoom(principals, "principals", limits);
            principals.Add(ReadText(reader.ReadString(), "A principal"));
        }

        return principals;
    }

    // The names of the options. Their order and their repeats are not looked at, as in OpenSSH, and what stands behind a name is
    // for whoever judges the certificate.
    private static List<string> ReadOptions(ReadOnlySpan<byte> list, string kind, RemoteLimits limits)
    {
        var names = new List<string>();
        var reader = new WireReader(list, $"The certificate's list of {kind}");
        while (!reader.End)
        {
            RequireRoom(names, kind, limits);
            names.Add(ReadText(reader.ReadString(), "The name of an option"));
            _ = reader.ReadString();
        }

        return names;
    }

    private static void RequireRoom(List<string> entries, string kind, RemoteLimits limits)
    {
        if (entries.Count >= limits.MaxCertificateEntries)
        {
            throw KeyFileErrors.TooLarge(
                nameof(RemoteLimits.MaxCertificateEntries),
                limits.MaxCertificateEntries,
                $"the certificate has more {kind}"
            );
        }
    }

    // Two texts that are one up to a NUL are one text to a program written in C and two to any other.
    private static string ReadText(ReadOnlySpan<byte> text, string what) =>
        text.Contains((byte)0)
            ? throw KeyFileErrors.Malformed($"{what} of the certificate holds a NUL character.")
            : Encoding.UTF8.GetString(text);

    // Seconds since 1970 in UTC.
    private static DateTimeOffset TimeOf(ulong seconds) =>
        seconds > LastSecond ? DateTimeOffset.MaxValue : DateTimeOffset.FromUnixTimeSeconds((long)seconds);

    private static string TypeOf(SshSignatureAlgorithm algorithm) =>
        SshSignatureAlgorithms.CertificateTypeOf(SshSignatureAlgorithms.KeyTypeOf(algorithm));

    // The first line that is neither blank nor a comment, without the white space around it.
    private static ReadOnlySpan<char> FirstLineOf(ReadOnlySpan<char> text)
    {
        foreach (Range range in text.Split('\n'))
        {
            ReadOnlySpan<char> line = text[range].Trim(" \t\r");
            if (!line.IsEmpty && line[0] != '#')
            {
                return line;
            }
        }

        return [];
    }

    // What the authority's signature holds with, or null where this module cannot check it. Every other signature that does not
    // hold makes the certificate worthless, and one that names an algorithm the authority's key does not make is one of those:
    // else a forger would only have to name an unknown one to be passed on as unverified.
    private SshSignatureAlgorithm? VerifyAuthority()
    {
        ReadOnlySpan<byte> signature = _blob.AsSpan(_signedLength + sizeof(uint));
        if (!Authority.IsSupported || IsMadeWithWhatIsNotChecked(signature))
        {
            return null;
        }

        foreach (SshSignatureAlgorithm algorithm in Authority.SignatureAlgorithms)
        {
            if (
                SshSignatureAlgorithms.ForCertificates.Contains(algorithm)
                && Authority.Verify(algorithm, _blob.AsSpan(0, _signedLength), signature)
            )
            {
                return algorithm;
            }
        }

        throw KeyFileErrors.Malformed("The signature of the certificate is not one of its authority.");
    }

    // RSA with SHA-1, which authorities made before OpenSSH 8.2, and what a security key signs through a browser.
    private bool IsMadeWithWhatIsNotChecked(ReadOnlySpan<byte> signature)
    {
        string? name = Authority.KeyType switch
        {
            "ssh-rsa" => "ssh-rsa",
            "sk-ecdsa-sha2-nistp256@openssh.com" => "webauthn-sk-ecdsa-sha2-nistp256@openssh.com",
            _ => null,
        };
        if (name is null)
        {
            return false;
        }

        try
        {
            return Ascii.Equals(new WireReader(signature, "The signature").ReadString(), name);
        }
        catch (RemoteProtocolException)
        {
            return false;
        }
    }
}
