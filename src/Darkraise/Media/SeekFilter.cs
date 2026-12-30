namespace Darkraise.Media;

/// <summary>Leaves out what a file has before the time that was sought.</summary>
internal sealed class SeekFilter(int tracks)
{
    private readonly long?[] _until = new long?[tracks];
    private int _lead = -1;
    private MediaPacket? _last;

    /// <summary>Lets everything through.</summary>
    internal void Clear()
    {
        _until.AsSpan().Clear();
        (_lead, _last) = (-1, null);
    }

    /// <summary>Leaves out the packets of a track that end before a time.</summary>
    /// <param name="track">The track.</param>
    /// <param name="time">The time in the track's unit.</param>
    /// <param name="isLead">Whether it is the track by which was sought, of which at least the last packet is read.</param>
    internal void Begin(int track, long time, bool isLead)
    {
        _until[track] = time;
        if (isLead)
            _lead = track;
    }

    /// <summary>Whether a packet is read.</summary>
    internal bool Passes(in MediaPacket packet)
    {
        if (_until[packet.Track] is not { } until)
            return true;
        if (packet.Time >= until || packet.Time + packet.Duration > until)
        {
            _until[packet.Track] = null;
            if (packet.Track == _lead)
                _last = null;
            return true;
        }

        if (packet.Track == _lead)
            _last = packet;
        return false;
    }

    /// <summary>At the end of the file, the last packet when all were too early.</summary>
    internal bool TryTakeLast(out MediaPacket packet)
    {
        packet = _last ?? default;
        bool has = _last is not null;
        _last = null;
        return has;
    }
}
