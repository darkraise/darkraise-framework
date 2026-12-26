using System.Diagnostics.CodeAnalysis;
using System.Security;
using System.Text;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Keys.Parsers;

namespace Darkraise.Remote.Ssh.Authentication;

// The public key method over key files, each of which is read when its turn comes. The passphrase of an encrypted one is asked
// for as late as can be: when the server has said that it would take the key or a certificate over it, or, for a file that does
// not show its public half, when there is nothing to offer without it. A file is opened once in a turn, whatever is offered
// of it, and one that does not open is not opened again in that turn.
[Experimental("DRREMOTE001")]
internal sealed class SshAuthenticatorKeyFiles(
    SshAuthenticatorWalk walk,
    string name,
    string[] files,
    Func<SshPassphraseRequest, CancellationToken, ValueTask<RemoteSecret?>>? passphrase,
    IReadOnlyList<SshCertificate>? certificates,
    Func<CancellationToken, Task<SshLoginFiles>>? readFiles
) : SshAuthenticatorKeys(walk, name)
{
    // What ssh-keygen puts behind the name of a key file for its public half and for a certificate over it.
    private const string PublicSuffix = ".pub";
    private const string CertificateSuffix = "-cert.pub";

    // What the files show, as far as it is known. A file that does not show its public half had to be opened for it, and nobody
    // is asked for a passphrase again only to learn which key it was.
    private readonly Dictionary<string, ShownKey> _shown = [];

    // The certificates of the method, or those that the files of the host hold in this login, once they were read.
    private IReadOnlyList<SshCertificate>? _certificates = certificates;
    private bool _hasRead = readFiles is null;

    // This system signs with the key of a file, so nobody is asked for a passphrase when it does not.
    protected override string? WhyNoSha1 =>
        RsaSha1Signatures.IsAllowed(Walk.Options.SystemSignsSha1) ? null : RsaSha1Signatures.RefusedBySystem;

    public override async Task<SshAuthenticationOutcome> TakeTurnAsync()
    {
        if (!_hasRead)
        {
            SshLoginFiles read = await Authenticator
                .RunAsync(token => new ValueTask<SshLoginFiles>(readFiles!(token)))
                .ConfigureAwait(false);
            _certificates = read.Certificates;
            _hasRead = true;
        }

        SshAuthenticationOutcome outcome = SshAuthenticationOutcome.NotTried;
        foreach (string file in files)
        {
            if (!Walk.Accepts(Name))
            {
                break;
            }

            outcome = await OfferFileAsync(file).ConfigureAwait(false);
            if (IsAccepted(outcome))
            {
                break;
            }
        }

        return outcome;
    }

    private async Task<SshAuthenticationOutcome> OfferFileAsync(string path)
    {
        if (!_shown.TryGetValue(path, out ShownKey? shown))
        {
            RemoteLimits limits = Walk.Link.Limits;
            (shown, string? fault, string? whyNoCertificate) = await Authenticator
                .RunAsync(token => ReadShownAsync(path, limits, token))
                .ConfigureAwait(false);
            if (shown is null)
            {
                return NotTried(fault ?? $"The key file {path} cannot be used.");
            }

            if (whyNoCertificate is not null)
            {
                SshAuthenticatorLog.CertificateFilePassedOver(Walk.Link, path + CertificateSuffix, whyNoCertificate);
            }
        }

        SshPublicKey? offered = shown.Key;
        bool isKeyOfCertificate = shown.IsKeyOfCertificate;
        SshPrivateKey? loaded = null;
        bool isOfNoUse = false;
        try
        {
            // An agent has shown this security key already, so nobody needs the advice to give it to one.
            if (offered is not null && IsSecurityKey(offered) && Walk.HasOffered(offered))
            {
                return SshAuthenticationOutcome.NotTried;
            }

            // The file of a security key has nothing to sign with. Opening it says so, and what to do instead, before anybody is
            // asked for a passphrase, and the server is not asked at all.
            if (offered is null || IsSecurityKey(offered))
            {
                (loaded, string? fault) = await LoadAsync(path).ConfigureAwait(false);
                if (loaded is null)
                {
                    return NotTried(
                        fault ?? "The key file did not open.",
                        offered is null ? null : new SshAuthenticatorOffer(offered)
                    );
                }

                offered = loaded.PublicKey;
            }

            _shown[path] = shown with { Key = offered };
            IReadOnlyList<SshCertificate> given = _certificates ?? [];
            SshAuthenticationOutcome outcome = SshAuthenticationOutcome.NotTried;
            foreach (SshAuthenticatorOffer offer in OffersOf(offered, [.. shown.Certificates, .. given]))
            {
                if (isOfNoUse || !Walk.Accepts(Name))
                {
                    break;
                }

                outcome = await OfferAsync(offer, SignAsync).ConfigureAwait(false);
                if (IsAccepted(outcome))
                {
                    break;
                }
            }

            if (!isKeyOfCertificate)
            {
                return outcome;
            }

            // Only the certificate has said which key the file holds. It may be left over from an older key, and then it does not
            // lock out a good one: a file that nobody had to open yet is opened to see. Not when the server has that key already,
            // from here or from elsewhere: then the certificate is right for all that is known, and a question would be for nothing.
            if (loaded is null && !isOfNoUse && !Walk.HasAccepted(offered) && Walk.Accepts(Name))
            {
                (loaded, string? fault) = await LoadAsync(path).ConfigureAwait(false);
                if (loaded is null)
                {
                    return NotTried(fault ?? "The key file did not open.");
                }
            }

            if (loaded is null)
            {
                return outcome;
            }

            // The certificate was right. Nobody is asked for a passphrase in a later walk to learn that once more.
            if (loaded.PublicKey.Equals(offered))
            {
                _shown[path] = shown with { IsKeyOfCertificate = false };
                return outcome;
            }

            offered = loaded.PublicKey;
            _shown[path] = new ShownKey(offered, [], IsKeyOfCertificate: false);
            return await OfferAsync(new SshAuthenticatorOffer(offered), SignAsync).ConfigureAwait(false);
        }
        finally
        {
            loaded?.Dispose();
        }

        // A file that does not open, or holds another key, is of no use for what else there is to offer of it either, and
        // nobody is asked for its passphrase again.
        async Task<(byte[]? Signature, string? Fault, bool IsDeclined)> SignAsync(SshSignatureAlgorithm algorithm, byte[] data)
        {
            if (loaded is null)
            {
                (loaded, string? fault) = await LoadAsync(path).ConfigureAwait(false);
                if (loaded is null)
                {
                    isOfNoUse = true;
                    return (null, fault, false);
                }
            }

            // The file beside it may be of another key, or the key file was replaced meanwhile.
            if (!loaded.PublicKey.Equals(offered))
            {
                isOfNoUse = true;
                string other = isKeyOfCertificate ? "the one of the certificate beside it" : "its public half says";
                return (null, $"The key file {path} holds another key than {other}.", false);
            }

            return SignWith(loaded, algorithm, data);
        }
    }

    // What can be had without a passphrase, or why the file is of no use. The third value says why the certificate beside the
    // file is passed over, and is null when it is not, or when there is none.
    private async ValueTask<(ShownKey? Shown, string? Fault, string? WhyNoCertificate)> ReadShownAsync(
        string path,
        RemoteLimits limits,
        CancellationToken cancellationToken
    )
    {
        SshPublicKey? key;
        List<SshCertificate> shown = [];
        try
        {
            using SecretBuffer file = await SshPrivateKey.ReadFileAsync(path, limits, cancellationToken).ConfigureAwait(false);
            key = SshPrivateKey.ReadPublicHalf(file.Span, limits);
            if (SshPrivateKey.ReadCertificate(file.Span, limits) is { } stored)
            {
                shown.Add(stored);
            }
        }
        catch (Exception e) when (IsFault(e))
        {
            return (null, Describe(path, e), null);
        }

        // The file of a security key always shows its public half, so one beside a file that shows none is another key's.
        if (key is null)
        {
            key = await ReadPublicFileAsync(path + PublicSuffix, limits, cancellationToken).ConfigureAwait(false);
            key = key is not null && IsSecurityKey(key) ? null : key;
        }

        // The certificates of the method take the place of what may lie beside the file.
        if (_certificates is not null)
        {
            return (new ShownKey(key, shown, IsKeyOfCertificate: false), null, null);
        }

        (SshCertificate? beside, Exception? failure) = await SshCertificate
            .ReadFileAsync(path + CertificateSuffix, limits, cancellationToken)
            .ConfigureAwait(false);
        string? whyNot =
            failure is not null ? WordsOf(failure)
            : beside is null ? null
            : beside.Role != SshCertificateRole.User ? "It is a host's, and nobody logs in with it."
            : key is not null && !beside.Key.Equals(key) ? "It is over another key."
            : null;
        bool isKeyOfCertificate = false;
        if (beside is not null && whyNot is null)
        {
            shown.Add(beside);
            if (key is null && !IsSecurityKey(beside.Key))
            {
                key = beside.Key;
                isKeyOfCertificate = true;
            }
        }

        return (new ShownKey(key, shown, isKeyOfCertificate), null, whyNot);
    }

    // The first key in the file that ssh-keygen puts beside a key file, or null.
    private static async Task<SshPublicKey?> ReadPublicFileAsync(
        string path,
        RemoteLimits limits,
        CancellationToken cancellationToken
    )
    {
        try
        {
            using SecretBuffer file = await SshPrivateKey.ReadFileAsync(path, limits, cancellationToken).ConfigureAwait(false);
            foreach (string line in Encoding.UTF8.GetString(file.Span).Split('\n', StringSplitOptions.TrimEntries))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (line.Length > 0 && line[0] != '#' && SshPublicKey.TryParse(line, out SshPublicKey? key))
                {
                    return key;
                }
            }
        }
        catch (Exception e) when (IsFault(e))
        {
            // There need not be such a file. The key file itself is opened then before its key is offered.
        }

        return null;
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

    // What the file system or the reader of key files throws for a file that is of no use. SshKeyException is an IOException
    // too.
    private static bool IsFault(Exception error) =>
        error is IOException or UnauthorizedAccessException or SecurityException or NotSupportedException or ArgumentException;

    private static string Describe(string path, Exception error) => $"The key file {path} cannot be used: {WordsOf(error)}";

    // The module's own messages are safe to show and to log. Of any other only the type is named, because its text is the
    // system's.
    private static string WordsOf(Exception error) => error is RemoteException ? error.Message : $"{error.GetType().Name}.";

    // What a key file and the files beside it show without a passphrase. The key is null when none of them shows it, and
    // `IsKeyOfCertificate` says that nothing but the certificate beside the file showed it. A certificate may be a host's or over
    // another key: whoever makes offers of them looks.
    private sealed record ShownKey(SshPublicKey? Key, IReadOnlyList<SshCertificate> Certificates, bool IsKeyOfCertificate);
}
