// Origin: https://sqlite.org/src/tree?ci=version-3.55.0 src/pager.c (hasHotJournal, readSuperJournal, pager_playback, zeroJournalHdr, syncJournal)
// Version: SQLite 3.55.0, adapted for Darkraise.Data.
// Licence: public domain (THIRD-PARTY-NOTICES.md).
using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers.Sqlite.Storage;

namespace Darkraise.Data.Drivers.Sqlite.Pager;

// The rollback journal (fileformat2 §4, atomiccommit.html; D5): a header padded to a sector, then records of a page
// number, the page's content before the transaction and a checksum. A header is written with its magic and record
// count zeroed, so the journal is not hot until SyncAsync has synced every record and only then written them; database
// pages are written after that. A spill starts a new segment with a header of its own. One instance per engine keeps the
// file open across transactions, except in DELETE mode, where the commit point deletes it.
[Experimental("DRDATA001")]
internal sealed class RollbackJournal(SqliteFileSystem fileSystem, string path, JournalMode mode, Action<string>? warning)
    : IDisposable
{
    public const int SectorSize = 512;
    public const int HeaderBytes = 28;
    public const uint AllRecords = 0xFFFFFFFF;
    private const int SuperJournalNameLimit = 4096;

    private static ReadOnlySpan<byte> Magic => [0xD9, 0xD5, 0x05, 0xF9, 0x20, 0xA1, 0x63, 0xD7];

    private SqliteFile? _file;
    private int _pageSize;
    private uint _originalPageCount;
    private long _headerOffset;
    private uint _segmentRecords;
    private uint _nonce;
    private uint _firstNonce;
    private long _end;

    // The file's length after this engine's last write; unknown once a write failed, which may have reached it in part.
    private long _length;
    private bool _lengthKnown;

    public string Path { get; } = path;

    public JournalMode Mode { get; } = mode;

    // A header has been written in this transaction; records may follow.
    public bool IsActive { get; private set; }

    public static long Align(long offset) => (offset + SectorSize - 1) / SectorSize * SectorSize;

    public static uint Checksum(uint nonce, ReadOnlySpan<byte> page)
    {
        uint sum = nonce;
        for (int i = page.Length - 200; i > 0; i -= 200)
            sum += page[i];
        return sum;
    }

    // Opens the journal for a transaction and writes its first header. A journal left from an earlier transaction is
    // truncated first in TRUNCATE and DELETE modes; in PERSIST mode its old content stays behind the new header, which
    // SyncAsync's guard keeps from being played back, unless it ends with a super-journal's name: that would still end
    // the file behind a shorter transaction, whose recovery would then take it for committed.
    public async ValueTask BeginAsync(int pageSize, uint originalPageCount, CancellationToken cancellationToken)
    {
        _file ??= await fileSystem.OpenAsync(Path, SqliteOpenMode.ReadWriteCreate, cancellationToken).ConfigureAwait(false);
        _length = await _file.GetLengthAsync(cancellationToken).ConfigureAwait(false);
        _lengthKnown = true;
        if (
            _length > 0
            && (
                Mode != JournalMode.Persist
                || (await ReadSuperJournalAsync(_file, _length, cancellationToken).ConfigureAwait(false)).Length > 0
            )
        )
        {
            await _file.TruncateAsync(0, cancellationToken).ConfigureAwait(false);
            _length = 0;
        }
        _pageSize = pageSize;
        _originalPageCount = originalPageCount;
        _headerOffset = 0;
        await WriteHeaderAsync(cancellationToken).ConfigureAwait(false);
        _firstNonce = _nonce;
        IsActive = true;
    }

    // Appends one page's original content and returns the record's offset.
    public async ValueTask<long> AppendAsync(uint page, ReadOnlyMemory<byte> content, CancellationToken cancellationToken)
    {
        byte[] record = new byte[content.Length + 8];
        BinaryPrimitives.WriteUInt32BigEndian(record, page);
        content.Span.CopyTo(record.AsSpan(4));
        BinaryPrimitives.WriteUInt32BigEndian(record.AsSpan(4 + content.Length), Checksum(_nonce, content.Span));
        long offset = _end;
        await WriteAsync(offset, record, cancellationToken).ConfigureAwait(false);
        _end += record.Length;
        _segmentRecords++;
        return offset;
    }

    public async ValueTask ReadPageAsync(long recordOffset, Memory<byte> page, CancellationToken cancellationToken)
    {
        int read = await ReadFullyAsync(_file!, recordOffset + 4, page, cancellationToken).ConfigureAwait(false);
        if (read != page.Length)
            throw new IOException("The rollback journal is shorter than its records.");
    }

    // Makes every record so far durable before any database page is written: the stale-header guard, a sync, the
    // segment's magic and record count, and a second sync. A segment with no record after the first needs none of it.
    // With newSegment, a new header follows for the records a spill's transaction writes next.
    public async ValueTask SyncAsync(bool newSegment, CancellationToken cancellationToken)
    {
        if (_segmentRecords == 0 && _headerOffset > 0)
            return;
        long next = Align(_end);
        if (_length >= next + Magic.Length)
        {
            byte[] slot = new byte[Magic.Length];
            int read = await ReadFullyAsync(_file!, next, slot, cancellationToken).ConfigureAwait(false);
            if (read == slot.Length && slot.AsSpan().SequenceEqual(Magic))
                await WriteAsync(next, new byte[Magic.Length], cancellationToken).ConfigureAwait(false);
        }
        await _file!.SyncAsync(cancellationToken).ConfigureAwait(false);
        byte[] header = new byte[Magic.Length + 4];
        Magic.CopyTo(header);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(Magic.Length), _segmentRecords);
        await WriteAsync(_headerOffset, header, cancellationToken).ConfigureAwait(false);
        await _file.SyncAsync(cancellationToken).ConfigureAwait(false);
        if (newSegment)
        {
            _headerOffset = next;
            await WriteHeaderAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    // The commit point (D5): one write per mode and a sync of the journal. In DELETE mode the file is deleted after
    // that, and a failed delete is only reported, since the zeroed header already makes the journal cold.
    public ValueTask FinalizeAsync(CancellationToken cancellationToken) =>
        FinalizeAsync(Mode == JournalMode.Truncate, cancellationToken);

    private async ValueTask FinalizeAsync(bool truncate, CancellationToken cancellationToken)
    {
        IsActive = false;
        if (truncate)
            await _file!.TruncateAsync(0, cancellationToken).ConfigureAwait(false);
        else
            await _file!.WriteAsync(0, new byte[HeaderBytes], cancellationToken).ConfigureAwait(false);
        await _file.SyncAsync(cancellationToken).ConfigureAwait(false);
        if (Mode == JournalMode.Delete)
            await DeleteFileAsync().ConfigureAwait(false);
    }

    // Empties a journal that belongs to no transaction of this database.
    public async ValueTask DiscardAsync(CancellationToken cancellationToken)
    {
        _file ??= await fileSystem.OpenAsync(Path, SqliteOpenMode.ReadWrite, cancellationToken).ConfigureAwait(false);
        await FinalizeAsync(truncate: true, cancellationToken).ConfigureAwait(false);
    }

    // D2, before a record is appended: the open file still starts with the header this transaction wrote. A process that
    // got in through dropped locks writes its own journal into the same file.
    public async ValueTask<bool> HasOwnHeaderAsync(CancellationToken cancellationToken) =>
        await HasNonceAsync(_file!, cancellationToken).ConfigureAwait(false);

    // D2: the journal path still names the file this transaction wrote, as long and with the nonce it wrote. A native
    // process that rolled a spilled journal back as hot truncated or deleted it.
    public async ValueTask<bool> IsUnchangedAsync(CancellationToken cancellationToken)
    {
        if (!_lengthKnown)
        {
            long length = await _file!.GetLengthAsync(cancellationToken).ConfigureAwait(false);
            if (length < _length)
                return false;
            _length = length;
            _lengthKnown = true;
        }
        try
        {
            using SqliteFile check = await fileSystem
                .OpenAsync(Path, SqliteOpenMode.ReadOnly, cancellationToken)
                .ConfigureAwait(false);
            if (await check.GetLengthAsync(cancellationToken).ConfigureAwait(false) != _length)
                return false;
            return await HasNonceAsync(check, cancellationToken).ConfigureAwait(false);
        }
        catch (FileNotFoundException)
        {
            return false;
        }
    }

    private async ValueTask<bool> HasNonceAsync(SqliteFile file, CancellationToken cancellationToken)
    {
        byte[] nonce = new byte[4];
        int read = await ReadFullyAsync(file, 12, nonce, cancellationToken).ConfigureAwait(false);
        return read == 4 && BinaryPrimitives.ReadUInt32BigEndian(nonce) == _firstNonce;
    }

    // A transaction ended without its journal: the next one begins anew.
    public void Abandon() => IsActive = false;

    public void Dispose()
    {
        _file?.Dispose();
        _file = null;
    }

    // SQLite's rule (pager.c hasHotJournal): the journal exists, is not empty and its first byte is not zero.
    public static async ValueTask<bool> IsHotAsync(
        SqliteFileSystem fileSystem,
        string journalPath,
        CancellationToken cancellationToken
    )
    {
        if (!fileSystem.Exists(journalPath))
            return false;
        try
        {
            using SqliteFile file = await fileSystem
                .OpenAsync(journalPath, SqliteOpenMode.ReadOnly, cancellationToken)
                .ConfigureAwait(false);
            byte[] first = new byte[1];
            return await file.ReadAsync(0, first, cancellationToken).ConfigureAwait(false) == 1 && first[0] != 0;
        }
        catch (FileNotFoundException)
        {
            return false;
        }
    }

    // Rolls a hot journal back into the database in D5's order: every valid segment's records written back (the first
    // record of each page only, pages past the first header's page count skipped), the database truncated to that page
    // count and synced, and only then the journal finalized by the mode's commit-point write and its sync, so a crash
    // inside leaves a journal that is still hot. A journal naming a super-journal that is gone or empty is finalized
    // without being played back. In every mode a journal that names one is truncated, as pager.c does: the name lies at
    // the file's end, where a later, shorter transaction would leave it behind its own records. Playback stops at the
    // first segment whose magic is wrong and at the first record whose page number or checksum is; a segment with the
    // right magic and an impossible header is malformed.
    public async ValueTask RecoverAsync(SqliteFile database, long lockOffset, CancellationToken cancellationToken)
    {
        _file ??= await fileSystem.OpenAsync(Path, SqliteOpenMode.ReadWrite, cancellationToken).ConfigureAwait(false);
        long length = await _file.GetLengthAsync(cancellationToken).ConfigureAwait(false);
        string superJournal = await ReadSuperJournalAsync(_file, length, cancellationToken).ConfigureAwait(false);
        if (superJournal.Length == 0 || fileSystem.SuperJournalPresent(superJournal))
            await PlayBackAsync(database, length, lockOffset, cancellationToken).ConfigureAwait(false);
        bool truncate = Mode == JournalMode.Truncate || superJournal.Length > 0;
        await FinalizeAsync(truncate, cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask PlayBackAsync(SqliteFile database, long length, long lockOffset, CancellationToken cancellationToken)
    {
        byte[] header = new byte[HeaderBytes];
        var done = new HashSet<uint>();
        long offset = 0;
        int pageSize = 0;
        uint pageCount = 0;
        bool stop = false;
        long databaseLength = await database.GetLengthAsync(cancellationToken).ConfigureAwait(false);
        while (!stop && offset + HeaderBytes <= length)
        {
            await ReadFullyAsync(_file!, offset, header, cancellationToken).ConfigureAwait(false);
            if (!header.AsSpan(0, Magic.Length).SequenceEqual(Magic))
                break;
            uint records = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(8));
            uint nonce = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(12));
            uint segmentPageCount = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(16));
            uint sector = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(20));
            uint segmentPageSize = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(24));
            if (sector is < 32 or > 65536 || !uint.IsPow2(sector))
                throw SqliteFormat.Malformed("a rollback journal header has an invalid sector size");
            if (segmentPageSize is < 512 or > 65536 || !uint.IsPow2(segmentPageSize))
                throw SqliteFormat.Malformed("a rollback journal header has an invalid page size");
            if (pageSize == 0)
            {
                pageSize = (int)segmentPageSize;
                pageCount = segmentPageCount;
                // Every page the transaction found is still in the file or was journaled before the file was cut, but
                // for the lock-byte page. Nothing else bounds the count, which bounds the offsets written below.
                long filePages = (databaseLength + pageSize - 1) / pageSize;
                if (pageCount > filePages + length / (pageSize + 8) + 1)
                    throw SqliteFormat.Malformed("a rollback journal header states more pages than the database can have had");
            }
            else if (segmentPageSize != pageSize)
            {
                throw SqliteFormat.Malformed("the rollback journal's headers disagree on the page size");
            }
            long recordSize = pageSize + 8;
            long start = offset + sector;
            if (records == AllRecords)
                records = (uint)Math.Max(0, (length - start) / recordSize);
            if (start + records * recordSize > length)
                throw SqliteFormat.Malformed("a rollback journal header counts more records than the journal holds");
            uint lockBytePage = (uint)(lockOffset / pageSize) + 1;
            byte[] record = new byte[recordSize];
            for (uint i = 0; i < records; i++)
            {
                await ReadFullyAsync(_file!, start + i * recordSize, record, cancellationToken).ConfigureAwait(false);
                uint page = BinaryPrimitives.ReadUInt32BigEndian(record);
                ReadOnlyMemory<byte> content = record.AsMemory(4, pageSize);
                uint checksum = BinaryPrimitives.ReadUInt32BigEndian(record.AsSpan(4 + pageSize));
                if (page == 0 || page == lockBytePage || checksum != Checksum(nonce, content.Span))
                {
                    stop = true;
                    break;
                }
                if (page <= pageCount && done.Add(page))
                {
                    await database.WriteAsync((long)(page - 1) * pageSize, content, cancellationToken).ConfigureAwait(false);
                }
            }
            offset = (start + records * recordSize + sector - 1) / sector * sector;
        }
        if (pageSize == 0)
            return;
        long size = (long)pageCount * pageSize;
        if (await database.GetLengthAsync(cancellationToken).ConfigureAwait(false) > size)
            await database.TruncateAsync(size, cancellationToken).ConfigureAwait(false);
        await database.SyncAsync(cancellationToken).ConfigureAwait(false);
    }

    // The super-journal record at the journal's end (pager.c readSuperJournal); empty when there is none or its
    // checksum does not match.
    private static async ValueTask<string> ReadSuperJournalAsync(
        SqliteFile file,
        long length,
        CancellationToken cancellationToken
    )
    {
        if (length < 16)
            return string.Empty;
        byte[] tail = new byte[16];
        await ReadFullyAsync(file, length - 16, tail, cancellationToken).ConfigureAwait(false);
        uint nameLength = BinaryPrimitives.ReadUInt32BigEndian(tail);
        uint checksum = BinaryPrimitives.ReadUInt32BigEndian(tail.AsSpan(4));
        if (nameLength == 0 || nameLength >= SuperJournalNameLimit || nameLength > length - 16)
            return string.Empty;
        if (!tail.AsSpan(8).SequenceEqual(Magic))
            return string.Empty;
        byte[] name = new byte[nameLength];
        await ReadFullyAsync(file, length - 16 - nameLength, name, cancellationToken).ConfigureAwait(false);
        foreach (byte b in name)
            checksum -= unchecked((uint)(sbyte)b);
        if (checksum != 0)
            return string.Empty;
        int end = Array.IndexOf(name, (byte)0);
        return System.Text.Encoding.UTF8.GetString(name, 0, end < 0 ? name.Length : end);
    }

    private async ValueTask DeleteFileAsync()
    {
        _file?.Dispose();
        _file = null;
        try
        {
            await fileSystem.DeleteAsync(Path, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            warning?.Invoke("The rollback journal could not be deleted after a commit; the next transaction truncates it.");
        }
    }

    private async ValueTask WriteHeaderAsync(CancellationToken cancellationToken)
    {
        _nonce = (uint)Random.Shared.NextInt64(0, 1L << 32);
        byte[] header = new byte[SectorSize];
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(12), _nonce);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(16), _originalPageCount);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(20), SectorSize);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(24), (uint)_pageSize);
        await WriteAsync(_headerOffset, header, cancellationToken).ConfigureAwait(false);
        _segmentRecords = 0;
        _end = _headerOffset + SectorSize;
    }

    private async ValueTask WriteAsync(long offset, ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken)
    {
        bool known = _lengthKnown;
        _lengthKnown = false;
        await _file!.WriteAsync(offset, bytes, cancellationToken).ConfigureAwait(false);
        _length = Math.Max(_length, offset + bytes.Length);
        _lengthKnown = known;
    }

    internal static async ValueTask<int> ReadFullyAsync(
        SqliteFile file,
        long offset,
        Memory<byte> buffer,
        CancellationToken cancellationToken
    )
    {
        int total = 0;
        while (total < buffer.Length)
        {
            int read = await file.ReadAsync(offset + total, buffer[total..], cancellationToken).ConfigureAwait(false);
            if (read == 0)
                break;
            total += read;
        }
        return total;
    }
}
