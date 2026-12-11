using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers.Postgres.Protocol;

namespace Darkraise.Data.Drivers.Postgres;

// Sends a connection's pipelines through the shared bounded send, reading ahead no further than the pipeline's last
// ReadyForQuery.
[Experimental("DRDATA001")]
internal sealed class WritePump(Stream stream, MessageReader reader, PostgresSourceOptions options, Action abandon)
{
    private readonly BoundedSend _send = new(stream, options.WriteObserver, abandon);

    // expectedReady is the number of ReadyForQuery messages the pipeline's answer ends with; 0 reads nothing ahead. A
    // timeout of Timeout.InfiniteTimeSpan is none.
    public ValueTask SendAsync(
        ReadOnlyMemory<byte> bytes,
        int expectedReady,
        TimeSpan timeout,
        CancellationToken cancellationToken
    ) => _send.SendAsync(bytes, new ReadyCount(reader, expectedReady), timeout, cancellationToken);

    private readonly struct ReadyCount(MessageReader reader, int expectedReady) : IPipelineReadAhead
    {
        public bool ReadsAhead => expectedReady > 0;

        public bool Done => reader.ReadyAhead >= expectedReady || !reader.CanReadAhead;

        public void Begin() => reader.BeginReadAhead();

        public ValueTask<int> ReadAheadAsync() => reader.ReadAheadAsync();

        public void Adopt(Task<int> read) => reader.Adopt(read);
    }
}
