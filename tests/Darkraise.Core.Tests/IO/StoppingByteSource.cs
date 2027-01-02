using Darkraise.IO;

namespace Darkraise.Tests.IO;

/// <summary>A file whose reader is stopped while it reads.</summary>
internal sealed class StoppingByteSource(byte[] file) : IByteSource
{
    private readonly IByteSource _inner = ByteSource.FromMemory(file);
    private CancellationTokenSource? _stop;
    private int _left;

    public long Length => _inner.Length;

    internal bool IsClosed { get; private set; }

    /// <summary>Gives a token that is cancelled by the last of some reads, which still gives its bytes.</summary>
    internal CancellationToken StopAfter(int reads)
    {
        (_stop, _left) = (new CancellationTokenSource(), reads);
        return _stop.Token;
    }

    /// <summary>Opens a file again and again, stopped by a later read each time, until it is open before that.</summary>
    /// <returns>How often the opening was stopped.</returns>
    internal static int CountStops(byte[] file, Func<IByteSource, CancellationToken, IDisposable> open)
    {
        for (int stops = 0; ; stops++)
        {
            var source = new StoppingByteSource(file);
            CancellationToken token = source.StopAfter(stops + 1);
            try
            {
                open(source, token).Dispose();
                return stops;
            }
            catch (OperationCanceledException)
            {
                Assert.True(source.IsClosed);
            }
        }
    }

    public int ReadAt(long offset, Span<byte> destination)
    {
        if (--_left == 0)
            _stop?.Cancel();
        return _inner.ReadAt(offset, destination);
    }

    public void Dispose()
    {
        IsClosed = true;
        _inner.Dispose();
    }
}
