using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace Darkraise.Remote.Ssh.Transport;

// The sending half of a transport: takes payloads one after the other, seals them where they stand, and counts. The send loop
// owns it and writes what a round has filled in one go. Nothing here waits.
[Experimental("DRREMOTE001")]
internal sealed class SshTransportSender(SshTransport transport) : IDisposable
{
    // What the longest packet takes.
    private const int PacketRoom = SshTransport.MaxDataMessageLength + PacketSealer.MaxOverhead;

    private readonly PacketSealer _sealer = new();
    private byte[] _output = RemoteBuffers.Rent(SshTransport.BufferSize);

    // The cipher of the packet behind this side's NEWKEYS, while that one is being sealed.
    private PacketCipher? _nextKeys;

    // The start of the output buffer, for a round to be written from.
    public ReadOnlyMemory<byte> Output(int length) => _output.AsMemory(0, length);

    // This side's line, which goes ahead of the first packet. Returns its length.
    public int WriteIdentification() => Encoding.ASCII.GetBytes(SshIdentification.Client + "\r\n", _output);

    // One round: packets until nothing waits, or until another full one might not fit. Returns their length.
    public int Fill()
    {
        int filled = 0;
        while (SshTransport.BufferSize - filled >= PacketRoom)
        {
            Span<byte> packet = _output.AsSpan(filled, PacketRoom);
            Span<byte> payload = packet.Slice(PacketSealer.PayloadOffset, SshTransport.MaxDataMessageLength);
            int length;
            try
            {
                length = transport.NextPayload(payload, _sealer.SequenceNumber, out _nextKeys);
            }
            catch (Exception e)
            {
                // The packets of this round are sealed and still go out, with the DISCONNECT behind them.
                transport.Fail(e);
                break;
            }

            if (length == 0)
            {
                break;
            }

            byte number = payload[0];
            int size = _sealer.Seal(packet, length);
            filled += size;
            if (_nextKeys is not null)
            {
                _sealer.ChangeKeys(_nextKeys, transport.IsStrict);
                _nextKeys = null;
            }

            TransportLog.Sent(transport.Logger, transport.Endpoint, number, size);
            transport.ReplaceWornKeys(_sealer.Packets, _sealer.Bytes);
        }

        return filled;
    }

    public void Dispose()
    {
        _sealer.Dispose();
        _nextKeys?.Dispose();
        byte[] output = _output;
        _output = [];
        if (output.Length > 0)
        {
            RemoteBuffers.Return(output, clear: true);
        }
    }
}
