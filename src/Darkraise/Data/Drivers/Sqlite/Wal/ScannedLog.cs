using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers.Sqlite.Pager;
using Darkraise.Data.Drivers.Sqlite.Storage;

namespace Darkraise.Data.Drivers.Sqlite.Wal;

// What a log file holds (D7's recovery): the frames up to the last commit whose salts and running checksum are sound.
// Anything after that, and a file without a sound header, is no part of the database.
[Experimental("DRDATA001")]
internal sealed class ScannedLog
{
    private const int ReadBytes = 256 * 1024;

    private readonly SqliteFile _file;
    private readonly byte[] _headerBytes;

    private ScannedLog(SqliteFile file, byte[] headerBytes, WalHeader? header, bool verify)
    {
        _file = file;
        _headerBytes = headerBytes;
        Header = header;
        if (header is null)
            return;
        Index = new WalIndex(file, header, verify);
        Checksum = header.Checksum;
    }

    public WalHeader? Header { get; }

    public WalIndex? Index { get; }

    // The last commit's frame and the page count it states; zero when there is no commit.
    public uint Mark { get; private set; }

    public uint PageCount { get; private set; }

    // Sound frames without a commit follow the last one.
    public bool HasUncommittedFrames { get; private set; }

    // The running checksum the last commit's frame ends with.
    public WalChecksum Checksum { get; private set; }

    public static async ValueTask<ScannedLog> ReadAsync(SqliteFile file, bool verify, CancellationToken cancellationToken)
    {
        byte[] bytes = await ReadHeaderAsync(file, cancellationToken).ConfigureAwait(false);
        var log = new ScannedLog(file, bytes, WalHeader.TryParse(bytes, out WalHeader? header) ? header : null, verify);
        await log.ContinueAsync(cancellationToken).ConfigureAwait(false);
        return log;
    }

    // The header's bytes as the file holds them, fewer when it is shorter.
    public static async ValueTask<byte[]> ReadHeaderAsync(SqliteFile file, CancellationToken cancellationToken)
    {
        byte[] bytes = new byte[WalHeader.Size];
        int read = await RollbackJournal.ReadFullyAsync(file, 0, bytes, cancellationToken).ConfigureAwait(false);
        return bytes[..read];
    }

    public bool HasHeader(ReadOnlySpan<byte> bytes) => bytes.SequenceEqual(_headerBytes);

    // Whether the file still reaches the last commit's frame.
    public bool Fits(long length) => Mark == 0 || length >= WalFrame.Offset(Mark + 1, Header!.PageSize);

    // Reads on after the last commit; true when the file now holds another one.
    public async ValueTask<bool> ContinueAsync(CancellationToken cancellationToken)
    {
        if (Header is not { } header || !await FollowsAsync(header, cancellationToken).ConfigureAwait(false))
            return false;
        int size = WalFrame.Size(header.PageSize);
        byte[] buffer = new byte[Math.Max(1, ReadBytes / size) * size];
        long offset = WalFrame.Offset(Mark + 1, header.PageSize);
        WalChecksum running = Checksum;
        var pages = new List<uint>();
        bool found = false;
        while (true)
        {
            int read = await RollbackJournal.ReadFullyAsync(_file, offset, buffer, cancellationToken).ConfigureAwait(false);
            for (int at = 0; at + size <= read; at += size)
            {
                if (!WalFrame.TryRead(buffer.AsSpan(at, size), header, ref running, out uint page, out uint commitPageCount))
                    return found;
                pages.Add(page);
                HasUncommittedFrames = commitPageCount == 0;
                if (HasUncommittedFrames)
                    continue;
                foreach (uint added in pages)
                    Index!.Add(added);
                Mark += (uint)pages.Count;
                pages.Clear();
                PageCount = commitPageCount;
                Checksum = running;
                found = true;
            }
            if (read < buffer.Length)
                return found;
            offset += read;
        }
    }

    // Whether a frame of this run follows the last commit, so that an unchanged log costs one small read.
    private async ValueTask<bool> FollowsAsync(WalHeader header, CancellationToken cancellationToken)
    {
        byte[] next = new byte[WalFrame.HeaderSize];
        long offset = WalFrame.Offset(Mark + 1, header.PageSize);
        int read = await RollbackJournal.ReadFullyAsync(_file, offset, next, cancellationToken).ConfigureAwait(false);
        return read == next.Length && WalFrame.HasSalts(next, header);
    }
}
