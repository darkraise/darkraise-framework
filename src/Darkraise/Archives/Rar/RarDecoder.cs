using Darkraise.Archives.Compression;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Archives.Rar;

/// <summary>
/// What the decoders of RAR 4 and RAR 5 share: the dictionary, which is a power of two, the filters that wait for their
/// data, and the output.
/// </summary>
internal abstract class RarDecoder
{
    /// <summary>What a decoder aims at in one go, so that the output stays in the cache of the processor.</summary>
    private const int Step = 1 << 16;

    /// <summary>More than one match can have.</summary>
    private const int Reserve = 1 << 13;

    private const int MaxFilters = 8192;
    private const int MaxFiltersOfPart = 16;

    private readonly Queue<RarFilter> _filters = [];
    private byte[] _filtered = [];
    private int _filteredAt;
    private long _flushed;
    private long _lastFilterStart;

    private protected RarDecoder(long window) => Window = GC.AllocateUninitializedArray<byte>((int)window);

    private protected byte[] Window { get; }

    /// <summary>How many bytes were written since the dictionary was empty.</summary>
    private protected long Position { get; set; }

    private protected long FileStart { get; private set; }

    /// <summary>Where the file ends that is decoded; far away when its length is not known.</summary>
    private protected long FileEnd { get; private set; }

    private protected bool IsEnded { get; set; }

    internal long WindowSize => Window.Length;

    /// <summary>Starts with the packed data of a file.</summary>
    /// <param name="input">The packed data.</param>
    /// <param name="length">The length of the file; null when it is not known.</param>
    /// <param name="isSolid">Whether it goes on with the dictionary of the file before it.</param>
    internal void Start(Stream input, long? length, bool isSolid)
    {
        if (!isSolid)
            Position = 0;
        FileStart = _flushed = _lastFilterStart = Position;
        FileEnd = length is null ? long.MaxValue : checked(Position + length.Value);
        IsEnded = false;
        _filters.Clear();
        _filtered = [];
        _filteredAt = 0;
        Begin(new ByteFeed(input), isSolid);
    }

    internal int Read(Span<byte> buffer)
    {
        while (!buffer.IsEmpty)
        {
            if (_filteredAt < _filtered.Length)
            {
                int count = Math.Min(buffer.Length, _filtered.Length - _filteredAt);
                _filtered.AsSpan(_filteredAt, count).CopyTo(buffer);
                _filteredAt += count;
                return count;
            }

            bool isWaiting = _filters.TryPeek(out RarFilter filter);
            long ready = (isWaiting ? Math.Min(Position, filter.Start) : Position) - _flushed;
            if (ready > 0)
            {
                int from = (int)(_flushed & (Window.Length - 1)),
                    count = (int)Math.Min(Math.Min(ready, buffer.Length), Window.Length - from);
                Window.AsSpan(from, count).CopyTo(buffer);
                _flushed += count;
                return count;
            }

            if (isWaiting && Position >= filter.End)
            {
                RunFilters(filter);
                continue;
            }

            if (Position == FileEnd || IsEnded)
            {
                if (isWaiting || (FileEnd != long.MaxValue && Position != FileEnd))
                    throw ByteFeed.Truncated();
                if (!IsEnded)
                    Finish();
                IsEnded = true;
                return 0;
            }

            long limit = Math.Min(_flushed + Window.Length - Reserve, FileEnd);
            Decode(Math.Min(limit, isWaiting ? Math.Max(filter.End, _flushed + Step) : _flushed + Step));
        }

        return 0;
    }

    private protected abstract void Begin(ByteFeed feed, bool isSolid);

    /// <summary>Decodes at least up to a position, or to the end of the data.</summary>
    private protected abstract void Decode(long limit);

    /// <summary>Reads what stands behind the last byte of a file.</summary>
    private protected virtual void Finish() { }

    private protected void AddFilter(RarFilter filter)
    {
        if (_filters.Count == MaxFilters)
            throw new LimitExceededException("The RAR data has too many filters at once.");
        if (filter.Start < _lastFilterStart || filter.Length > (Window.Length / 2) || filter.End > FileEnd)
            throw RarFilter.Damaged();
        _lastFilterStart = filter.Start;
        _filters.Enqueue(filter);
    }

    private protected void DropFilters() => _filters.Clear();

    private protected void CopyMatch(long distance, int length)
    {
        long position = Position;
        if (distance <= 0 || distance > position || distance > Window.Length)
            throw SlidingWindow.TooFar();
        if (length > FileEnd - position)
            throw TooLong();
        byte[] window = Window;
        int mask = window.Length - 1,
            to = (int)position & mask,
            from = (int)(position - distance) & mask;
        Position = position + length;
        if (distance >= length && to + length <= window.Length && from + length <= window.Length)
        {
            window.AsSpan(from, length).CopyTo(window.AsSpan(to));
            return;
        }

        for (; length > 0; length--)
        {
            window[to] = window[from];
            to = (to + 1) & mask;
            from = (from + 1) & mask;
        }
    }

    private protected static MalformedFileException TooLong() =>
        new("The packed data of the RAR archive holds more than the entry has.");

    // Filters of the same part work on each other's output.
    private void RunFilters(RarFilter filter)
    {
        byte[] data = new byte[filter.Length];
        int from = (int)(filter.Start & (Window.Length - 1)),
            first = Math.Min(data.Length, Window.Length - from);
        Window.AsSpan(from, first).CopyTo(data);
        Window.AsSpan(0, data.Length - first).CopyTo(data.AsSpan(first));
        long start = filter.Start;
        int length = filter.Length,
            count = 0;
        do
        {
            if (++count > MaxFiltersOfPart)
                throw new LimitExceededException("The RAR data has too many filters at one place.");
            data = filter.Run(data, start - FileStart);
            _filters.Dequeue();
        } while (_filters.TryPeek(out filter) && filter.Start == start && filter.Length == length);
        if (_filters.Count > 0 && filter.Start < start + length)
            throw RarFilter.Damaged();
        (_filtered, _filteredAt) = (data, 0);
        _flushed = start + length;
    }
}
