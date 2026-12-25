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
/// RSA and ECDSA keys, and those of PuTTYgen, <c>.ppk</c> of the versions 2 and 3. The keys are Ed25519, ECDSA over NIST P-256,
/// P-384 and P-521, and RSA of 1,024 to 16,384 bits. The file of a security key holds no key to sign with: log in with the agent
/// that has it, through an <c>SshAgentAuthentication</c>.
/// </para>
/// <para>
/// Any thread may use a key, and one key serves any number of connections at once. Whoever loaded it disposes of it, which clears
/// the private half; a login that still needs it then ends with an <see cref="ObjectDisposedException"/>.
/// Everything else that it says of itself stays readable.
/// </para>
/// </remarks>
[Experimental("DRREMOTE001")]
public sealed class SshPrivateKey : IDisposable
{
    // What OpenSSH allows itself, its NumberOfPasswordPrompts.
    private const int MaxPassphraseAttempts = 3;

    // What ssh-keygen puts behind the name of a key file for the certificate over its key.
    private const string CertificateSuffix = "-cert.pub";

    // Gets the work that a cancelled load has left behind when it has ended, so that a test sees how it did.
    internal static readonly AsyncLocal<Action<Task>?> AbandonedForTests = new();

    // Runs before a file is opened, with its path and on the thread that opens it, so that a test has one that does not open.
    internal static readonly AsyncLocal<Action<string>?> OpeningForTests = new();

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
    /// the file has none: only OpenSSH's own format and PuTTY's have one. It is untrusted text: pass it through
    /// <see cref="RemoteText.Escape(string, int, bool)"/> before showing or logging it.
    /// </summary>
    public string Comment { get; }

    /// <summary>
    /// The certificates over this key that came with its file, which a login offers before the key itself: the one that a PuTTY
    /// file stores and, for a key that <see cref="LoadAsync"/> has loaded, the one in the file beside it. A certificate from
    /// anywhere else goes to the <c>Certificates</c> of the method that logs in.
    /// </summary>
    /// <remarks>
    /// Each of them is a user's and over this very key. Whether it is valid now is not looked at: the server judges that.
    /// </remarks>
    public IReadOnlyList<SshCertificate> Certificates { get; private set; } = [];

    /// <summary>
    /// Why a certificate that came with the file is not among <see cref="Certificates"/>, or null when there is none that is
    /// missing there. The key is as good as without it. It is what the file system threw, or an <see cref="SshKeyException"/>:
    /// the file beside the key holds no certificate, one of a host, or one over another key.
    /// </summary>
    public Exception? CertificateFailure { get; private set; }

    /// <summary>Reads a private key from the bytes of a key file.</summary>
    /// <param name="file">The whole file. The caller clears it.</param>
    /// <param name="passphrase">
    /// The passphrase of an encrypted file. It stays the caller's, and a file that is not encrypted does not use it.
    /// </param>
    /// <param name="limits">
    /// The limits to read within, or null for <see cref="RemoteLimits.Default"/>. Those that count here are
    /// <see cref="RemoteLimits.MaxKeyFileLength"/>, <see cref="RemoteLimits.MaxCertificateEntries"/> and, one or the other way
    /// of making a key from a passphrase, <see cref="RemoteLimits.MaxKeyDerivationRounds"/>,
    /// <see cref="RemoteLimits.MaxKeyDerivationIterations"/>, <see cref="RemoteLimits.MaxKeyDerivationMemory"/>,
    /// <see cref="RemoteLimits.MaxKeyDerivationWork"/> and <see cref="RemoteLimits.MaxKeyDerivationParallelism"/>.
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

