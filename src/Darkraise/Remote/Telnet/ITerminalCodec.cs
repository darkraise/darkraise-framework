using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Telnet;

// Turns the bytes of the wire into those of the terminal, and back. It does no I/O, takes no lock and logs nothing: the pump
// calls it under its gate, and disposes it once both loops have ended.
[Experimental("DRREMOTE001")]
internal interface ITerminalCodec : IDisposable
{
    // What the last Decode met that ends the session, else null. Decode is not called again after it.
    RemoteProtocolException? Breach { get; }

    // How many commands Decode has written since the start.
    long Answers { get; }

    // Works in place: the text of what was read moves to the front of `data`, and its length is returned. What the server is
    // answered goes to `output`. Never throws for what the server sent: at a breach it stops and returns the text before it.
    int Decode(Span<byte> data, WireBuffer output);

    // Takes `data` until output.Length reaches `limit`, and returns how much of it was taken. Bytes that belong together are
    // never cut apart, so `output` may end one byte past the limit.
    int Encode(ReadOnlySpan<byte> data, WireBuffer output, int limit);
}
