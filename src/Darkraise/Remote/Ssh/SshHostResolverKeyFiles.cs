using System.Diagnostics.CodeAnalysis;
using System.Security;
using System.Text;
using Darkraise.Logging;
using Darkraise.Remote.Ssh.Configuration;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Keys.Parsers;

namespace Darkraise.Remote.Ssh;

// The files of a host to log in with. The login opens those that may hold a private key when their turn comes. The public halves
// and the certificates are read here, because they pick the keys of the agent that are offered first, and a certificate goes
// with a key of the agent before anybody is asked for a passphrase. That is done as the host is resolved, and again at each login.
// AreCertificatesNamed says that the lines have a CertificateFile, be it `none`, and that nobody looks for a certificate beside a
// key file then.
[Experimental("DRREMOTE001")]
internal sealed record SshHostResolverKeyFiles(
    IReadOnlyList<string> Paths,
    IReadOnlyList<SshPublicKey> PublicHalves,
    IReadOnlyList<SshCertificate> Certificates,
    bool AreCertificatesNamed
)
{
    private const string CertificateOption = "CertificateFile";

    private static readonly string[] DefaultNames = ["id_rsa", "id_ecdsa", "id_ecdsa_sk", "id_ed25519", "id_ed25519_sk"];

    // `report` hears of each line whose file is of no use.
    public static async Task<SshHostResolverKeyFiles> ReadAsync(
        SshHostResolverLines lines,
        Action<SshDirective, string> report,
        ISimpleLogger? logger,
        CancellationToken cancellationToken
    )
    {
        List<string> paths = [];
        List<SshPublicKey> publicHalves = [];
        List<SshCertificate> certificates = await ReadNamedCertificatesAsync(lines, report, cancellationToken)
            .ConfigureAwait(false);

        // Whoever names a certificate does not mean the others.
        bool areNamed = lines.Find(CertificateOption) is not null || lines.IsMissing(CertificateOption);
        foreach ((string path, SshDirective? directive) in ListFiles(lines))
        {
            cancellationToken.ThrowIfCancellationRequested();
            (SshPublicKey? publicHalf, bool mayBePrivate) = await LookAtAsync(lines, path, cancellationToken)
                .ConfigureAwait(false);
            SshCertificate? certificate = areNamed
                ? null
                : await ReadCertificateBesideAsync(lines, path, publicHalf, logger, cancellationToken).ConfigureAwait(false);
            if (certificate is not null)
            {
                certificates.Add(certificate);
                publicHalf ??= certificate.Key;
            }

            // The file of a security key has nothing to sign with, and the login says what to do instead when no agent has the key.
            if (mayBePrivate)
            {
                paths.Add(path);
            }

            if (publicHalf is not null)
            {
                publicHalves.Add(publicHalf);
            }
            else if (!mayBePrivate && directive is not null)
            {
                report(directive, "There is no such file.");
            }
        }

        // The agent may hold the key of a certificate that no key file goes with.
        publicHalves.AddRange(certificates.Select(static certificate => certificate.Key));
        return new SshHostResolverKeyFiles(paths, [.. publicHalves.Distinct()], certificates, areNamed);
    }

    // The files that an IdentityFile names, or those that OpenSSH looks for when the files have no such line.
    private static IEnumerable<(string Path, SshDirective? Directive)> ListFiles(SshHostResolverLines lines)
    {
        SshDirective[] named = [.. lines.FindAll("IdentityFile")];
        if (named.Length > 0 || lines.IsMissing("IdentityFile"))
        {
            return named.Where(static one => !ConfigurationCheck.IsNone(one.Arguments[0])).Select(ToFile);
        }

        return lines.Machine.UserDirectory is { } directory
            ? DefaultNames.Select(name => (lines.Machine.Join(directory, name), (SshDirective?)null))
            : [];

        static (string Path, SshDirective? Directive) ToFile(SshDirective directive) => (directive.Arguments[0], directive);
    }

    private static bool IsOfSecurityKey(SshPublicKey? key) =>
        key is not null && key.KeyType.StartsWith("sk-", StringComparison.Ordinal);

    // The certificates that a CertificateFile names. Whether one is valid now is the server's to judge.
    private static async Task<List<SshCertificate>> ReadNamedCertificatesAsync(
        SshHostResolverLines lines,
        Action<SshDirective, string> report,
        CancellationToken cancellationToken
    )
    {
        List<SshCertificate> certificates = [];
        foreach (SshDirective directive in lines.FindAll(CertificateOption))
        {
            string path = directive.Arguments[0];
            if (ConfigurationCheck.IsNone(path))
            {
                continue;
            }

            cancellationToken.ThrowIfCancellationRequested();
            (SshCertificate? certificate, string? fault) = await ReadCertificateAsync(lines, path, cancellationToken)
                .ConfigureAwait(false);
            if (certificate is not null)
            {
                certificates.Add(certificate);
            }
            else
            {
                report(directive, fault ?? "There is no such file.");
            }
        }

        return certificates;
    }

    // The certificate that ssh-keygen has put beside a key file, null without one. One that is of no use is no loss to the key.
    private static async Task<SshCertificate?> ReadCertificateBesideAsync(
        SshHostResolverLines lines,
        string keyPath,
        SshPublicKey? publicHalf,
        ISimpleLogger? logger,
        CancellationToken cancellationToken
    )
    {
        string path = $"{keyPath}-cert.pub";
        (SshCertificate? certificate, string? fault) = await ReadCertificateAsync(lines, path, cancellationToken)
            .ConfigureAwait(false);
        if (certificate is not null && publicHalf is not null && !publicHalf.Equals(certificate.Key))
        {
            certificate = null;
            fault = "It certifies another key.";
        }

        if (fault is not null)
        {
            RemoteDiagnostics.Log(
                logger,
                LogLevel.Debug,
                $"The certificate file {ConfigurationText.Show(path)} is passed over. {fault}"
            );
        }

        return certificate;
    }

    // The certificate of a user in a file, or what is wrong with it. Both are null when there is no such file.
    private static async Task<(SshCertificate? Certificate, string? Fault)> ReadCertificateAsync(
        SshHostResolverLines lines,
        string path,
        CancellationToken cancellationToken
    )
    {
        try
        {
            using SecretBuffer? file = await ReadAsync(lines, path, cancellationToken).ConfigureAwait(false);
            if (file is null)
            {
                return (null, null);
            }

            SshCertificate certificate = ParseCertificate(file.Span, lines.Limits);
            if (certificate.Role == SshCertificateRole.User)
            {
                return (certificate, null);
            }

            return (null, "It is the certificate of a host.");
        }
        catch (Exception error) when (IsFault(error))
        {
            return (null, error is RemoteException ? error.Message : $"It could not be read ({error.GetType().Name}).");
        }
    }

    // The public half as far as it can be had without a passphrase: from the file, or else from the one beside it whose name
    // ends in `.pub`. A file that cannot be read stays in the login, which says why. The file of a security key always shows its
    // public half, so one beside a file that was read and shows none is left over from another key.
    private static async Task<(SshPublicKey? PublicHalf, bool MayBePrivate)> LookAtAsync(
        SshHostResolverLines lines,
        string path,
        CancellationToken cancellationToken
    )
    {
        bool mayBePrivate = true;
        bool showsNone = false;
        try
        {
            using SecretBuffer? file = await ReadAsync(lines, path, cancellationToken).ConfigureAwait(false);
            if (file is null)
            {
                mayBePrivate = false;
            }
            else if (SshPrivateKey.ReadPublicHalf(file.Span, lines.Limits) is { } publicHalf)
            {
                return (publicHalf, true);
            }
            else if (FindPublicKey(file.Span) is { } publicKey)
            {
                return (publicKey, false);
            }
            else
            {
                showsNone = true;
            }
        }
        catch (Exception error) when (IsFault(error)) { }

        try
        {
            using SecretBuffer? beside = await ReadAsync(lines, $"{path}.pub", cancellationToken).ConfigureAwait(false);
            SshPublicKey? shown = beside is null ? null : FindPublicKey(beside.Span);
            return (showsNone && IsOfSecurityKey(shown) ? null : shown, mayBePrivate);
        }
        catch (Exception error) when (IsFault(error))
        {
            return (null, mayBePrivate);
        }
    }

    // A certificate is not taken for a key: no key of an agent equals it.
    private static SshPublicKey? FindPublicKey(ReadOnlySpan<byte> file)
    {
        foreach (Range part in file.Split((byte)'\n'))
        {
            ReadOnlySpan<byte> line = file[part].Trim(" \t\r"u8);
            if (
                StartsAsKey(line)
                && SshPublicKey.TryParse(Encoding.UTF8.GetString(line), out SshPublicKey? key)
                && !SshCertificate.KeyTypes.Contains(key.KeyType)
            )
            {
                return key;
            }
        }

        return null;
    }

    // The certificate in the first line that is neither blank nor a comment, as SshCertificate.Parse finds it.
    private static SshCertificate ParseCertificate(ReadOnlySpan<byte> file, RemoteLimits limits)
    {
        if (file.Length > limits.MaxKeyFileLength)
        {
            throw KeyFileErrors.TooLarge(nameof(RemoteLimits.MaxKeyFileLength), limits.MaxKeyFileLength, "the file is longer");
        }

        foreach (Range part in file.Split((byte)'\n'))
        {
            ReadOnlySpan<byte> line = file[part].Trim(" \t\r"u8);
            if (StartsAsKey(line))
            {
                return SshCertificate.Parse(Encoding.UTF8.GetString(line), limits);
            }

            if (!line.IsEmpty && line[0] != (byte)'#')
            {
                break;
            }
        }

        throw KeyFileErrors.Malformed("The file holds no certificate.");
    }

    // Only a line that starts as a public key or a certificate does becomes a string: the file may hold a private key, and a
    // string cannot be cleared.
    private static bool StartsAsKey(ReadOnlySpan<byte> line) =>
        line.StartsWith("ssh-"u8) || line.StartsWith("ecdsa-"u8) || line.StartsWith("sk-"u8);

    // Null when there is no such file. One that is too long to be a key file comes with a byte more than such a file may have.
    private static async Task<SecretBuffer?> ReadAsync(
        SshHostResolverLines lines,
        string path,
        CancellationToken cancellationToken
    )
    {
        if (lines.Machine.OpenFile(path, false) is not { } stream)
        {
            return null;
        }

        await using (stream.ConfigureAwait(false))
        {
            long most = lines.Limits.MaxKeyFileLength;
            long length = stream.CanSeek ? Math.Min(stream.Length, most) : most;
            var content = new SecretBuffer((int)Math.Min(length + 1, Array.MaxLength));
            try
            {
                content.Shorten(
                    await stream
                        .ReadAtLeastAsync(content.Memory, content.Length, throwOnEndOfStream: false, cancellationToken)
                        .ConfigureAwait(false)
                );
                return content;
            }
            catch
            {
                content.Dispose();
                throw;
            }
        }
    }

    // What the file system throws for a file that cannot be read, and the readers of keys for one that holds none.
    private static bool IsFault(Exception error) =>
        error is IOException or UnauthorizedAccessException or SecurityException or NotSupportedException or ArgumentException;
}
