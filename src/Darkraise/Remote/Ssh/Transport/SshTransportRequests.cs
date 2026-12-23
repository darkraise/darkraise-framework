using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Transport;

// The global requests that went out, want a reply and have none yet, the oldest first. A reply carries no name and comes in the
// order of the requests (RFC 4254 section 4), so it is noted whose each one is. A server that knows no global requests says
// UNIMPLEMENTED instead, which names the packet; that number starts again with strict key exchange, hence the oldest match.
// SshTransport uses it under its lock.
[Experimental("DRREMOTE001")]
internal sealed class SshTransportRequests
{
    private readonly List<(uint SequenceNumber, bool IsOwn)> _waiting = [];

    // IsOwn: the transport's own keep-alive, and not a request of the handler.
    public void Note(uint sequenceNumber, bool isOwn) => _waiting.Add((sequenceNumber, isOwn));

    // Takes the oldest note for a reply. False: nothing waits for one.
    public bool TryAnswer(out bool isOwn) => TryTake(0, out isOwn);

    // Takes the note of the packet that an UNIMPLEMENTED names. False: that packet was no such request.
    public bool TryRefuse(uint sequenceNumber, out bool isOwn) =>
        TryTake(_waiting.FindIndex(note => note.SequenceNumber == sequenceNumber), out isOwn);

    private bool TryTake(int index, out bool isOwn)
    {
        if (index < 0 || index >= _waiting.Count)
        {
            isOwn = false;
            return false;
        }

        isOwn = _waiting[index].IsOwn;
        _waiting.RemoveAt(index);
        return true;
    }
}
