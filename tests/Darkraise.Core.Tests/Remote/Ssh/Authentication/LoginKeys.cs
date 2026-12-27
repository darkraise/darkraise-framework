using System.Text;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Ssh.Keys;

namespace Darkraise.Tests.Remote.Ssh.Authentication;

// The keys of the login tests, by names that a test can write down. All tests share them, and none disposes of one.
internal static class LoginKeys
{
    // Keys of a device that is played in memory. They stand here because the names below are made of them.
    public static readonly SshPrivateKey SkEd25519 = SoftwareSecurityKey.Create(SshSignatureAlgorithm.SecurityKeyEd25519);
    public static readonly SshPrivateKey SkP256 = SoftwareSecurityKey.Create(SshSignatureAlgorithm.SecurityKeyEcdsaNistP256);

    private static readonly Dictionary<string, SshPublicKey> Names = new()
    {
        ["ed25519"] = Ed25519.PublicKey,
        ["other"] = Other.PublicKey,
        ["p256"] = P256.PublicKey,
        ["rsa"] = Rsa.PublicKey,
        ["rsa1024"] = SmallRsa.PublicKey,
        ["file"] = SshPublicKey.Parse(OpenSshKeyFileTests.Ed25519Public),
        ["file-p256"] = SshPublicKey.Parse(OpenSshKeyFileTests.P256Public),
        ["sk-ed25519"] = SkEd25519.PublicKey,
        ["sk-p256"] = SkP256.PublicKey,
    };

    public static SshPrivateKey Ed25519 => PeerKeys.Ed25519User;

    public static SshPrivateKey Other => PeerKeys.OtherEd25519Host;

    public static SshPrivateKey P256 => PeerKeys.EcdsaP256Host;

    // Of 2,048 bits, the least that the default policy takes.
    public static SshPrivateKey Rsa => PeerKeys.RsaUser;

    public static SshPrivateKey SmallRsa => PeerKeys.Rsa1024Host;

    // The key's name here, or its type for a key that has none. A certificate is named by its key, with "-cert" behind it.
    public static string NameOf(ReadOnlySpan<byte> blob)
    {
        SshPublicKey key = SshPublicKey.FromBlob(blob);
        if (SshCertificate.KeyTypes.Contains(key.KeyType))
        {
            return $"{NameOf(SshCertificate.FromBlob(blob).Key.Blob.Span)}-cert";
        }

        return Names.FirstOrDefault(named => named.Value.Equals(key)).Key ?? key.KeyType;
    }

    public static string? NameOf(string? fingerprint) =>
        fingerprint is null ? null : Names.First(named => named.Value.Fingerprint == fingerprint).Key;

    // A key of a test alone, which it may dispose.
    public static SshPrivateKey NewEd25519() => SshPrivateKey.Parse(Encoding.ASCII.GetBytes(OpenSshKeyFileTests.Ed25519));
}
