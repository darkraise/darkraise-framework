using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using Darkraise.Remote.Ssh.Keys.Parsers;

namespace Darkraise.Remote.Ssh.Keys;

/// <summary>
/// A private key to log in with, read from a key file. It signs inside this module, and its private half never leaves it.
/// </summary>
/// <remarks>
/// <para>
/// The files it reads are those of <c>ssh-keygen</c>, encrypted or not: OpenSSH's own format, PKCS#8, and the older PEM forms of
/// RSA and ECDSA keys. The keys are Ed25519, ECDSA over NIST P-256, P-384 and P-521, and RSA of 1,024 to 16,384 bits.
/// </para>
/// <para>
/// Any thread may use a key, and one key serves any number of connections at once. Whoever loaded it disposes of it, which clears
/// the private half; a login that still needs it then ends with an <see cref="ObjectDisposedException"/>.
/// <see cref="PublicKey"/> and <see cref="Comment"/> stay readable.
/// </para>
/// </remarks>
[Experimental("DRREMOTE001")]
public sealed class SshPrivateKey : IDisposable
{
    // What OpenSSH allows itself, its NumberOfPasswordPrompts.
    private const int MaxPassphraseAttempts = 3;

    // Called when the work that a cancelled load has left behind is done, so that a test sees that it ends with the load.
    internal static readonly AsyncLocal<Action?> AbandonedForTests = new();

    // Held by each signature and by Dispose, so that no signature is ever made with a key that is being cleared.
    private readonly Lock _gate = new();
    private readonly SshPrivateKeyMaterial _material;
    private bool _disposed;

    private SshPrivateKey(SshPrivateKeyMaterial material, string comment)
    {
        _material = material;
        Comment = comment;
    }

    /// <summary>The public half.</summary>
    public SshPublicKey PublicKey => _material.PublicKey;

    /// <summary>
    /// The comment in the file, which <c>ssh-keygen</c> fills with the user and the host that made the key, or an empty text when
    /// the file has none: only OpenSSH's own format has one. It is untrusted text: pass it through
    /// <see cref="RemoteText.Escape(string, int, bool)"/> before showing or logging it.
    /// </summary>
    public string Comment { get; }

    /// <summary>Reads a private key from the bytes of a key file.</summary>
    /// <param name="file">The whole file. The caller clears it.</param>
    /// <param name="passphrase">
    /// The passphrase of an encrypted file. It stays the caller's, and a file that is not encrypted does not use it.
    /// </param>
    /// <param name="limits">
    /// The limits to read within, or null for <see cref="RemoteLimits.Default"/>. Those that count here are
    /// <see cref="RemoteLimits.MaxKeyFileLength"/>, <see cref="RemoteLimits.MaxKeyDerivationRounds"/> and
    /// <see cref="RemoteLimits.MaxKeyDerivationIterations"/>.
    /// </param>
    /// <returns>The key, which the caller disposes.</returns>
    /// <exception cref="SshKeyException">
    /// The file holds no key that this module reads, passes a limit, or does not open. Its <see cref="SshKeyException.Reason"/>
    /// says which.
    /// </exception>
    /// <remarks>
    /// Opening an encrypted file is made to be slow. It takes a fraction of a second as a rule, and a quarter of a minute at the
    /// default limits, all of it on the calling thread. <see cref="LoadAsync"/> does it on another one and can be cancelled.
    /// </remarks>
    public static SshPrivateKey Parse(ReadOnlySpan<byte> file, RemoteSecret? passphrase = null, RemoteLimits? limits = null) =>
        Read(file, passphrase, limits ?? RemoteLimits.Default, CancellationToken.None);