    /// <summary>
    /// Reads a private key from a file, and asks for its passphrase when it has one. The certificate that <c>ssh-keygen</c> has
    /// put beside it, in the file of the same name with <c>-cert.pub</c> behind it, comes with it when there is one.
    /// </summary>
    /// <remarks>
    /// Whatever is wrong with the certificate, the key loads without it, and <see cref="CertificateFailure"/> says why.
    /// </remarks>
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
        SshPrivateKey key = await LoadKeyAsync(path, passphrase, limits, cancellationToken).ConfigureAwait(false);
        try
        {
            (SshCertificate? certificate, Exception? failure) = await SshCertificate
                .ReadFileAsync(path + CertificateSuffix, limits, cancellationToken)
                .ConfigureAwait(false);
            key.Take(certificate, failure);
            return key;
        }
        catch
        {
            key.Dispose();
            throw;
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

    // What the file shows of its public half without a passphrase: all of it in OpenSSH's format and in PuTTY's, encrypted or
    // not, and in the other formats when they are not encrypted. Else null, also for a file that is no key, of which loading it
    // says why.
    internal static SshPublicKey? ReadPublicHalf(ReadOnlySpan<byte> file, RemoteLimits limits) =>
        file.Length > limits.MaxKeyFileLength ? null
        : PuttyKeyFile.Matches(file) ? PuttyKeyFile.ReadPublicHalf(file, limits)
        : OpenSshKeyFile.Matches(file) ? OpenSshKeyFile.ReadPublicHalf(file, limits)
        : PemKeyFile.Matches(file) ? PemKeyFile.ReadPublicHalf(file, limits)
        : null;

    // The certificate that a PuTTY file stores in the place of its public half. It stands in the clear, so a login can offer it
    // before anybody is asked for the passphrase. It may be a host's. Null for a file without one, or whose one does not load.
    internal static SshCertificate? ReadCertificate(ReadOnlySpan<byte> file, RemoteLimits limits) =>
        file.Length <= limits.MaxKeyFileLength && PuttyKeyFile.Matches(file) ? PuttyKeyFile.ReadCertificate(file, limits) : null;

    // Reads a file into memory that is cleared, because it may hold a private key in the clear. The system opens a pipe that
    // nobody writes to, or a file on a server that is gone, for as long as it likes, and no token interrupts it. That happens on
    // a thread of the pool, so that a cancelled token ends the wait all the same.
    internal static Task<SecretBuffer> ReadFileAsync(string path, RemoteLimits limits, CancellationToken cancellationToken) =>
        WaitAsync(Task.Run(() => OpenAndReadAsync(path, limits, cancellationToken), cancellationToken), cancellationToken);

    // A key that signs in a way of its own, for a test's security key without a device. Nothing proves that its halves belong
    // together.
    internal static SshPrivateKey FromMaterial(SshPrivateKeyMaterial material, string comment) => new(material, comment);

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

    // One byte more than the limit is read at most, so that a device or a pipe, which has no length to look at, comes to an end
    // too. The stream has no buffer of its own, which would keep a copy of the key.
    private static async Task<SecretBuffer> OpenAndReadAsync(
        string path,
        RemoteLimits limits,
        CancellationToken cancellationToken
    )
    {
        OpeningForTests.Value?.Invoke(path);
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

    private static async Task<SshPrivateKey> LoadKeyAsync(
        string path,
        Func<SshPassphraseRequest, CancellationToken, ValueTask<RemoteSecret?>>? passphrase,
        RemoteLimits limits,
        CancellationToken cancellationToken
    )
    {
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
            return PuttyKeyFile.Matches(file) ? ReadPutty(file, passphrase, limits, cancellationToken)
                : OpenSshKeyFile.Matches(file) ? OpenSshKeyFile.Read(file, passphrase, limits, cancellationToken)
                : PemKeyFile.Matches(file) ? PemKeyFile.Read(file, passphrase, limits, cancellationToken)
                : throw KeyFileErrors.Malformed("The file holds no private key: it is no PuTTY file and has no PEM block in it.");
        }
        catch (Exception e) when (e is CryptographicException or PlatformNotSupportedException)
        {
            // MD5 on a system that is held to FIPS 140, for one.
            throw new SshKeyException("This system lacks an algorithm that the key file needs.", SshKeyError.Unsupported, e);
        }
    }

    // The reader gives the key alone, and a certificate that the file stores is put to it here, where every other one is.
    private static SshPrivateKey ReadPutty(
        ReadOnlySpan<byte> file,
        RemoteSecret? passphrase,
        RemoteLimits limits,
        CancellationToken cancellationToken
    )
    {
        SshPrivateKey key = PuttyKeyFile.Read(file, passphrase, limits, cancellationToken);
        key.Take(PuttyKeyFile.ReadCertificate(file, limits), failure: null);
        return key;
    }

    // Deriving a key takes long on purpose, and proving a large RSA key takes a while too. A cancelled token ends the wait at
    // once. bcrypt and Argon2 stop with it, but the platform's PBKDF2 has no way to: it runs to its end by itself, some seconds
    // at the default limit, and then clears what it had. It may find the file and the passphrase cleared by then, which only
    // spoils a result that nobody waits for.
    private static Task<SshPrivateKey> ReadOnPoolAsync(
        SecretBuffer file,
        RemoteSecret? passphrase,
        RemoteLimits limits,
        CancellationToken cancellationToken
    ) => WaitAsync(Task.Run(() => Read(file.Span, passphrase, limits, cancellationToken), cancellationToken), cancellationToken);

    // Waits for work that a cancelled token may not stop, but not once it is cancelled.
    private static async Task<T> WaitAsync<T>(Task<T> reading, CancellationToken cancellationToken)
        where T : IDisposable
    {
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

    // Disposes of a key or of a file that comes after all, and observes whatever comes instead of one.
    private static async Task DiscardAsync<T>(Task<T> reading)
        where T : IDisposable
    {
        try
        {
            (await reading.ConfigureAwait(false)).Dispose();
        }
        catch
        {
            // The caller was told that the load is cancelled.
        }

        AbandonedForTests.Value?.Invoke(reading);
    }

    private static SshKeyException FileTooLong(RemoteLimits limits) =>
        KeyFileErrors.TooLarge(nameof(RemoteLimits.MaxKeyFileLength), limits.MaxKeyFileLength, "the key file is longer");

    // Puts a certificate that came with the key's file to the key, or keeps why it is not there: the first reason, when several
    // are not. Only while the key is loaded, before anybody has it.
    private void Take(SshCertificate? certificate, Exception? failure)
    {
        if (certificate is not null)
        {
            failure =
                certificate.Role != SshCertificateRole.User
                    ? KeyFileErrors.Malformed(
                        "The certificate that came with the key file is a host's, and nobody logs in with it."
                    )
                : certificate.Key != PublicKey
                    ? KeyFileErrors.Malformed("The certificate that came with the key file is over another key.")
                : null;
            if (failure is null)
            {
                Certificates = [.. Certificates, certificate];
            }
        }

        CertificateFailure ??= failure;
    }
}
