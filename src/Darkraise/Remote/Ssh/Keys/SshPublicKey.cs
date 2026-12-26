using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;

namespace Darkraise.Remote.Ssh.Keys;

/// <summary>
/// A public key: that of a host, or the public half of a user's. It does not change and may be used from any thread. Two keys
/// are equal when their blobs are.
/// </summary>
/// <remarks>
/// A key of a type this module does not know is kept as it came, so that it can be listed, compared and stored, with
/// <see cref="IsSupported"/> false. A key of a type it does know has one encoding and no other: equal keys have equal blobs,
/// equal fingerprints and one <c>known_hosts</c> entry.
/// </remarks>
[Experimental("DRREMOTE001")]
public sealed class SshPublicKey : IEquatable<SshPublicKey>
{
    private const int MaxKeyTypeLength = 64;

    private readonly byte[] _blob;

    // Null for a type the module does not know.
    private readonly SshPublicKeyMaterial? _material;

    private SshPublicKey(
        string keyType,
        byte[] blob,
        IReadOnlyList<SshSignatureAlgorithm> signatureAlgorithms,
        SshPublicKeyMaterial? material
    )
    {
        KeyType = keyType;
        _blob = blob;
        SignatureAlgorithms = signatureAlgorithms;
        _material = material;
    }

    /// <summary>
    /// The type of the key, such as <c>ssh-ed25519</c> or, for every RSA key, <c>ssh-rsa</c>. It is the name inside the blob, 1
    /// to 64 printable US-ASCII characters without a space or a comma, and so can be shown and stored as it is.
    /// </summary>
    public string KeyType { get; }

    /// <summary>
    /// The key as it stands in SSH messages and, in base64, in files: its type and its fields (RFC 4253 section 6.6).
    /// </summary>
    public ReadOnlyMemory<byte> Blob => _blob;

    /// <summary>
    /// The SHA-256 hash of the blob as OpenSSH shows it, such as <c>SHA256:xE7UO+zswxUU/LtHfCeJsMdtm73aULi6AAyFDw0+2BQ</c>. It
    /// is what a person compares to know a key.
    /// </summary>
    public string Fingerprint => "SHA256:" + Convert.ToBase64String(SHA256.HashData(_blob)).TrimEnd('=');

    /// <summary>
    /// The size of the key in bits: 256 for Ed25519, the size of the curve for ECDSA, that of the modulus for RSA, and 0 for a
    /// type this module does not know. A key that lives in a security key is one of the first two, and has 256.
    /// </summary>
    public int KeySize => _material?.KeySize ?? 0;

    /// <summary>Whether this module can check a signature made with the key. False for a type it does not know.</summary>
    public bool IsSupported => _material is not null;

    // Those the key can make, the strongest first; none for a type the module does not know.
    internal IReadOnlyList<SshSignatureAlgorithm> SignatureAlgorithms { get; }

    /// <summary>Whether two keys are equal, as <see cref="Equals(SshPublicKey?)"/> says.</summary>
    /// <param name="left">A key, or null.</param>
    /// <param name="right">A key, or null.</param>
    /// <returns>Whether both are null or their blobs are equal.</returns>
    public static bool operator ==(SshPublicKey? left, SshPublicKey? right) => left is null ? right is null : left.Equals(right);

    /// <summary>Whether two keys differ, as <see cref="Equals(SshPublicKey?)"/> says.</summary>
    /// <param name="left">A key, or null.</param>
    /// <param name="right">A key, or null.</param>
    /// <returns>Whether one alone is null or their blobs differ.</returns>
    public static bool operator !=(SshPublicKey? left, SshPublicKey? right) => !(left == right);

    /// <summary>Reads a key from its blob, which is copied.</summary>
    /// <remarks>
    /// A certificate is taken as a key of a type this module does not know, with <see cref="IsSupported"/> false:
    /// <see cref="SshCertificate"/> reads it, and its <see cref="SshCertificate.Key"/> is the key in it.
    /// </remarks>
    /// <param name="blob">The key as it stands in an SSH message.</param>
    /// <returns>The key.</returns>
    /// <exception cref="SshKeyException">
    /// The bytes are no key (<see cref="SshKeyError.Malformed"/>), or an RSA key of fewer than 1,024 bits
    /// (<see cref="SshKeyError.TooSmall"/>) or of more than 16,384 (<see cref="SshKeyError.TooLarge"/>).
    /// </exception>
    public static SshPublicKey FromBlob(ReadOnlySpan<byte> blob)
    {
        try
        {
            var reader = new WireReader(blob, "The public key");
            string keyType = ReadKeyType(ref reader);
            IReadOnlyList<SshSignatureAlgorithm> algorithms = SshSignatureAlgorithms.OfKeyType(keyType);
            SshPublicKeyMaterial? material = null;
            if (algorithms.Count > 0)
            {
                material = SshPublicKeyMaterial.Read(algorithms[0], ref reader);
                reader.ExpectEnd();
            }

            return new SshPublicKey(keyType, blob.ToArray(), algorithms, material);
        }
        catch (RemoteProtocolException e)
        {
            throw new SshKeyException(e.Message, SshKeyError.Malformed, e);
        }
    }

