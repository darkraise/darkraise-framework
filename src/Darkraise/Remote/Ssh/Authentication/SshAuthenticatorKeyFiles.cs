using System.Diagnostics.CodeAnalysis;
using System.Security;
using System.Text;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Keys.Parsers;

namespace Darkraise.Remote.Ssh.Authentication;

// The public key method over key files, each of which is read when its turn comes. The passphrase of an encrypted one is asked
// for as late as can be: when the server has said that it would take the key, or, for a file that does not show its public
// half, when there is nothing to offer without it.
[Experimental("DRREMOTE001")]
internal sealed class SshAuthenticatorKeyFiles(
    SshAuthenticatorWalk walk,
    string name,
    string[] files,
    Func<SshPassphraseRequest, CancellationToken, ValueTask<RemoteSecret?>>? passphrase
) : SshAuthenticatorKeys(walk, name)
{
    // What the files hold, as far as it is known. A file that does not show its public half had to be opened for it, and nobody
    // is asked for a passphrase again only to learn which key it was.
    private readonly Dictionary<string, SshPublicKey> _publicHalves = [];

    public override async Task<SshAuthenticationOutcome> TakeTurnAsync()
    {
        SshAuthenticationOutcome outcome = SshAuthenticationOutcome.NotTried;
        foreach (string file in files)
        {
            if (!Walk.Accepts(Name))
            {
                break;
            }

            outcome = await OfferFileAsync(file).ConfigureAwait(false);
            if (outcome is SshAuthenticationOutcome.Accepted or SshAuthenticationOutcome.PartiallyAccepted)
            {
                break;
            }
        }

        return outcome;
    }

    private async Task<SshAuthenticationOutcome> OfferFileAsync(string path)
    {
        if (!_publicHalves.TryGetValue(path, out SshPublicKey? offered))
        {
            RemoteLimits limits = Walk.Link.Limits;
            (offered, string? fault) = await Authenticator
                .RunAsync(token => ReadPublicHalfAsync(path, limits, token))
                .ConfigureAwait(false);
            if (fault is not null)
            {
                return NotTried(fault);
            }
        }

        SshPrivateKey? loaded = null;
        try
        {
            if (offered is null)
            {
                (loaded, string? fault) = await LoadAsync(path).ConfigureAwait(false);
                if (loaded is null)
                {
                    return NotTried(fault ?? "The key file did not open.");
                }

                offered = loaded.PublicKey;
            }

            _publicHalves[path] = offered;
            return await OfferAsync(offered, SignAsync).ConfigureAwait(false);
        }
        finally
        {
            loaded?.Dispose();
        }

        async Task<(byte[]? Signature, string? Fault)> SignAsync(SshSignatureAlgorithm algorithm, byte[] data)
        {
            if (loaded is null)
            {
                (loaded, string? fault) = await LoadAsync(path).ConfigureAwait(false);
                if (loaded is null)
                {
                    return (null, fault);
                }
            }

            // The file beside it may be of another key, or the key file was replaced meanwhile.
            return loaded.PublicKey.Equals(offered)
                ? (loaded.Sign(algorithm, data), null)
                : (null, $"The key file {path} holds another key than its public half says.");
        }
    }

    // The public half as far as it can be had without a passphrase, null when it cannot, or why the file is of no use.
    private static async ValueTask<(SshPublicKey? Key, string? Fault)> ReadPublicHalfAsync(
        string path,
        RemoteLimits limits,
        CancellationToken cancellationToken
    )
    {
        try
        {
            using SecretBuffer file = await ReadAsync(path, limits, cancellationToken).ConfigureAwait(false);
            if (SshPrivateKey.ReadPublicHalf(file.Span, limits) is { } key)
            {
                return (key, null);
            }
        }
        catch (Exception e) when (IsFault(e))
        {
            return (null, Describe(path, e));
        }

        try
        {
            using SecretBuffer file = await ReadAsync(path + ".pub", limits, cancellationToken).ConfigureAwait(false);
            foreach (string line in Encoding.UTF8.GetString(file.Span).Split('\n', StringSplitOptions.TrimEntries))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (line.Length > 0 && line[0] != '#' && SshPublicKey.TryParse(line, out SshPublicKey? key))
                {
                    return (key, null);
                }
            }
        }
        catch (Exception e) when (IsFault(e))
        {
            // There need not be such a file. The key file itself is opened then before its key is offered.
        }

        return (null, null);
    }

    // Opens the file, with the application's passphrase where it needs one, or says why it does not open. What the callback
    // throws is no fault of the file: it leaves the login as it is.
    private Task<(SshPrivateKey? Key, string? Fault)> LoadAsync(string path) =>
        Authenticator.AskAsync<(SshPrivateKey? Key, string? Fault)>(
            async token =>
            {
                Exception? thrown = null;
                try
                {
                    SshPrivateKey key = await SshPrivateKey
                        .LoadAsync(path, passphrase is null ? null : AskPassphraseAsync, Walk.Link.Limits, token)
                        .ConfigureAwait(false);
                    return (key, null);
                }
                catch (Exception e) when (!ReferenceEquals(e, thrown) && IsFault(e))
                {
                    return (null, Describe(path, e));
                }

                async ValueTask<RemoteSecret?> AskPassphraseAsync(
                    SshPassphraseRequest request,
                    CancellationToken cancellationToken
                )
                {
                    try
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        Authenticator.ShowBanners();
                        return await passphrase!(request, cancellationToken).ConfigureAwait(false);
                    }
                    catch (Exception e)
                    {
                        thrown = e;
                        throw;
                    }
                }
            },
            static late => late.Key?.Dispose()
        );

    // Reads a whole file into memory that is cleared, because it may hold a private key in the clear.
    private static async Task<SecretBuffer> ReadAsync(string path, RemoteLimits limits, CancellationToken cancellationToken)
    {
        var stream = new FileStream(
            path,
            new FileStreamOptions { BufferSize = 0, Options = FileOptions.Asynchronous | FileOptions.SequentialScan }
        );
        await using (stream.ConfigureAwait(false))
        {
            // Room for one byte too many, which shows that the file goes on. A pipe or a device has no length to go by.
            long length = stream.CanSeek ? stream.Length : limits.MaxKeyFileLength;
            if (length > limits.MaxKeyFileLength)
            {
                throw TooLong(limits);
            }

            var content = new SecretBuffer((int)length + 1);
            try
            {
                int read = await stream
                    .ReadAtLeastAsync(content.Memory, content.Length, throwOnEndOfStream: false, cancellationToken)
                    .ConfigureAwait(false);
                if (read == content.Length)
                {
                    throw TooLong(limits);
                }

                content.Shorten(read);
                return content;
            }
            catch
            {
                content.Dispose();
                throw;
            }
        }
    }

    private static SshKeyException TooLong(RemoteLimits limits) =>
        KeyFileErrors.TooLarge(nameof(RemoteLimits.MaxKeyFileLength), limits.MaxKeyFileLength, "the key file is longer");

    // What the file system or the reader of key files throws for a file that is of no use. SshKeyException is an IOException
    // too.
    private static bool IsFault(Exception error) =>
        error is IOException or UnauthorizedAccessException or SecurityException or NotSupportedException or ArgumentException;

    // The module's own messages are safe to show and to log. Of any other only the type is named, because its text is the
    // system's.
    private static string Describe(string path, Exception error) =>
        $"The key file {path} cannot be used: {(error is RemoteException ? error.Message : error.GetType().Name + ".")}";
}
