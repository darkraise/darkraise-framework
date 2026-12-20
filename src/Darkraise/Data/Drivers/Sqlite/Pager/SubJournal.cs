using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers.Sqlite.Storage;

namespace Darkraise.Data.Drivers.Sqlite.Pager;

// Savepoints' record of a page's content before its first change inside them (D6): in memory up to the budget, then in a
// temporary file of fixed-size records (page number, content).
[Experimental("DRDATA001")]
internal sealed class SubJournal(SqliteFileSystem fileSystem, int pageSize, long memoryBytes) : IDisposable
{
    private List<(uint Page, byte[] Content)>? _memory = [];
    private SqliteFile? _file;

    public int Count { get; private set; }

    private long RecordSize => pageSize + 4;

    public async ValueTask AppendAsync(uint page, ReadOnlyMemory<byte> content, CancellationToken cancellationToken)
    {
        if (_memory is not null && (long)(Count + 1) * pageSize > memoryBytes)
        {
            _file = await fileSystem.OpenTemporaryAsync(cancellationToken).ConfigureAwait(false);
            List<(uint Page, byte[] Content)> records = _memory;
            _memory = null;
            for (int i = 0; i < Count; i++)
                await WriteAsync(i, records[i].Page, records[i].Content, cancellationToken).ConfigureAwait(false);
        }
        if (_memory is not null)
            _memory.Add((page, content.ToArray()));
        else
            await WriteAsync(Count, page, content, cancellationToken).ConfigureAwait(false);
        Count++;
    }

    public async ValueTask<(uint Page, byte[] Content)> ReadAsync(int index, CancellationToken cancellationToken)
    {
        if (_memory is not null)
        {
            (uint page, byte[] content) = _memory[index];
            return (page, content.ToArray());
        }
        byte[] record = new byte[RecordSize];
        int read = await RollbackJournal
            .ReadFullyAsync(_file!, index * RecordSize, record, cancellationToken)
            .ConfigureAwait(false);
        if (read != record.Length)
            throw new IOException("The sub-journal is shorter than its records.");
        return (BinaryPrimitives.ReadUInt32BigEndian(record), record[4..]);
    }

    public void Truncate(int count)
    {
        _memory?.RemoveRange(count, Count - count);
        Count = count;
    }

    public void Dispose()
    {
        _file?.Dispose();
        _file = null;
    }

    private async ValueTask WriteAsync(int index, uint page, ReadOnlyMemory<byte> content, CancellationToken cancellationToken)
    {
        byte[] record = new byte[RecordSize];
        BinaryPrimitives.WriteUInt32BigEndian(record, page);
        content.Span.CopyTo(record.AsSpan(4));
        await _file!.WriteAsync(index * RecordSize, record, cancellationToken).ConfigureAwait(false);
    }
}
