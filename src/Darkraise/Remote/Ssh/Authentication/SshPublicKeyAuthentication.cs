using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Remote.Ssh.Authentication;

/// <summary>
/// Logs in with private keys (RFC 4252 section 7), offered one after another in their order, each behind the certificates
/// over it.
/// </summary>
/// <remarks>
/// <para>
/// A key is offered by its public half, and signs only when the server says that it would take the key. Each key that is
/// refused counts as a failed attempt at the server, and OpenSSH closes the connection after a few of them: name few keys, the
/// right one first.
/// </para>
/// <para>
/// A certificate is offered by itself and signed for with the key it certifies. When the server refuses it, the key itself
/// has its turn. A certificate that is damaged, a host's, or over another key is passed over. Whether it is valid now, for
/// this user and from this address, is for the server to say.
/// </para>
/// <para>
/// The algorithms come from <see cref="SshAlgorithms.UserKeys"/>, and for certificates from
/// <see cref="SshAlgorithms.UserCertificates"/>. A key or certificate that has none there, or whose RSA key is below
/// <see cref="SshAlgorithms.MinimumRsaKeySize"/>, is passed over.
/// </para>
/// </remarks>
[Experimental("DRREMOTE001")]
public sealed class SshPublicKeyAuthentication : SshAuthenticationMethod
{
    private readonly SshPrivateKey[] _keys = [];
    private readonly string[] _files = [];
    private readonly Func<SshPassphraseRequest, CancellationToken, ValueTask<RemoteSecret?>>? _passphrase;

    /// <summary>Logs in with keys that are loaded. Each brings its <see cref="SshPrivateKey.Certificates"/> along.</summary>
    /// <param name="keys">
    /// The keys. They stay the caller's, who keeps them until the connect has ended, or with an
    /// <see cref="SshReconnectingConnection"/> until its <see cref="SshReconnectingConnection.Closed"/> has. The list is copied.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="keys"/> or one of the keys is null.</exception>
    public SshPublicKeyAuthentication(params IReadOnlyList<SshPrivateKey> keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        _keys = [.. keys];
        foreach (SshPrivateKey key in _keys)
        {
            ArgumentNullException.ThrowIfNull(key, nameof(keys));
        }
    }

    /// <summary>Logs in with key files, each of which is read when its turn comes.</summary>
    /// <remarks>
    /// <para>
    /// The public half comes from the file itself, or else from the file beside it whose name ends in <c>.pub</c>. So the
    /// passphrase is asked for only when the server would take the key; a file whose public half cannot be had is opened before
    /// it is offered. It is asked for once, however many certificates are offered with the key. A file that is missing, holds no
    /// key or does not open is passed over. So is the file of a security key, whose private half is in the device: such a key is
    /// used through an agent, with <see cref="SshAgentAuthentication"/>.
    /// </para>
    /// <para>
    /// Where only the certificate beside a file shows which key that is, the certificate and its key are offered first. When the
    /// server takes neither, the file is opened after all, because the certificate may be left over from an older key.
    /// </para>
    /// </remarks>
    /// <param name="keyFiles">
    /// The paths, as the file system takes them: <c>~</c> has no meaning. A relative one starts in the directory that is the
    /// current one now, and stays the same file when that changes before a reconnect. The list is copied.
    /// </param>
    /// <param name="passphrase">
    /// Gives the passphrase of an encrypted file, as <see cref="SshPrivateKey.LoadAsync"/> asks for it, or null to pass the
    /// file over. Without the callback every encrypted file is passed over. The secret it returns becomes the module's, which
    /// disposes of it. It runs on the flow of the connect, on whatever thread that is, and
    /// <see cref="SshAuthenticationMethod"/> says what else holds for a callback.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="keyFiles"/> or one of the paths is null.</exception>
    /// <exception cref="ArgumentException">One of the paths is empty or holds the character U+0000.</exception>
    public SshPublicKeyAuthentication(
        IReadOnlyList<string> keyFiles,
        Func<SshPassphraseRequest, CancellationToken, ValueTask<RemoteSecret?>>? passphrase = null
    )
    {
        ArgumentNullException.ThrowIfNull(keyFiles);
        _files = [.. keyFiles];
        for (int i = 0; i < _files.Length; i++)
        {
            ArgumentException.ThrowIfNullOrEmpty(_files[i], nameof(keyFiles));
            _files[i] = Path.GetFullPath(_files[i]);
        }

        _passphrase = passphrase;
    }

    /// <inheritdoc/>
    public override string Name => "publickey";

    /// <summary>
    /// Certificates for the keys, whether these are loaded or still in their files. Each is offered in front of the key that it
    /// certifies, behind those that the key brings itself, and one over none of the keys is passed over. The list is copied.
    /// </summary>
    /// <remarks>
    /// Null, the default, takes for a key file the certificate that <c>ssh-keygen</c> puts beside it, in the file whose name
    /// ends in <c>-cert.pub</c>. With a list, an empty one too, no such file is used.
    /// </remarks>
    /// <exception cref="ArgumentNullException">One of the certificates is null.</exception>
    /// <exception cref="ArgumentException">One of the certificates is a host's.</exception>
    public IReadOnlyList<SshCertificate>? Certificates
    {
        get;
        init => field = value is null ? null : SshAuthenticatorOffer.Copy(value, nameof(Certificates));
    }

    // Reads the certificates of the host once in a login, at the method's first turn, and they take the place of Certificates for
    // key files. Null: that list is fixed. It throws for no file that is of no use.
    internal Func<CancellationToken, Task<SshLoginFiles>>? ReadFiles { get; init; }

    internal override SshAuthenticatorMethod Begin(SshAuthenticatorWalk walk) =>
        _files.Length > 0
            ? new SshAuthenticatorKeyFiles(walk, Name, _files, _passphrase, Certificates, ReadFiles)
            : new SshAuthenticatorKeyList(walk, Name, _keys, Certificates ?? []);
}
