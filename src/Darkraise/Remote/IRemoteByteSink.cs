using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote;

// The end of a byte stream that a receive loop pushes to instead of buffering it. The loop serves the whole connection, so
// no member may block or throw.
[Experimental("DRREMOTE001")]
internal interface IRemoteByteSink
{
    // The next bytes, in order, never two calls at once. The span is valid during the call only.
    void OnData(ReadOnlySpan<byte> data);

    // Called once, after the last OnData: null when the stream ended in order, else what ended it.
    void OnEnd(RemoteException? cause);
}
