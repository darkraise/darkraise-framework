namespace Darkraise.Web.Networking;

/// <summary>
/// The connections of a network that are open or being made. One more than the limit closes another: the one that has been
/// quiet the longest, of the site that has the most of them, so that a page which opens many loses its own.
/// </summary>
internal sealed class PageConnections(TimeProvider time, int most)
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, HashSet<PageConnection>> _bySite = new(StringComparer.Ordinal);
    private int _count;

    public PageConnection Add(string site)
    {
        var added = new PageConnection(this, site, time);
        PageConnection? surplus = null;
        lock (_gate)
        {
            if (!_bySite.TryGetValue(site, out HashSet<PageConnection>? own))
                _bySite[site] = own = [];
            own.Add(added);
            if (++_count > most)
                surplus = _bySite
                    .Values.MaxBy(all => all == own ? all.Count - 1 : all.Count)!
                    .Where(one => one != added)
                    .MinBy(static one => one.Used);
        }
        surplus?.Dispose();
        return added;
    }

    public void Remove(PageConnection connection)
    {
        lock (_gate)
        {
            if (!_bySite.TryGetValue(connection.Site, out HashSet<PageConnection>? own) || !own.Remove(connection))
                return;
            _count--;
            if (own.Count == 0)
                _bySite.Remove(connection.Site);
        }
    }
}

/// <summary>A connection to a server, from the moment its server is looked for.</summary>
internal sealed class PageConnection(PageConnections all, string site, TimeProvider time) : Stream
{
    // Cancelled and never disposed: a dial may still look at it.
    private readonly CancellationTokenSource _end = new();
    private Stream? _stream;
    private string? _silentServer;
    private TimeSpan _patience;
    private long _used = time.GetTimestamp();

    public string Site => site;

    /// <summary>Gets when something last went over the connection, on the network's clock.</summary>
    public long Used => Interlocked.Read(ref _used);

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => true;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    private Stream Inner => _stream ?? throw new InvalidOperationException("The connection is not made yet.");

    /// <summary>Makes the connection.</summary>
    /// <param name="server">The server's name, for a failure.</param>
    /// <param name="dial">Connects.</param>
    /// <param name="cancellationToken">Ends it.</param>
    /// <exception cref="PageNetworkException">There is no connection.</exception>
    public async Task OpenAsync(string server, Func<CancellationToken, Task<Stream>> dial, CancellationToken cancellationToken)
    {
        using var either = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _end.Token);
        try
        {
            _stream = await dial(either.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw PageFault.Unreachable(server);
        }
        if (_end.IsCancellationRequested)
        {
            await _stream.DisposeAsync().ConfigureAwait(false);
            throw PageFault.Unreachable(server);
        }
    }

    /// <summary>Ends the first read when nothing comes for this long: a server that takes connections and makes none secure.</summary>
    public void LimitFirstRead(string server, TimeSpan patience) => (_silentServer, _patience) = (server, patience);

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        int read = _silentServer is { } server
            ? await ReadFirstAsync(server, buffer, cancellationToken).ConfigureAwait(false)
            : await Inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
        Touch();
        return read;
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override int Read(byte[] buffer, int offset, int count) => Inner.Read(buffer, offset, count);

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        Touch();
        return Inner.WriteAsync(buffer, cancellationToken);
    }

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override void Write(byte[] buffer, int offset, int count) => Inner.Write(buffer, offset, count);

    public override Task FlushAsync(CancellationToken cancellationToken) => Inner.FlushAsync(cancellationToken);

    public override void Flush() => Inner.Flush();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            all.Remove(this);
            _end.Cancel();
            _stream?.Dispose();
        }
        base.Dispose(disposing);
    }

    private async Task<int> ReadFirstAsync(string server, Memory<byte> buffer, CancellationToken cancellationToken)
    {
        using var limit = new CancellationTokenSource(_patience, time);
        using var either = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, limit.Token);
        try
        {
            int read = await Inner.ReadAsync(buffer, either.Token).ConfigureAwait(false);
            _silentServer = null;
            return read;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw PageFault.TimedOut(server);
        }
    }

    private void Touch() => Interlocked.Exchange(ref _used, time.GetTimestamp());
}