    /// <summary>Reads a private key from a file, and asks for its passphrase when it has one.</summary>
    /// <param name="path">The key file.</param>
    /// <param name="passphrase">
    /// Gives the passphrase. It is asked only for an encrypted file, again after a wrong passphrase, and three times in all.
    /// Null, returned or in place of the callback, means that there is none to give. The secret it returns becomes this method's,
    /// which disposes of it. The callback runs on whatever thread the load is on, so an application with a user interface moves
    /// to its own. Whatever it throws comes out of this method unchanged.
    /// </param>
    /// <param name="limits">The limits to read within, as for <see cref="Parse"/>.</param>
    /// <param name="cancellationToken">
    /// Cancels the load. The callback is given it too, and the load waits for what the callback does with it.
    /// </param>
    /// <returns>The key, which the caller disposes.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="path"/> is empty.</exception>
    /// <exception cref="SshKeyException">
    /// As for <see cref="Parse"/>. The reason is <see cref="SshKeyError.WrongPassphrase"/> after three wrong ones, and
    /// <see cref="SshKeyError.PassphraseRequired"/> when an encrypted file got none.
    /// </exception>
    /// <exception cref="IOException">
    /// The file cannot be read. This and the other exceptions of the file system, such as <see cref="FileNotFoundException"/> and
    /// <see cref="UnauthorizedAccessException"/>, come out unchanged.
    /// </exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public static async Task<SshPrivateKey> LoadAsync(
        string path,
        Func<SshPassphraseRequest, CancellationToken, ValueTask<RemoteSecret?>>? passphrase = null,
        RemoteLimits? limits = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        limits ??= RemoteLimits.Default;
        using SecretBuffer file = await ReadFileAsync(path, limits, cancellationToken).ConfigureAwait(false);
        try
        {
            // Without a passphrase first: this loads a file that needs none, and finds whatever else is wrong with one that does,
            // so that nobody is asked for a file that cannot be opened.
            return await ReadOnPoolAsync(file, null, limits, cancellationToken).ConfigureAwait(false);
        }
        catch (SshKeyException e) when (e.Reason == SshKeyError.PassphraseRequired && passphrase is not null)
        {
            return await AskAsync(path, file, passphrase, limits, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Clears the private half, after a signature that is being made. Later calls do nothing.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (!_disposed)
            {
                _disposed = true;
                _material.Dispose();
            }
        }
    }

    // What the file shows of its public half without a passphrase: all of it in OpenSSH's format, encrypted or not, and in the
    // other formats when they are not encrypted. Else null, also for a file that is no key, of which loading it says why.
    internal static SshPublicKey? ReadPublicHalf(ReadOnlySpan<byte> file, RemoteLimits limits) =>
        file.Length > limits.MaxKeyFileLength ? null
        : OpenSshKeyFile.Matches(file) ? OpenSshKeyFile.ReadPublicHalf(file, limits)
        : PemKeyFile.Matches(file) ? PemKeyFile.ReadPublicHalf(file, limits)
        : null;

    // Keys made of the numbers that a file holds, for every reader of files. The spans stay the caller's, who clears them. The
    // numbers are big-endian, with or without leading zeros. Each of these refuses, as malformed, halves that do not belong
    // together; the public half of an Ed25519 key is not asked for, because it is derived from the seed of 32 bytes.
    internal static SshPrivateKey FromEd25519(ReadOnlySpan<byte> seed, string comment) =>
        new(SshPrivateKeyEd25519.Create(seed), comment);

    // An empty point is one the file does not have, and is derived from d.
    internal static SshPrivateKey FromEcdsa(SshCurve curve, ReadOnlySpan<byte> point, ReadOnlySpan<byte> d, string comment) =>
        Proved(SshPrivateKeyEcdsa.Create(curve, point, d), comment);

    // inverseQ is q^-1 mod p.
    internal static SshPrivateKey FromRsa(
        ReadOnlySpan<byte> modulus,
        ReadOnlySpan<byte> exponent,
        ReadOnlySpan<byte> d,
        ReadOnlySpan<byte> p,
        ReadOnlySpan<byte> q,
        ReadOnlySpan<byte> inverseQ,
        string comment
    ) => Proved(SshPrivateKeyRsa.Create(modulus, exponent, d, p, q, inverseQ), comment);

    // A signature blob: the name of the algorithm, which is one that PublicKey can check, and the signature.
    internal byte[] Sign(SshSignatureAlgorithm algorithm, ReadOnlySpan<byte> data)
    {
        if (!PublicKey.SignatureAlgorithms.Contains(algorithm))
        {
            throw new ArgumentException($"A key of type {PublicKey.KeyType} does not sign with {algorithm}.", nameof(algorithm));
        }

        using var blob = new WireBuffer();
        blob.WriteText(SshSignatureAlgorithms.NameOf(algorithm));
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _material.Sign(algorithm, data, blob);
        }

