using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.KnownHosts;

namespace Darkraise.Remote.Sample;

/// <summary>
/// Answers the question about a host that no file knows, and keeps what it was asked. It rejects everything else: a changed key
/// is what an attack looks like, and a host with a certificate problem should have shown a certificate and has not.
/// </summary>
/// <param name="answer">The answer for a host that is new and has nothing wrong with it.</param>
internal sealed class UnknownHostPrompt(HostKeyAnswer answer)
{
    private readonly List<string> _asked = [];

    /// <summary>The status that each question was about, in their order.</summary>
    public string Asked => string.Join(", ", _asked);

    public ValueTask<HostKeyAnswer> AskAsync(HostKeyPrompt question, CancellationToken cancellationToken)
    {
        _asked.Add(question.Status.ToString());
        bool isNew = question is { Status: HostKeyStatus.Unknown, CertificateProblem: null };
        return ValueTask.FromResult(isNew ? answer : HostKeyAnswer.Reject);
    }
}

/// <summary>
/// Gives a password to the first prompt that stands alone and hides what is typed, and to no other. The server writes the
/// prompts, so an application shows them to its user, who sees what is asked for.
/// </summary>
/// <param name="password">The password.</param>
internal sealed class PasswordAnswer(string password)
{
    /// <summary>Whether the server got the password.</summary>
    public bool IsGiven { get; private set; }

    /// <summary>Whether the server asked for something that got no answer.</summary>
    public bool HasDeclined { get; private set; }

    /// <summary>Answers one request. The login disposes the answer.</summary>
    /// <returns>The password, nothing for a request that only tells something, or null, which gives the method up.</returns>
    public ValueTask<IReadOnlyList<RemoteSecret>?> AnswerAsync(SshInteractiveRequest request, CancellationToken cancellationToken)
    {
        if (request.Prompts.Count == 0)
        {
            return ValueTask.FromResult<IReadOnlyList<RemoteSecret>?>([]);
        }

        if (IsGiven || request.Prompts is not [{ Echo: false }])
        {
            HasDeclined = true;
            return ValueTask.FromResult<IReadOnlyList<RemoteSecret>?>(null);
        }

        IsGiven = true;
        return ValueTask.FromResult<IReadOnlyList<RemoteSecret>?>([RemoteSecret.FromText(password)]);
    }
}