    /// <summary>Reads a key from a line as a <c>.pub</c> file has it.</summary>
    /// <remarks>
    /// A certificate is taken as a key of a type this module does not know, with <see cref="IsSupported"/> false:
    /// <see cref="SshCertificate"/> reads it, and its <see cref="SshCertificate.Key"/> is the key in it.
    /// </remarks>
    /// <param name="line">
    /// The type, the blob in base64 and, optionally, a comment, with spaces or tabs between them. White space around the line,
    /// its line break included, is ignored, and so is the comment.
    /// </param>
    /// <returns>The key.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="line"/> is null.</exception>
    /// <exception cref="SshKeyException">
    /// The text is not one such line, its type is not the one in the blob, or the blob is refused as <see cref="FromBlob"/>
    /// says.
    /// </exception>
    public static SshPublicKey Parse(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        ReadOnlySpan<char> text = line.AsSpan().Trim(" \t\r\n");
        int typeLength = text.IndexOfAny(' ', '\t');
        if (typeLength < 0 || text.ContainsAny('\r', '\n'))
        {
            throw new SshKeyException("A public key is one line: a type, white space and base64.", SshKeyError.Malformed);
        }

        ReadOnlySpan<char> encoded = text[typeLength..].TrimStart(" \t");
        int encodedLength = encoded.IndexOfAny(' ', '\t');
        if (encodedLength >= 0)
        {
            encoded = encoded[..encodedLength];
        }

        byte[] blob = new byte[encoded.Length / 4 * 3];
        if (!Convert.TryFromBase64Chars(encoded, blob, out int blobLength))
        {
            throw new SshKeyException("The blob of a public key is not valid base64.", SshKeyError.Malformed);
        }

        SshPublicKey key = FromBlob(blob.AsSpan(0, blobLength));
        return text[..typeLength].SequenceEqual(key.KeyType)
            ? key
            : throw new SshKeyException(
                $"The line names another key type than its blob, which holds a key of type {key.KeyType}.",
                SshKeyError.Malformed
            );
    }

    /// <summary>Reads a key from a line as <see cref="Parse"/> does, and says no where that throws.</summary>
    /// <param name="line">The line, as <see cref="Parse"/> takes it.</param>
    /// <param name="key">The key, or null when the line holds none.</param>
    /// <returns>Whether the line holds a key.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="line"/> is null.</exception>
    public static bool TryParse(string line, [NotNullWhen(true)] out SshPublicKey? key)
    {
        try
        {
            key = Parse(line);
            return true;
        }
        catch (SshKeyException)
        {
            key = null;
            return false;
        }
    }

    /// <inheritdoc/>
    public bool Equals([NotNullWhen(true)] SshPublicKey? other) => other is not null && _blob.AsSpan().SequenceEqual(other._blob);

    /// <inheritdoc/>
    public override bool Equals([NotNullWhen(true)] object? obj) => Equals(obj as SshPublicKey);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.AddBytes(_blob);
        return hash.ToHashCode();
    }

    /// <summary>The key as a <c>.pub</c> file has it, without a comment: its type, a space and the blob in base64.</summary>
    /// <returns>The text, which <see cref="Parse"/> reads.</returns>
    public override string ToString() => $"{KeyType} {Convert.ToBase64String(_blob)}";

    // Whether `signature`, a signature blob as it stands in a message, is this key's over `data`, made with `algorithm`.
    // Whatever a peer sends, it answers and does not throw. The name in the blob has to be that of the algorithm asked about,
    // so that a peer does not get away with a weaker one than was agreed on, and nothing may follow the signature. The one
    // exception is the system's: where it lets nobody use RSA with SHA-1, a question about that algorithm ends in the
    // SshKeyException of RsaSha1Signatures, because an answer would blame the peer.
    internal bool Verify(SshSignatureAlgorithm algorithm, ReadOnlySpan<byte> data, ReadOnlySpan<byte> signature)
    {
        if (_material is null || !SignatureAlgorithms.Contains(algorithm))
        {
            return false;
        }

        try
        {
            var reader = new WireReader(signature, "The signature");
            ReadOnlySpan<byte> name = reader.ReadString();
            return Ascii.Equals(name, SshSignatureAlgorithms.NameOf(algorithm))
                && _material.Verify(algorithm, data, reader.ReadBytes(reader.Remaining));
        }
        // The last three are how the platforms say that a number of the key or the signature is impossible: Windows calls a
        // point that is off its curve unsupported.
        catch (Exception e)
            when (e is RemoteProtocolException or CryptographicException or ArgumentException or PlatformNotSupportedException)
        {
            return false;
        }
    }

    // A type is shown to people and written to files whether the module knows it or not, hence its few characters: a comma or a
    // space would end it early in a list or a line.
    private static string ReadKeyType(ref WireReader reader)
    {
        ReadOnlySpan<byte> name = reader.ReadString();
        return
            name.Length is > 0 and <= MaxKeyTypeLength
            && !name.ContainsAnyExceptInRange((byte)0x21, (byte)0x7E)
            && !name.Contains((byte)',')
            ? Encoding.ASCII.GetString(name)
            : throw new SshKeyException(
                "A key type is 1 to 64 printable US-ASCII characters without a space or a comma.",
                SshKeyError.Malformed
            );
    }
}
