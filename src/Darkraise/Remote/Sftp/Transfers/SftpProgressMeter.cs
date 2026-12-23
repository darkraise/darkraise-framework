using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Sftp.Transfers;

// Tells the application how far a call is. The files of a tree move at the same time and all of them come here, so they are
// counted without a lock and reported under one, by one call at a time.
[Experimental("DRREMOTE001")]
internal sealed class SftpProgressMeter(IProgress<SftpProgress>? progress, TimeProvider time)
{
    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(100);

    private long _totalBytes;

    // It is held while the application is told, which is what makes that one call at a time. Nothing else takes it, and only the
    // end of a file waits for it, so an application that is slow to take a report holds up no more than the files that end.
    private readonly Lock _gate = new();
    private int _filesCompleted;
    private long? _reportedAt;

    // The application is being told, and by which file there is more to tell then. One that cancels the transfer in its handler ends
    // files on that very thread, which the lock lets in again.
    private bool _isReporting;
    private SftpFileMeter? _next;

    // `length` is null when nobody knows it. `resumedFrom` is what an earlier call had moved, which does not count for this one.
    public SftpFileMeter Begin(string path, long? length, long resumedFrom) => new(this, time, path, length, resumedFrom);

    internal void OnMoved(SftpFileMeter file, long bytes)
    {
        Interlocked.Add(ref _totalBytes, bytes);
        if (progress is null || !_gate.TryEnter())
        {
            return;
        }

        try
        {
            if (_reportedAt is not { } last || time.GetElapsedTime(last) >= Interval)
            {
                Report(file);
            }
        }
        finally
        {
            _gate.Exit();
        }
    }

    internal void OnEnded(SftpFileMeter file, bool completed)
    {
        if (progress is null)
        {
            return;
        }

        lock (_gate)
        {
            if (completed)
            {
                _filesCompleted++;
            }

            Report(file);
        }
    }

    private void Report(SftpFileMeter file)
    {
        _next = file;
        if (_isReporting)
        {
            return;
        }

        _isReporting = true;
        while (_next is { } next)
        {
            _next = null;
            Tell(next);
        }

        _isReporting = false;
    }

    // A failure of the application's own handler ends no transfer.
    private void Tell(SftpFileMeter file)
    {
        _reportedAt = time.GetTimestamp();
        var report = new SftpProgress(file.Path)
        {
            FileBytes = file.Position,
            FileLength = file.Length,
            FilesCompleted = _filesCompleted,
            BytesTransferred = Interlocked.Read(ref _totalBytes),
        };
        try
        {
            progress!.Report(report);
        }
        catch (Exception) { }
    }
}
