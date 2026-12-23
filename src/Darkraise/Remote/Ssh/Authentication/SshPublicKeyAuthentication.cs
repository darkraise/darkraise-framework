using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Remote.Ssh.Authentication;

/// <summary>Logs in with private keys (RFC 4252 section 7), offered one after another in their order.</summary>
/// <remarks>
/// <para>
/// A key is offered by its public half, and signs only when the server says that it would take the key. Each key that is
/// refused counts as a failed attempt at the server, and OpenSSH closes the connection after a few of them: name few keys, the
/// right one first.
/// </para>
/// <para>
/// The algorithms come from <see cref="SshAlgorithms.UserKeys"/>. A key that has none there, or an RSA key below
/// <see cref="SshAlgorithms.MinimumRsaKeySize"/>, is passed over.
/// </para>
/// </remarks>
[Experimental("DRREMOTE001")]
public sealed class SshPublicKeyAuthentication : SshAuthenticationMethod
{
    private readonly SshPrivateKey[] _keys = [];
    private readonly string[] _files = [];
    private readonly Func<SshPassphraseRequest, CancellationToken, ValueTask<RemoteSecret?>>? _passphrase;

    /// <summary>Logs in with keys that are loaded.</summary>
    /// <param name="keys">
    /// The keys. They stay the caller's, who keeps them until the connect has ended. The list is copied.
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
    /// The public half comes from the file itself, or else from the file beside it whose name ends in <c>.pub</c>. So the
    /// passphrase is asked for only when the server would take the key; a file whose public half cannot be had is opened before
    /// it is offered. A file that is missing, holds no key or does not open is passed over.
    /// </remarks>
    /// <param name="keyFiles">
    /// The paths, as the file system takes them: <c>~</c> has no meaning. The list is copied.
    /// </param>
    /// <param name="passphrase">
    /// Gives the passphrase of an encrypted file, as <see cref="SshPrivateKey.LoadAsync"/> asks for it, or null to pass the
    /// file over. Without the callback every encrypted file is passed over. The secret it returns becomes the module's, which
    /// disposes of it. It runs on the flow of the connect, on whatever thread that is, and
    /// <see cref="SshAuthenticationMethod"/> says what else holds for a callback.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="keyFiles"/> or one of the paths is null.</exception>
    /// <exception cref="ArgumentException">One of the paths is empty.</exception>
    public SshPublicKeyAuthentication(
        IReadOnlyList<string> keyFiles,
        Func<SshPassphraseRequest, CancellationToken, ValueTask<RemoteSecret?>>? passphrase = null
    )
    {
        ArgumentNullException.ThrowIfNull(keyFiles);
        _files = [.. keyFiles];
        foreach (string file in _files)
        {
            ArgumentException.ThrowIfNullOrEmpty(file, nameof(keyFiles));
        }

        _passphrase = passphrase;
    }

    /// <inheritdoc/>
    public override string Name => "publickey";

    internal override SshAuthenticatorMethod Begin(SshAuthenticatorWalk walk) =>
        _files.Length > 0
            ? new SshAuthenticatorKeyFiles(walk, Name, _files, _passphrase)
            : new SshAuthenticatorKeyList(walk, Name, _keys);
}
