using System.Text;
using Darkraise.Git.Log;

namespace Darkraise.Tests.Git;

public sealed class NulRecordReaderTests
{
    private sealed class TrickleStream(byte[] data, int chunk) : MemoryStream(data)
    {
        public override int Read(byte[] buffer, int offset, int count) => base.Read(buffer, offset, Math.Min(count, chunk));

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            base.ReadAsync(buffer[..Math.Min(buffer.Length, chunk)], cancellationToken);
    }

    private static async Task<List<string>> ReadAllAsync(MemoryStream stream)
    {
        var records = new List<string>();
        await foreach (var record in NulRecordReader.ReadAsync(stream))
            records.Add(Encoding.UTF8.GetString(record));
        return records;
    }

    [Fact]
    public async Task Terminated_records_are_split_on_nul()
    {
        var records = await ReadAllAsync(new MemoryStream("a\0bb\0ccc\0"u8.ToArray()));

        Assert.Equal(new[] { "a", "bb", "ccc" }, records);
    }

    [Fact]
    public async Task A_final_unterminated_record_is_returned()
    {
        var records = await ReadAllAsync(new MemoryStream("a\0tail"u8.ToArray()));

        Assert.Equal(new[] { "a", "tail" }, records);
    }

    [Fact]
    public async Task Records_spanning_reads_are_joined()
    {
        var records = await ReadAllAsync(new TrickleStream("first record\0second\0"u8.ToArray(), chunk: 3));

        Assert.Equal(new[] { "first record", "second" }, records);
    }

    [Fact]
    public async Task Empty_input_and_empty_records_yield_nothing()
    {
        Assert.Empty(await ReadAllAsync(new MemoryStream([])));
        Assert.Equal(new[] { "x" }, await ReadAllAsync(new MemoryStream("\0\0x\0"u8.ToArray())));
    }
}
