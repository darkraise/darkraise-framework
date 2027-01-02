using System.Runtime.ExceptionServices;
using Darkraise.Archives.Compression;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Archives.Reading;

/// <summary>What one entry may cost: how many bytes a decoder may give for it, and what ends the work.</summary>
internal sealed class WorkBudget(long max, CancellationToken cancellationToken = default)
{
    private CancellationToken _cancellationToken = cancellationToken;

    internal long Max => max;

    /// <summary>Counts the entries; a stream starts anew with each.</summary>
    internal int Turn { get; private set; }

    internal void Renew(CancellationToken cancellationToken)
    {
        Turn++;
        _cancellationToken = cancellationToken;
    }

    internal void ThrowIfCancelled() => _cancellationToken.ThrowIfCancellationRequested();

    internal LimitExceededException Exceeded() => new($"More than {max} bytes would have to be decoded for one entry.");
}

/// <summary>What one decoder gives to the next one, which may take any amount of it without giving anything.</summary>
internal sealed class CountedStream(Stream input, WorkBudget budget) : DecodingStream
{
    private long _count;
    private int _turn;

    public override int Read(Span<byte> buffer)
    {
        if (_turn != budget.Turn)
            (_turn, _count) = (budget.Turn, 0);
        int read = input.Read(buffer);
        _count += read;
        return _count <= budget.Max ? read : throw budget.Exceeded();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            input.Dispose();
        base.Dispose(disposing);
    }
}

/// <summary>
/// A stream of several entries that is not read on after an error: a decoder that failed would give other bytes for the
/// entries behind it than one that starts anew.
/// </summary>
internal sealed class RunStream(Stream input) : DecodingStream
{
    private ExceptionDispatchInfo? _error;

    /// <summary>Whether another try can give something else, because it was no fault of the data.</summary>
    internal bool IsLost =>
        _error?.SourceException is not (null or MalformedFileException or InvalidDataException or EndOfStreamException);

    public override int Read(Span<byte> buffer)
    {
        _error?.Throw();
        try
        {
            return input.Read(buffer);
        }
        catch (Exception error)
        {
            _error = ExceptionDispatchInfo.Capture(error);
            throw;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            input.Dispose();
        base.Dispose(disposing);
    }
}
