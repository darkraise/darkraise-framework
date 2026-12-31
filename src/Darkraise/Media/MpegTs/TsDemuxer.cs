using System.Buffers;
using Darkraise.Imaging;

namespace Darkraise.Media.MpegTs;

/// <summary>A piece of a stream, which mostly is a picture or some frames of sound.</summary>
/// <param name="Pid">The number of the stream's packets.</param>
/// <param name="Offset">Where its first packet is in the file.</param>
/// <param name="Time">When it is shown, in 90,000ths of a second; null when it does not say.</param>
/// <param name="DecodeTime">When it is decoded; null when it does not say.</param>
/// <param name="Data">Its bytes.</param>
internal readonly record struct TsPiece(int Pid, long Offset, long? Time, long? DecodeTime, byte[] Data);

/// <summary>Takes the packets of a transport stream apart and puts the pieces together that they carry.</summary>
/// <param name="source">The file.</param>
/// <param name="packetSize">How many bytes from one packet to the next.</param>
/// <param name="start">Where the first packet begins.</param>
internal sealed class TsDemuxer(MediaSource source, int packetSize, long start)
{
    private readonly long _start = start;
    internal const int PacketBytes = 188;
    internal const byte Sync = 0x47;

    private const int HeadLength = 4;

    private sealed class Partial
    {
        internal ArrayBufferWriter<byte>? Data;
        internal long Offset;
        internal int Expected;
        internal int Counter = -1;

        // The content of the packet that a piece began with last.
        internal readonly byte[] Start = new byte[PacketBytes];
        internal int StartLength;
    }

    private readonly Dictionary<int, Partial> _partials = [];
    private readonly Dictionary<int, TsSections> _sections = [];
    private readonly Queue<TsPiece> _ready = new();
    private readonly byte[] _packet = new byte[PacketBytes];
    private bool _isFlushed;

    /// <summary>Where the next packet begins.</summary>
    internal long Position { get; private set; } = start;

    /// <summary>The streams whose pieces are put together.</summary>
    internal HashSet<int> Pids { get; } = [];

    /// <summary>The streams of which a packet was encrypted.</summary>
    internal HashSet<int> Encrypted { get; } = [];

    /// <summary>The packets that hold tables, with what takes these.</summary>
    internal Dictionary<int, Action<byte[]>> Tables { get; } = [];

    /// <summary>Goes to another place.</summary>
    internal void MoveTo(long position)
    {
        // Packets stand at whole steps from the first one.
        Position = Math.Max(_start + (position - _start) / packetSize * packetSize, _start);
        _partials.Clear();
        _sections.Clear();
        _ready.Clear();
        _isFlushed = false;
    }

    /// <summary>Reads on to the end of the next piece.</summary>
    internal TsPiece? Read(CancellationToken cancellationToken)
    {
        while (_ready.Count == 0)
        {
            if (TryReadPacket(cancellationToken))
                continue;
            if (_isFlushed)
                return null;
            _isFlushed = true;
            foreach ((int pid, Partial partial) in _partials)
                Finish(pid, partial);
        }

        return _ready.Dequeue();
    }

    /// <summary>Reads one packet; false at the end of the file.</summary>
    internal bool TryReadPacket(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (source.ReadNear(Position, _packet) < PacketBytes)
            return false;
        if (_packet[0] != Sync)
            return FindSync(cancellationToken);
        long offset = Position;
        Position += packetSize;
        bool isDamaged = (_packet[1] & 0x80) != 0,
            isStart = (_packet[1] & 0x40) != 0;
        int pid = (_packet[1] & 31) << 8 | _packet[2],
            control = _packet[3] >> 4 & 3,
            counter = _packet[3] & 15,
            at = HeadLength + ((control & 2) != 0 ? 1 + _packet[4] : 0);
        if (isDamaged || (control & 1) == 0 || at >= PacketBytes)
            return true;
        ReadOnlySpan<byte> payload = _packet.AsSpan(at);
        if (Tables.TryGetValue(pid, out Action<byte[]>? take))
        {
            if (!_sections.TryGetValue(pid, out TsSections? sections))
                _sections[pid] = sections = new TsSections();
            foreach (byte[] table in sections.Add(payload, isStart))
                take(table);
            return true;
        }

        if (!Pids.Contains(pid))
            return true;
        if ((_packet[3] & 0xC0) != 0)
        {
            Encrypted.Add(pid);
            return true;
        }

        if (!_partials.TryGetValue(pid, out Partial? partial))
            _partials[pid] = partial = new Partial();
        // A packet may be sent twice.
        if (counter == partial.Counter && (!isStart || payload.SequenceEqual(partial.Start.AsSpan(0, partial.StartLength))))
            return true;
        partial.Counter = counter;
        if (isStart)
        {
            Finish(pid, partial);
            partial.Data = new ArrayBufferWriter<byte>(PacketBytes);
            partial.Offset = offset;
            payload.CopyTo(partial.Start);
            partial.StartLength = payload.Length;
            partial.Expected = payload.Length >= 6 ? payload[4] << 8 | payload[5] : 0;
        }

        if (partial.Data is not { } data)
            return true;
        if (data.WrittenCount + payload.Length > source.Limits.MaxPacketBytes)
            throw new ImageLimitExceededException(
                $"A packet of the media file has more than {source.Limits.MaxPacketBytes} bytes."
            );
        data.Write(payload);
        if (partial.Expected > 0 && data.WrittenCount >= partial.Expected + 6)
            Finish(pid, partial);
        return true;
    }

    private void Finish(int pid, Partial partial)
    {
        if (partial.Data is not { } data)
            return;
        partial.Data = null;
        ReadOnlySpan<byte> bytes = data.WrittenSpan;
        if (partial.Expected > 0 && bytes.Length > partial.Expected + 6)
            bytes = bytes[..(partial.Expected + 6)];
        if (ReadPiece(pid, partial.Offset, bytes) is { } piece)
            _ready.Enqueue(piece);
    }

    // The head of a piece (ISO/IEC 13818-1, 2.4.3.6).
    private static TsPiece? ReadPiece(int pid, long offset, ReadOnlySpan<byte> data)
    {
        const int Head = 9;
        if (data.Length < Head || data[0] != 0 || data[1] != 0 || data[2] != 1 || (data[6] & 0xC0) != 0x80)
            return null;
        int body = Head + data[8],
            flags = data[7] >> 6;
        if (body > data.Length)
            return null;
        long? time = null,
            decoded = null;
        if (flags >= 2 && data[8] >= 5)
            decoded = time = ReadTime(data[Head..]);
        if (flags == 3 && data[8] >= 10)
            decoded = ReadTime(data[(Head + 5)..]);
        return new TsPiece(pid, offset, time, decoded, data[body..].ToArray());
    }

    private static long ReadTime(ReadOnlySpan<byte> data) =>
        (long)(data[0] >> 1 & 7) << 30
        | (long)data[1] << 22
        | (long)(data[2] >> 1) << 15
        | (long)data[3] << 7
        | (long)data[4] >> 1;

    private bool FindSync(CancellationToken cancellationToken)
    {
        Span<byte> next = stackalloc byte[1];
        while (source.ReadNear(Position, _packet) == PacketBytes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int at = _packet.AsSpan(1).IndexOf(Sync);
            Position += at < 0 ? PacketBytes : at + 1;
            if (at >= 0 && (source.ReadNear(Position + packetSize, next) == 0 || next[0] == Sync))
                return true;
        }

        return false;
    }
}
