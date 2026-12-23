using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Sftp.Protocol;

// A request that the server has not answered yet. It is its own completion source, which spares every request of a transfer an
// object. The receive loop completes it, so the caller goes on elsewhere.
[Experimental("DRREMOTE001")]
internal sealed class SftpCall : TaskCompletionSource<SftpReply>
{
    private readonly SftpSession _session;
    private int _isAbandoned;

    // The share is what the answer takes of the window, and is there already.
    internal SftpCall(SftpSession session, SftpMessageType answerType, int maxData, SftpWindow? window, int share)
        : base(TaskCreationOptions.RunContinuationsAsynchronously)
    {
        _session = session;
        AnswerType = answerType;
        MaxData = maxData;
        Window = window;
        Share = share;
    }

    // The answer, a STATUS too where another type was due. Its caller disposes it. It faults with what ended the session, and
    // that need not be awaited.
    public Task<SftpReply> Answer => Task;

    internal SftpMessageType AnswerType { get; }

    // The most bytes of a file that a DATA may bring.
    internal int MaxData { get; }

    internal SftpWindow? Window { get; }

    internal int Share { get; }

    // Nobody waits for it from the start, and only the log hears of a refusal.
    internal bool IsPosted { get; init; }

    // These three are known once the request has its place and is on its way.
    internal uint Id { get; set; }

    internal SftpMessageType RequestType { get; set; }

    internal long StartedAt { get; set; }

    // Nobody waits for the answer any more. The server carries the request out all the same. Its answer is read past, or disposed
    // when it is there already, and a handle that it brings is closed. Not for an answer that somebody has taken.
    public void Abandon()
    {
        if (Interlocked.Exchange(ref _isAbandoned, 1) == 0 && !TrySetCanceled() && Answer.IsCompletedSuccessfully)
        {
            _session.Discard(Answer.Result);
        }
    }

    // Whether anybody needs the body of an answer of this type. An abandoned HANDLE is needed to close it.
    internal bool Wants(SftpMessageType type) =>
        IsPosted ? type == SftpMessageType.Status : !Answer.IsCanceled || type == SftpMessageType.Handle;

    // The session has ended, and no answer comes any more. `end` has failed with the cause.
    internal void Fail(Task<SftpReply> end)
    {
        GiveShare();
        if (TrySetFromTask(end))
        {
            // Nobody may be awaiting it, as for a piece that is read ahead.
            _ = Answer.Exception;
        }
    }

    // For a call that brings no reply, which would give it back.
    internal void GiveShare() => Window?.Give(Share);
}
