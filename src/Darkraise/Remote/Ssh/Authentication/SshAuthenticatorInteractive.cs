using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Authentication;

// The keyboard-interactive method in one login (RFC 4256). Once it is started the server asks as often as it likes, within a
// limit.
[Experimental("DRREMOTE001")]
internal sealed class SshAuthenticatorInteractive(
    SshAuthenticatorWalk walk,
    string name,
    Func<SshInteractiveRequest, CancellationToken, ValueTask<IReadOnlyList<RemoteSecret>?>> ask,
    int maxAttempts
) : SshAuthenticatorMethod(walk, name)
{
    // How often the method was started, in the whole login: a server that is never content comes to an end by it.
    private int _started;

    // A server that refuses without a question has the method and nothing behind it, as sshd without PAM. It would refuse each
    // new start too, and count each refusal.
    public override async Task<SshAuthenticationOutcome> TakeTurnAsync()
    {
        SshAuthenticationOutcome outcome = SshAuthenticationOutcome.NotTried;
        bool hasAsked = true;
        while (hasAsked && _started < maxAttempts && Walk.Accepts(Name))
        {
            _started++;
            (outcome, hasAsked) = await StartAsync().ConfigureAwait(false);
            if (outcome != SshAuthenticationOutcome.Refused)
            {
                break;
            }
        }

        return outcome;
    }

    private async Task<(SshAuthenticationOutcome Outcome, bool HasAsked)> StartAsync()
    {
        // The language and the submethods. Neither has a use here.
        WireBuffer request = Walk.NewRequest(Name);
        request.WriteText("");
        request.WriteText("");
        SshAuthenticationOutcome? outcome = await Walk.SendAsync(mayReply60: true).ConfigureAwait(false);
        int limit = Walk.Link.Limits.MaxAuthenticationRequests;
        int asked = 0;
        while (outcome is null)
        {
            if (++asked > limit)
            {
                throw Authenticator.Breach(
                    RemoteProtocolException.Exceeds(nameof(RemoteLimits.MaxAuthenticationRequests), limit, Walk.Link.Endpoint)
                );
            }

            if (await AnswerAsync().ConfigureAwait(false) is not { } answers)
            {
                return (NotTried("The server's questions were not answered."), true);
            }

            outcome = await Walk.SendAsync(mayReply60: true, carriesSecret: answers > 0).ConfigureAwait(false);
        }

        return (Walk.Record(Name, null, outcome.Value), asked > 0);
    }

    // Writes the answers to what the server asks, and returns how many. Null when the application gives the method up.
    private async Task<int?> AnswerAsync()
    {
        (string title, string instruction, List<SshInteractivePrompt> prompts) = Authenticator.Read(
            static (answer, limits, endpoint) => SshAuthenticatorMessages.ReadInteractiveRequest(answer.Span, limits, endpoint)
        );
        var request = new SshInteractiveRequest(Walk.Link.Endpoint, Walk.Options.UserName, _started, title, instruction, prompts);
        if (prompts.Count == 0)
        {
            // An answer is due all the same (RFC 4256 section 3.4). sshd ends every login through PAM with a request that has
            // nothing to show either, which is no business of the application.
            if (title.Length > 0 || instruction.Length > 0)
            {
                Discard(await AskAsync(request).ConfigureAwait(false));
            }

            SshAuthenticatorMessages.WriteAnswers(Authenticator.NewMessage(), []);
            return 0;
        }

        RemoteSecret[]? answers = await AskAsync(request).ConfigureAwait(false);
        if (answers is null)
        {
            return null;
        }

        try
        {
            if (answers.Length != prompts.Count || Array.Exists(answers, static answer => answer is null))
            {
                throw new InvalidOperationException(
                    "The callback of a keyboard-interactive login has to return one answer for each prompt."
                );
            }

            SshAuthenticatorMessages.WriteAnswers(Authenticator.NewMessage(), answers);
            return answers.Length;
        }
        finally
        {
            Discard(answers);
        }
    }

    // The list may be one that the application goes on using, so the answers are taken out of it at once.
    private Task<RemoteSecret[]?> AskAsync(SshInteractiveRequest request) =>
        Authenticator.AskAsync<RemoteSecret[]?>(
            async token =>
            {
                IReadOnlyList<RemoteSecret>? answers = await ask(request, token).ConfigureAwait(false);
                return answers?.ToArray();
            },
            Discard
        );

    private static void Discard(RemoteSecret[]? answers)
    {
        foreach (RemoteSecret? answer in answers ?? [])
        {
            answer?.Dispose();
        }
    }
}
