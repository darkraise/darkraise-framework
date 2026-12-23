using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote;

// The end of a byte stream that a receive loop pushes to instead of buffering it. The loop serves the whole connection, so
// no member may block or throw.
//
// Whoever disposes of the stream's source stops the calls but for one: a call that the loop was about to make at that moment
// may still begin afterwards. So a sink that lets go of what it needs looks at a mark of its own first, in every call.
[Experimental("DRREMOTE001")]
internal interface IRemoteByteSink
{
    // The next bytes, in order, never two calls at once. The span is valid during the call only.
    void OnData(ReadOnlySpan<byte> data);

    // Called once, after the last OnData: null when the stream ended in order, else what ended it. After this side has closed the
    // stream one more call of either member may still start, so a sink looks at a mark of its own first.
    void OnEnd(RemoteException? cause);
}