        return blob.Span.ToArray();
    }

    // Not every platform compares the two halves when it takes them, and a key whose halves are strangers would only fail at the
    // server. One signature shows it.
    private static SshPrivateKey Proved(SshPrivateKeyMaterial material, string comment)
    {
        var key = new SshPrivateKey(material, comment);
        bool holds = false;
        Exception? fault = null;
        try
        {
            SshSignatureAlgorithm algorithm = key.PublicKey.SignatureAlgorithms[0];
            ReadOnlySpan<byte> data = key.PublicKey.Blob.Span;
            holds = key.PublicKey.Verify(algorithm, data, key.Sign(algorithm, data));
        }
        catch (Exception e) when (e is CryptographicException or ArgumentException or PlatformNotSupportedException)
        {
            fault = e;
        }

        if (holds)
        {
            return key;
        }

        key.Dispose();
        throw KeyFileErrors.Malformed(
            "The two halves of the key do not belong together, or this system does not take the key.",
            fault
        );
    }

    private static async Task<SshPrivateKey> AskAsync(
        string path,
        SecretBuffer file,
        Func<SshPassphraseRequest, CancellationToken, ValueTask<RemoteSecret?>> passphrase,
        RemoteLimits limits,
        CancellationToken cancellationToken
    )
    {
        for (int attempt = 1; ; attempt++)
        {
            var request = new SshPassphraseRequest(path, attempt);
            using RemoteSecret? secret = await passphrase(request, cancellationToken).ConfigureAwait(false);
            if (secret is null)
            {
                throw KeyFileErrors.PassphraseRequired();
            }

            try
            {
                return await ReadOnPoolAsync(file, secret, limits, cancellationToken).ConfigureAwait(false);
            }
            catch (SshKeyException e) when (e.Reason == SshKeyError.WrongPassphrase && attempt < MaxPassphraseAttempts)
            {
                // The number of the next question tells the callback that this passphrase was wrong.
            }
        }
    }

    private static SshPrivateKey Read(
        ReadOnlySpan<byte> file,
        RemoteSecret? passphrase,
        RemoteLimits limits,
        CancellationToken cancellationToken
    )
    {
        if (file.Length > limits.MaxKeyFileLength)
        {
            throw FileTooLong(limits);
        }

        try
        {
            return OpenSshKeyFile.Matches(file) ? OpenSshKeyFile.Read(file, passphrase, limits, cancellationToken)
                : PemKeyFile.Matches(file) ? PemKeyFile.Read(file, passphrase, limits, cancellationToken)
                : throw KeyFileErrors.Malformed("The file holds no private key: there is no PEM block in it.");
        }
        catch (Exception e) when (e is CryptographicException or PlatformNotSupportedException)
        {
            // MD5 on a system that is held to FIPS 140, for one.
            throw new SshKeyException("This system lacks an algorithm that the key file needs.", SshKeyError.Unsupported, e);
        }
    }

    // Deriving a key takes long on purpose, and proving a large RSA key takes a while too. A cancelled token ends the wait at
    // once. bcrypt stops with it, but the platform's PBKDF2 has no way to: it runs to its end by itself, some seconds at the
    // default limit, and then clears what it had. It may find the file and the passphrase cleared by then, which only spoils a
    // result that nobody waits for.
    private static async Task<SshPrivateKey> ReadOnPoolAsync(
        SecretBuffer file,
        RemoteSecret? passphrase,
        RemoteLimits limits,
        CancellationToken cancellationToken
    )
    {
        Task<SshPrivateKey> reading = Task.Run(() => Read(file.Span, passphrase, limits, cancellationToken), cancellationToken);
        try
        {
            return await reading.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            _ = DiscardAsync(reading);
            throw;
        }
    }

    // Disposes of a key that comes after all, and observes whatever comes instead of one.
    private static async Task DiscardAsync(Task<SshPrivateKey> reading)
    {
        try
        {
            (await reading.ConfigureAwait(false)).Dispose();
        }
        catch
        {
            // The caller was told that the load is cancelled.
        }

        AbandonedForTests.Value?.Invoke();
    }

    // Reads one byte more than the limit at most, so that a device or a pipe, which has no length to look at, comes to an end
    // too. The stream has no buffer of its own, which would keep a copy of the key.
    private static async Task<SecretBuffer> ReadFileAsync(string path, RemoteLimits limits, CancellationToken cancellationToken)
    {
        int limit = limits.MaxKeyFileLength;
        var stream = new FileStream(
            path,
            new FileStreamOptions { BufferSize = 0, Options = FileOptions.Asynchronous | FileOptions.SequentialScan }
        );
        await using (stream.ConfigureAwait(false))
        {
            long expected = stream.CanSeek ? stream.Length : 0;
            if (expected > limit)
            {
                throw FileTooLong(limits);
            }

            var content = new SecretBuffer((int)expected + 1);
            try
            {
                int filled = 0;
                while (true)
                {
                    int read = await stream.ReadAsync(content.Memory[filled..], cancellationToken).ConfigureAwait(false);
                    if (read == 0)
                    {
                        content.Shorten(filled);
                        return content;
                    }

                    filled += read;
                    if (filled > limit)
                    {
                        throw FileTooLong(limits);
                    }

                    if (filled == content.Length)
                    {
                        var larger = new SecretBuffer((int)Math.Min(2L * filled, limit + 1L));
                        content.Span.CopyTo(larger.Span);
                        content.Dispose();
                        content = larger;
                    }
                }
            }
            catch
            {
                content.Dispose();
                throw;
            }
        }
    }

    private static SshKeyException FileTooLong(RemoteLimits limits) =>
        KeyFileErrors.TooLarge(nameof(RemoteLimits.MaxKeyFileLength), limits.MaxKeyFileLength, "the key file is longer");
}
