using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Sftp.Protocol;

namespace Darkraise.Remote.Testing;

// Which request is carried out next, and which answer may leave: both in the order of arrival, but for two of the habits. The
// peer's lock guards it.
[Experimental("DRREMOTE001")]
internal sealed class SftpServerPeerSchedule(SftpServerHabits habits)
{
    // With a seed of its own, so that every run has the same order.
    private readonly Random _random = new(1);

    // What nobody has begun with.
    private readonly List<SftpPeerRequest> _waiting = [];

    // What has no answer yet, or one that waits for those in front of it.
    private readonly Queue<SftpPeerRequest> _unanswered = new();

    // SftpServerHabits.AnswersOvertake: the answers that are there, which leave once no request waits, the last one first.
    private readonly Stack<Action> _held = new();

    public int WaitingCount => _waiting.Count;

    // Whether it matters that several requests wait at a time.
    public bool Reorders => Has(SftpServerHabits.WritesInParallel) || Has(SftpServerHabits.AnswersOvertake);

    public void Add(SftpPeerRequest request)
    {
        _waiting.Add(request);
        _unanswered.Enqueue(request);
    }

    public SftpPeerRequest? TakeRequest()
    {
        if (_waiting.Count == 0)
        {
            return null;
        }

        int index = Has(SftpServerHabits.WritesInParallel) ? Choose() : 0;
        SftpPeerRequest request = _waiting[index];
        _waiting.RemoveAt(index);
        return request;
    }

    // `send` hands the answer to the sink. It comes back from TakeAnswer when its turn has come.
    public void Answer(SftpPeerRequest request, Action send)
    {
        request.Answer = send;
        if (Has(SftpServerHabits.AnswersOvertake))
        {
            _held.Push(send);
        }
    }

    public Action? TakeAnswer()
    {
        if (Has(SftpServerHabits.AnswersOvertake))
        {
            return _waiting.Count == 0 && _held.TryPop(out Action? last) ? last : null;
        }

        return _unanswered.TryPeek(out SftpPeerRequest? first) && first.Answer is not null ? _unanswered.Dequeue().Answer : null;
    }

    // Forgets what nobody has begun with.
    public void Stop() => _waiting.Clear();

    // The first CLOSE waits for all that is in front of it. There, what is no WRITE goes in its order, and then any WRITE.
    private int Choose()
    {
        int close = _waiting.FindIndex(static request => request.Type == SftpMessageType.Close);
        int end = close < 0 ? _waiting.Count : close;
        int other = _waiting.FindIndex(0, end, static request => request.Type != SftpMessageType.Write);
        return other >= 0 ? other
            : end > 0 ? _random.Next(end)
            : 0;
    }

    private bool Has(SftpServerHabits habit) => habits.HasFlag(habit);
}
