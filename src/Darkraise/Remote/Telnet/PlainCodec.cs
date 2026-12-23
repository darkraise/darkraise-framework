using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Telnet;

// The codec of a session without a protocol: every byte goes through as it is, both ways, and nothing is ever answered.
[Experimental("DRREMOTE001")]
internal sealed class PlainCodec : ITerminalCodec
{
    public RemoteProtocolException? Breach => null;

    public long Answers => 0;

    public int Decode(Span<byte> data, WireBuffer output) => data.Length;

    public int Encode(ReadOnlySpan<byte> data, WireBuffer output, int limit)
    {
        int count = Math.Clamp(limit - output.Length, 0, data.Length);
        output.WriteBytes(data[..count]);
        return count;
    }

    public void Dispose() { }
}
