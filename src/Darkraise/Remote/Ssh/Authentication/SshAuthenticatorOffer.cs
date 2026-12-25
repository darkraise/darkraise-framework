using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Remote.Ssh.Authentication;

// What a login shows the server of a key: the key itself, or a certificate over it. Both are signed for with the same private
// key, and the server judges each of them by itself.
[Experimental("DRREMOTE001")]
internal sealed class SshAuthenticatorOffer(SshPublicKey key, SshCertificate? certificate = null)
{
    // The certified key when there is a certificate.
    public SshPublicKey Key { get; } = key;

    public SshCertificate? Certificate { get; } = certificate;

    // What goes to the server as the key.
    public ReadOnlyMemory<byte> Blob => Certificate?.Blob ?? Key.Blob;

    // For a sentence. It holds nothing that the author of a certificate has chosen.
    public string Description =>
        Certificate is null ? $"the key {Key.Fingerprint}" : $"the certificate over the key {Key.Fingerprint}";

    // The certificates that an application gives to a method. A host's is a mistake of the program, which shows at once here.
    public static IReadOnlyList<SshCertificate> Copy(IReadOnlyList<SshCertificate> certificates, string name)
    {
        ArgumentNullException.ThrowIfNull(certificates, name);
        SshCertificate[] copy = [.. certificates];
        foreach (SshCertificate certificate in copy)
        {
            ArgumentNullException.ThrowIfNull(certificate, name);
            if (certificate.Role != SshCertificateRole.User)
            {
                throw new ArgumentException("The certificate is a host's, and nobody logs in with it.", name);
            }
        }

        return Array.AsReadOnly(copy);
    }
}
