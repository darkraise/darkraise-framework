using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Sftp.Transfers;

// How far one file is. Only the flow that moves the file touches it.
[Experimental("DRREMOTE001")]
internal sealed class SftpFileMeter
{
    private readonly SftpProgressMeter _meter;
    private readonly TimeProvider _time;
    private readonly long _startedAt;

    internal SftpFileMeter(SftpProgressMeter meter, TimeProvider time, string path, long? length, long resumedFrom)
    {
        _meter = meter;
        _time = time;
        _startedAt = time.GetTimestamp();
        Path = path;
        Length = length;
        ResumedFrom = resumedFrom;
    }

    // Where the bytes come from.
    internal string Path { get; }

    internal long? Length { get; }

    internal long ResumedFrom { get; }

    // What this call has moved of the file, and how much of it is there with what an earlier one had moved.
    internal long Moved { get; private set; }

    internal long Position => ResumedFrom + Moved;

    internal TimeSpan Elapsed => _time.GetElapsedTime(_startedAt);

    public void Add(long bytes)
    {
        if (bytes > 0)
        {
            Moved += bytes;
            _meter.OnMoved(this, bytes);
        }
    }

    // Everything up to this offset is there.
    public void MoveTo(long position) => Add(position - Position);

    // Once, and whether the file has arrived whole or not.
    public void End(bool completed) => _meter.OnEnded(this, completed);
}
