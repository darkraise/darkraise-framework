using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers.Sqlite.Pager;
using Darkraise.Data.Drivers.Sqlite.Storage;

namespace Darkraise.Data.Drivers.Sqlite.Wal;

// The frames of one run of the log, from its header to its restart, and which of them hold each page. Readers look
// frames up to their own mark while the one writer appends, so what it appends stays unseen until a commit moves the
// mark later readers take. A read-only engine verifies each frame it reads (D3): a native process may restart the log
// under it.
[Experimental("DRDATA001")]
internal sealed class WalIndex(SqliteFile file, WalHeader header, bool verify)
{
    private readonly Lock _gate = new();
    private readonly List<uint> _pages = [];
    private readonly Dictionary<uint, List<uint>> _frames = [];

    // The newest frame holding the page at or before the mark; zero when there is none.
    public uint Find(uint page, uint mark)
    {
        lock (_gate)
        {
            if (!_frames.TryGetValue(page, out List<uint>? frames))
                return 0;
            if (frames[^1] <= mark)
                return frames[^1];
            int index = frames.BinarySearch(mark);
            if (index < 0)
                index = ~index - 1;
            return index < 0 ? 0 : frames[index];
        }
    }

    // The next frame holds the page.
    public void Add(uint page)
    {
        lock (_gate)
        {
            _pages.Add(page);
            if (!_frames.TryGetValue(page, out List<uint>? frames))
                _frames[page] = frames = [];
            frames.Add((uint)_pages.Count);
        }
    }

    public void RemoveAfter(uint frame)
    {
        lock (_gate)
        {
            for (int last = _pages.Count; last > frame; last--)
            {
                List<uint> frames = _frames[_pages[last - 1]];
                frames.RemoveAt(frames.Count - 1);
                if (frames.Count == 0)
                    _frames.Remove(_pages[last - 1]);
                _pages.RemoveAt(last - 1);
            }
        }
    }

    // Each page the frames after `after` and up to `through` hold, with its newest frame there, in page order.
    public List<(uint Page, uint Frame)> Newest(uint after, uint through)
    {
        var newest = new List<(uint Page, uint Frame)>();
        var seen = new HashSet<uint>();
        lock (_gate)
        {
            for (uint frame = through; frame > after; frame--)
            {
                uint page = _pages[(int)frame - 1];
                if (seen.Add(page))
                    newest.Add((page, frame));
            }
        }
        newest.Sort();
        return newest;
    }

    // The frame's header is read after its page: a native writer that restarted the log writes a frame's header first,
    // so an old header here means the page read before it is the old one too.
    public async ValueTask<byte[]> ReadAsync(uint frame, uint page, CancellationToken cancellationToken)
    {
        byte[] content = new byte[header.PageSize];
        long offset = WalFrame.Offset(frame, header.PageSize);
        int read = await RollbackJournal
            .ReadFullyAsync(file, offset + WalFrame.HeaderSize, content, cancellationToken)
            .ConfigureAwait(false);
        if (!verify)
            return read == content.Length ? content : throw new IOException("The write-ahead log is shorter than its frames.");
        byte[] bytes = new byte[WalFrame.HeaderSize];
        int headerRead = await RollbackJournal.ReadFullyAsync(file, offset, bytes, cancellationToken).ConfigureAwait(false);
        bool same =
            read == content.Length
            && headerRead == bytes.Length
            && BinaryPrimitives.ReadUInt32BigEndian(bytes) == page
            && WalFrame.HasSalts(bytes, header);
        return same ? content : throw StorageErrors.LogOverwritten();
    }
}
