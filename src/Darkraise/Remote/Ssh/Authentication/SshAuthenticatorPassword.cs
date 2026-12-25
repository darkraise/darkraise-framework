using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Authentication;

// The password method in one login (RFC 4252 section 8). It has either a password of the application or a callback that gives
// one.
[Experimental("DRREMOTE001")]
internal sealed class SshAuthenticatorPassword(
    SshAuthenticatorWalk walk,
    string name,
    RemoteSecret? given,
    Func<SshPasswordRequest, CancellationToken, ValueTask<RemoteSecret?>>? ask,
    Func<SshPasswordChangeRequest, CancellationToken, ValueTask<RemoteSecret?>>? change,
    int maxAttempts
) : SshAuthenticatorMethod(walk, name)
{
    private const string NoNewPassword = "The password has expired, and no new one was given.";

    // How often each callback was asked, in the whole login: a server that is never content comes to an end by it.
    private int _asked;
    private int _askedToChange;

    private bool _isGivenAccepted;

    public override Task<SshAuthenticationOutcome> TakeTurnAsync() => given is null ? AskAsync() : OfferGivenAsync(given);

    // Once in each walk, and never again when the server has accepted it.
    private async Task<SshAuthenticationOutcome> OfferGivenAsync(RemoteSecret password)
    {
        if (_isGivenAccepted)
        {
            return SshAuthenticationOutcome.NotTried;
        }

        SshAuthenticationOutcome outcome = await OfferAsync(password).ConfigureAwait(false);
        _isGivenAccepted = outcome == SshAuthenticationOutcome.PartiallyAccepted;
        return outcome;
    }

    private async Task<SshAuthenticationOutcome> AskAsync()
    {
        SshAuthenticationOutcome outcome = SshAuthenticationOutcome.NotTried;
        while (_asked < maxAttempts && Walk.Accepts(Name))
        {
            var request = new SshPasswordRequest(Walk.Link.Endpoint, Walk.Options.UserName, ++_asked);
            using RemoteSecret? password = await Authenticator
                .AskAsync(token => ask!(request, token), static late => late?.Dispose())
                .ConfigureAwait(false);
            if (password is null)
            {
                // After a refusal the attempt that was refused says enough.
                return outcome == SshAuthenticationOutcome.Refused ? outcome : NotTried("No password was given.");
            }

            outcome = await OfferAsync(password).ConfigureAwait(false);
            if (outcome != SshAuthenticationOutcome.Refused)
            {
                break;
            }
        }

        return outcome;
    }

    private async Task<SshAuthenticationOutcome> OfferAsync(RemoteSecret password)
    {
        WireBuffer request = Walk.NewRequest(Name);
        request.WriteBoolean(false);
        SshAuthenticatorMessages.WriteSecret(request, password);
        SshAuthenticationOutcome? outcome = await Walk.SendAsync(mayReply60: true, carriesSecret: true).ConfigureAwait(false);
        while (outcome is null)
        {
            outcome = await ChangeAsync(password).ConfigureAwait(false);
        }

        return outcome is SshAuthenticationOutcome.NotTried ? outcome.Value : Walk.Record(Name, null, outcome.Value);
    }

    // The server takes the password only in exchange for a new one. Returns what it makes of the new one, null when that is not
    // good enough for it. Without a new one the server has neither accepted nor refused the password, and asking the user for
    // the same one again would lead here again: the attempt is noted as not tried, and the next request ends the server's
    // question.
    private async Task<SshAuthenticationOutcome?> ChangeAsync(RemoteSecret password)
    {
        string prompt = Authenticator.Read(
            static (answer, _, endpoint) => SshAuthenticatorMessages.ReadPasswordChange(answer.Span, endpoint)
        );
        if (change is not { } callback)
        {
            return NotTried(NoNewPassword);
        }

        if (_askedToChange >= maxAttempts)
        {
            return NotTried("The password has expired, and the server took no new one.");
        }

        var question = new SshPasswordChangeRequest(Walk.Link.Endpoint, Walk.Options.UserName, ++_askedToChange, prompt);
        using (
            RemoteSecret? changed = await Authenticator
                .AskAsync(token => callback(question, token), static late => late?.Dispose())
                .ConfigureAwait(false)
        )
        {
            if (changed is null)
            {
                return NotTried(NoNewPassword);
            }

            WireBuffer request = Walk.NewRequest(Name);
            request.WriteBoolean(true);
            SshAuthenticatorMessages.WriteSecret(request, password);
            SshAuthenticatorMessages.WriteSecret(request, changed);
        }

        return await Walk.SendAsync(mayReply60: true, carriesSecret: true).ConfigureAwait(false);
    }
}
