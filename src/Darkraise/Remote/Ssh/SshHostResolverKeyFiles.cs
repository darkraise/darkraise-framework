using System.Diagnostics.CodeAnalysis;
using System.Security;
using System.Text;
using Darkraise.Remote.Ssh.Configuration;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Keys.Parsers;

namespace Darkraise.Remote.Ssh;

// The key files of a host. The login opens those that may hold a private key when their turn comes; the public halves are read
// here, because they pick the keys of the agent that are offered first.
[Experimental("DRREMOTE001")]
internal sealed record SshHostResolverKeyFiles(IReadOnlyList<string> Paths, IReadOnlyList<SshPublicKey> PublicHalves)
{
    private static readonly string[] DefaultNames = ["id_rsa", "id_ecdsa", "id_ed25519"];

    public static async Task<SshHostResolverKeyFiles> ReadAsync(SshHostResolverLines lines, CancellationToken cancellationToken)
    {
        List<string> paths = [];
        List<SshPublicKey> publicHalves = [];
        foreach ((string path, SshDirective? directive) in ListFiles(lines))
        {
            cancellationToken.ThrowIfCancellationRequested();
            (SshPublicKey? publicHalf, bool mayBePrivate) = await LookAtAsync(lines, path, cancellationToken)
                .ConfigureAwait(false);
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
                lines.Report(directive, "There is no such file.");
            }
        }

        return new SshHostResolverKeyFiles(paths, [.. publicHalves.Distinct()]);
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

    // The public half as far as it can be had without a passphrase: from the file, or else from the one beside it whose name
    // ends in `.pub`. A file that cannot be read stays in the login, which says why.
    private static async Task<(SshPublicKey? PublicHalf, bool MayBePrivate)> LookAtAsync(
        SshHostResolverLines lines,
        string path,
        CancellationToken cancellationToken
    )
    {
        bool mayBePrivate = true;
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
        }
        catch (Exception error) when (IsFault(error)) { }

        try
        {
            using SecretBuffer? beside = await ReadAsync(lines, $"{path}.pub", cancellationToken).ConfigureAwait(false);
            return (beside is null ? null : FindPublicKey(beside.Span), mayBePrivate);
        }
        catch (Exception error) when (IsFault(error))
        {
            return (null, mayBePrivate);
        }
    }

    // Only a line that starts as a public key does becomes a string: the file may hold a private one, and a string cannot be
    // cleared.
    private static SshPublicKey? FindPublicKey(ReadOnlySpan<byte> file)
    {
        foreach (Range part in file.Split((byte)'\n'))
        {
            ReadOnlySpan<byte> line = file[part].Trim(" \t\r"u8);
            if (
                (line.StartsWith("ssh-"u8) || line.StartsWith("ecdsa-"u8))
                && SshPublicKey.TryParse(Encoding.UTF8.GetString(line), out SshPublicKey? key)
            )
            {
                return key;
            }
        }

        return null;
    }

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

    // What the file system throws for a file that cannot be read.
    private static bool IsFault(Exception error) =>
        error is IOException or UnauthorizedAccessException or SecurityException or NotSupportedException or ArgumentException;
}
