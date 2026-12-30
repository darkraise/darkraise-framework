using System.Threading.Channels;
using Darkraise.Remote.Ssh.KnownHosts;

namespace Darkraise.Tests.Remote.Ssh.KnownHosts;

// Somebody at the prompt of a verifier, who answers when the test does and does not look at the token.
internal sealed class KnownHostsPerson
{
    private readonly Channel<KnownHostsQuestion> _questions = Channel.CreateUnbounded<KnownHostsQuestion>();
    private int _asked;

    public int Asked => Volatile.Read(ref _asked);

    public ValueTask<HostKeyAnswer> AskAsync(HostKeyPrompt prompt, CancellationToken cancellationToken)
    {
        var question = new KnownHostsQuestion(
            prompt,
            new TaskCompletionSource<HostKeyAnswer>(TaskCreationOptions.RunContinuationsAsynchronously),
            cancellationToken
        );
        Interlocked.Increment(ref _asked);
        Assert.True(_questions.Writer.TryWrite(question));
        return new ValueTask<HostKeyAnswer>(question.Answer.Task);
    }

    public ValueTask<KnownHostsQuestion> NextAsync() => _questions.Reader.ReadAsync(TestContext.Current.CancellationToken);

    // The next question, which has to come before the connects are over.
    public async Task<KnownHostsQuestion> NextBeforeAsync(Task connects)
    {
        Task<KnownHostsQuestion> next = NextAsync().AsTask();
        Assert.Same(next, await Task.WhenAny(next, connects));
        return await next;
    }
}

internal sealed record KnownHostsQuestion(
    HostKeyPrompt Prompt,
    TaskCompletionSource<HostKeyAnswer> Answer,
    CancellationToken Token
);
