using System.Diagnostics;
using System.Reflection;
using System.Text;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Postgres;

namespace Darkraise.Tests.Data.Drivers.Postgres;

public sealed class ReaderTests
{
    private const int Int4 = 23;
    private const int Int8 = 20;
    private const int Text = 25;

    [Fact]
    public async Task Decodes_int4_int8_and_text_from_scripted_rows()
    {
        byte[] answer = Backend.Join(
            Prologue(("a", Int4, 4), ("b", Int8, 8), ("c", Text, -1)),
            Row(Backend.Int32(7), Int64Bytes(9_000_000_000), Encoding.UTF8.GetBytes("é")),
            Row(Backend.Int32(8), Int64Bytes(1), Encoding.UTF8.GetBytes("x")),
            Complete("SELECT 2")
        );
        int writes = 0;
        await using PostgresConnection connection = Connect(answer, () => writes++, out ScriptedStream stream);

        await using RowReader reader = await connection.CreateCommand("SELECT a, b, c FROM t").ExecuteReaderAsync();
        Assert.Equal(3, reader.FieldCount);
        Assert.Equal(-1, reader.RecordsAffected);
        Assert.True(await reader.ReadAsync());
        Assert.Equal(7, reader.GetInt32(0));
        Assert.Equal(9_000_000_000, reader.GetInt64(1));
        Assert.Equal("é", reader.GetString(2));
        Assert.Equal(7L, reader.GetInt64(0));
        Assert.True(await reader.ReadAsync());
        Assert.Equal(8, reader.GetInt32(0));
        Assert.False(await reader.ReadAsync());
        Assert.Equal(2, reader.RecordsAffected);
        Assert.Equal(0, reader.LastInsertId);
        Assert.False(await reader.NextResultAsync());

        Assert.Equal(1, writes);
        Assert.Equal((byte)'P', stream.Written[0]);
    }

    // xid, the type of the system column xmin, is an unsigned 32-bit integer in binary.
    [Fact]
    public async Task Reads_xid_as_an_unsigned_integer()
    {
        const int Xid = 28;
        byte[] version = new byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(version, 4_000_000_000);
        byte[] answer = Backend.Join(Prologue(("xmin", Xid, 4)), Row(version), Complete("SELECT 1"));
        await using PostgresConnection connection = Connect(answer, () => { }, out _);

        await using RowReader reader = await connection.CreateCommand("SELECT xmin FROM t").ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.Equal(4_000_000_000L, reader.GetInt64(0));
        InvalidCastException narrow = Assert.Throws<InvalidCastException>(() => reader.GetInt32(0));
        Assert.Equal("Column xmin (xid) holds a value that the type GetInt32 returns cannot hold.", narrow.Message);
    }

    [Fact]
    public async Task Getter_mismatches_and_nulls_throw_invalid_cast()
    {
        byte[] answer = Backend.Join(
            Prologue(("a", Int4, 4), ("b", Int4, 4)),
            Row(Backend.Int32(70000), null),
            Complete("SELECT 1")
        );
        await using PostgresConnection connection = Connect(answer, null, out _);
        await using RowReader reader = await connection.CreateCommand("SELECT a, b FROM t").ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());

        var mismatch = Assert.Throws<InvalidCastException>(() => reader.GetString(0));
        Assert.Contains("Column a has", mismatch.Message, StringComparison.Ordinal);
        Assert.Contains("int4", mismatch.Message, StringComparison.Ordinal);
        Assert.Contains("GetString", mismatch.Message, StringComparison.Ordinal);
        Assert.True(reader.IsNull(1));
        var nullRead = Assert.Throws<InvalidCastException>(() => reader.GetInt32(1));
        Assert.Contains("Column b (int4)", nullRead.Message, StringComparison.Ordinal);
        Assert.Contains("GetInt32", nullRead.Message, StringComparison.Ordinal);
        var range = Assert.Throws<InvalidCastException>(() => reader.GetInt16(0));
        Assert.DoesNotContain("70000", range.Message, StringComparison.Ordinal);
        Assert.Equal(70000, reader.GetInt32(0));
    }

    [Fact]
    public async Task Starting_a_command_while_a_reader_is_open_throws()
    {
        await using PostgresConnection connection = Connect(
            Backend.Join(Prologue(("a", Int4, 4)), Row(Backend.Int32(1)), Complete("SELECT 1")),
            null,
            out _
        );
        await using RowReader reader = await connection.CreateCommand("SELECT 1").ExecuteReaderAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            connection.CreateCommand("SELECT 2").ExecuteReaderAsync().AsTask()
        );
    }

    internal static bool IsDebugBuild =>
        typeof(DatabaseSource).Assembly.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled == true;

    [Fact]
    public async Task Reading_rows_allocates_nothing_per_row()
    {
        Assert.SkipWhen(
            IsDebugBuild,
            "Per-row allocation is measured in Release: run tools/test.sh --project core -c Release Reading_rows_allocates"
        );
        const int rows = 1000;
        byte[][] parts = new byte[rows + 2][];
        parts[0] = Prologue(("a", Int4, 4), ("b", Int4, 4), ("c", Int4, 4));
        for (int i = 0; i < rows; i++)
        {
            parts[i + 1] = Row(Backend.Int32(i), Backend.Int32(i + 1), Backend.Int32(i + 2));
        }

        parts[^1] = Complete("SELECT 1000");
        var stream = new ScriptedStream(Backend.Join(parts), maxRead: 4096);
        await using PostgresConnection connection = PostgresConnection.ForStream(stream, Options(null));
        await using RowReader reader = await connection.CreateCommand("SELECT a, b, c FROM t").ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        long sum = reader.GetInt32(0) + reader.GetInt32(1) + reader.GetInt32(2);

        long before = GC.GetAllocatedBytesForCurrentThread();
        int read = 1;
        while (await reader.ReadAsync())
        {
            sum += reader.GetInt32(0) + reader.GetInt32(1) + reader.GetInt32(2);
            read++;
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(rows, read);
        Assert.Equal(3L * rows * (rows + 1) / 2, sum);
        Assert.Equal(0, allocated);
    }

    [Fact]
    public async Task Disposing_a_fully_read_reader_allocates_nothing()
    {
        Assert.SkipWhen(
            IsDebugBuild,
            "Allocation is measured in Release: run tools/test.sh --project core -c Release Disposing_a_fully_read_reader_allocates_nothing"
        );
        // The ReadyForQuery of each command arrives in the same chunk as its CommandComplete.
        byte[] answer = Backend.Join(Prologue(("a", Int4, 4)), Row(Backend.Int32(1)), Complete("SELECT 1"));
        await using PostgresConnection connection = Connect(Backend.Join(answer, answer), null, out _);
        await using (RowReader warm = await connection.CreateCommand("SELECT a FROM t").ExecuteReaderAsync())
        {
            while (await warm.ReadAsync()) { }
        }

        // Another text, so the second command is not prepared and its answer is the first one's.
        RowReader reader = await connection.CreateCommand("SELECT a FROM u").ExecuteReaderAsync();
        while (await reader.ReadAsync()) { }

        long before = GC.GetAllocatedBytesForCurrentThread();
        await reader.DisposeAsync();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(0, allocated);
        Assert.False(connection.IsBroken);
    }

    [Fact]
    public async Task Strings_are_strict_both_ways()
    {
        int writes = 0;
        await using PostgresConnection connection = Connect(
            Backend.Join(Prologue(("c", Text, -1)), Row(new byte[] { 0xC3, 0x28 }), Complete("SELECT 1")),
            () => writes++,
            out _
        );
        DatabaseCommand bad = connection.CreateCommand("SELECT $1");
        string loneSurrogate = "a" + (char)0xD800;
        Assert.Throws<ArgumentException>(() => bad.Parameters.Add(loneSurrogate));
        Assert.Equal(0, writes);

        await using RowReader reader = await connection.CreateCommand("SELECT c FROM t").ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.Throws<DatabaseProtocolException>(() => reader.GetString(0));
    }

    [Fact]
    public async Task A_server_error_leaves_the_connection_ready()
    {
        byte[] failed = Backend.Join(
            Backend.Message('E', Backend.Fields(('S', "ERROR"), ('V', "ERROR"), ('C', "42P01"), ('M', "no such table"))),
            Backend.Message('Z', [(byte)'I'])
        );
        byte[] answer = Backend.Join(failed, Prologue(("a", Int4, 4)), Row(Backend.Int32(5)), Complete("SELECT 1"));
        await using PostgresConnection connection = Connect(answer, null, out _);

        var error = await Assert.ThrowsAsync<DatabaseServerException>(() =>
            connection.CreateCommand("SELECT * FROM missing").ExecuteReaderAsync().AsTask()
        );
        Assert.Equal("42P01", error.SqlState);
        Assert.False(error.IsTransient);
        Assert.Null(error.Detail);
        DatabaseCommand next = connection.CreateCommand("SELECT 5");
        await using RowReader reader = await next.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.Equal(5, reader.GetInt32(0));
    }

    [Fact]
    public async Task Dispose_throws_a_server_error_read_after_every_result()
    {
        byte[] answer = Backend.Join(
            Prologue(("id", Int4, 4)),
            Row(Backend.Int32(1)),
            Backend.Message('C', Backend.CString("INSERT 0 1")),
            Backend.Message('E', Backend.Fields(('S', "ERROR"), ('V', "ERROR"), ('C', "23505"), ('M', "duplicate key"))),
            Backend.Message('Z', [(byte)'I']),
            Prologue(("a", Int4, 4)),
            Row(Backend.Int32(5)),
            Complete("SELECT 1")
        );
        await using PostgresConnection connection = Connect(answer, null, out _);
        RowReader reader = await connection.CreateCommand("INSERT INTO t VALUES (1) RETURNING id").ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.False(await reader.ReadAsync());

        var error = await Assert.ThrowsAsync<DatabaseServerException>(() => reader.DisposeAsync().AsTask());

        Assert.Equal("23505", error.SqlState);
        await using RowReader next = await connection.CreateCommand("SELECT 5").ExecuteReaderAsync();
        Assert.True(await next.ReadAsync());
        Assert.Equal(5, next.GetInt32(0));
    }

    [Fact]
    public async Task Next_result_surfaces_the_statements_end_error()
    {
        byte[] answer = Backend.Join(
            Prologue(("id", Int4, 4)),
            Row(Backend.Int32(1)),
            Backend.Message('C', Backend.CString("INSERT 0 1")),
            Backend.Message('E', Backend.Fields(('S', "ERROR"), ('V', "ERROR"), ('C', "23505"), ('M', "duplicate key"))),
            Backend.Message('Z', [(byte)'I'])
        );
        await using PostgresConnection connection = Connect(answer, null, out _);
        RowReader reader = await connection.CreateCommand("INSERT INTO t VALUES (1) RETURNING id").ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.False(await reader.ReadAsync());

        var error = await Assert.ThrowsAsync<DatabaseServerException>(() => reader.NextResultAsync().AsTask());

        Assert.Equal("23505", error.SqlState);
        await reader.DisposeAsync();
        Assert.False(connection.IsBroken);
    }

    [Fact]
    public async Task Dispose_does_not_throw_a_server_error_in_an_abandoned_result()
    {
        byte[] answer = Backend.Join(
            Prologue(("id", Int4, 4)),
            Row(Backend.Int32(1)),
            Row(Backend.Int32(2)),
            Backend.Message('E', Backend.Fields(('S', "ERROR"), ('V', "ERROR"), ('C', "22012"), ('M', "division by zero"))),
            Backend.Message('Z', [(byte)'I'])
        );
        await using PostgresConnection connection = Connect(answer, null, out _);
        RowReader reader = await connection.CreateCommand("SELECT 1 / (2 - id) FROM t").ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());

        await reader.DisposeAsync();

        Assert.False(connection.IsBroken);
    }

    [Fact]
    public async Task A_drain_that_fails_unexpectedly_breaks_the_connection()
    {
        byte[] answer = Backend.Join(
            Prologue(("id", Int4, 4)),
            Row(Backend.Int32(1)),
            Row(Backend.Int32(2)),
            Complete("SELECT 2")
        );
        // One byte per read: the drain's next message is never buffered whole, so it creates its source at once.
        await using PostgresConnection connection = PostgresConnection.ForStream(
            ScriptedStream.OneByteReads(answer),
            Options(null)
        );
        RowReader reader = await connection.CreateCommand("SELECT id FROM t").ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        // Validate refuses this value; set behind its back, CancelAfter throws before the drain reads anything.
        connection.Options.CancellationTimeout = TimeSpan.FromDays(60);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => reader.DisposeAsync().AsTask());

        Assert.True(connection.IsBroken);
    }

    [Theory]
    [InlineData("bytes")]
    [InlineData("time")]
    public async Task A_drain_past_its_bound_cancels_a_result_that_never_waits(string bound)
    {
        const int Cap = 64 * 1024;
        const int Slack = 64 * 1024;
        // Past the cap the stream holds back, so the byte case drains no more than this unless the cancel came late.
        var stream = new EndlessResultStream(
            Backend.Join(Prologue(("id", Int4, 4)), Row(Backend.Int32(1))),
            Row(Backend.Int32(2)),
            blockAfter: bound == "bytes" ? Cap + Slack : long.MaxValue
        );
        PostgresSourceOptions options = Options(null);
        options.Limits = new DatabaseLimits { MaxDrainBytes = bound == "bytes" ? Cap : int.MaxValue };
        options.CancellationTimeout = bound == "bytes" ? TimeSpan.FromSeconds(30) : TimeSpan.FromMilliseconds(300);
        int cancels = 0;
        options.BeforeCancelSend = _ =>
        {
            Interlocked.Increment(ref cancels);
            stream.Answer();
            return Task.CompletedTask;
        };
        await using PostgresConnection connection = PostgresConnection.ForStream(stream, options);
        RowReader reader = await connection.CreateCommand("SELECT id FROM t").ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());

        await reader.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(60));

        // A failed read arms the cancel too, so a stream that gave up would hide a drain that never sent it.
        Assert.False(stream.GaveUp, "the drain sent no cancel before the stream gave up");
        Assert.Equal(1, cancels);
        if (bound == "bytes")
        {
            Assert.InRange(stream.Produced, Cap, Cap + Slack + EndlessResultStream.MaxRead);
        }
    }

    [Fact]
    public async Task Invalid_ready_status_breaks()
    {
        byte[] answer = Backend.Join(
            Prologue(("a", Int4, 4)),
            Row(Backend.Int32(1)),
            Backend.Message('C', Backend.CString("SELECT 1")),
            Backend.Message('Z', [(byte)'X'])
        );
        await using PostgresConnection connection = Connect(answer, null, out _);
        await using RowReader reader = await connection.CreateCommand("SELECT a").ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.False(await reader.ReadAsync());

        await Assert.ThrowsAsync<DatabaseProtocolException>(() => reader.NextResultAsync().AsTask());

        Assert.True(connection.IsBroken);
    }

    private static PostgresConnection Connect(byte[] answer, Action? onWrite, out ScriptedStream stream)
    {
        stream = new ScriptedStream(answer);
        return PostgresConnection.ForStream(stream, Options(onWrite));
    }

    private static PostgresSourceOptions Options(Action? onWrite) =>
        new()
        {
            Host = "127.0.0.1",
            Username = "user",
            SslMode = PostgresSslMode.Disable,
            WriteObserver = onWrite is null ? null : _ => onWrite(),
        };

    private static byte[] Prologue(params (string Name, int Oid, short Size)[] columns) =>
        Backend.Join(
            Backend.Message('1'),
            Backend.Message('2'),
            Backend.Message('T', [Backend.Int16(columns.Length), .. columns.Select(c => Backend.Column(c.Name, c.Oid, c.Size))])
        );

    private static byte[] Row(params byte[]?[] fields) =>
        Backend.Message(
            'D',
            [
                Backend.Int16(fields.Length),
                .. fields.Select(f => f is null ? Backend.Int32(-1) : Backend.Join(Backend.Int32(f.Length), f)),
            ]
        );

    private static byte[] Complete(string tag) =>
        Backend.Join(Backend.Message('C', Backend.CString(tag)), Backend.Message('Z', [(byte)'I']));

    private static byte[] Int64Bytes(long value)
    {
        byte[] bytes = new byte[8];
        System.Buffers.Binary.BinaryPrimitives.WriteInt64BigEndian(bytes, value);
        return bytes;
    }

    // A result a server streams faster than the client reads: a prologue, then the same row without end, every read
    // completing synchronously, so the driver never waits. Answer ends the current row with 57014 and ReadyForQuery.
    // Past blockAfter row bytes it holds back until the answer, and with no answer within GiveUpAfter of its creation it
    // fails the read. The cancel is sent from the thread pool, so an asynchronous read waits without holding a pool
    // thread, and the bound leaves room for a pool a loaded runner is slow to grow (5 s failed on windows-latest).
    private sealed class EndlessResultStream(byte[] prologue, byte[] row, long blockAfter) : Stream
    {
        public const int MaxRead = 4096;

        private static readonly TimeSpan GiveUpAfter = TimeSpan.FromSeconds(30);

        private static readonly byte[] Cancelled = Backend.Join(
            Backend.Message('E', Backend.Fields(('S', "ERROR"), ('V', "ERROR"), ('C', "57014"), ('M', "canceling statement"))),
            Backend.Message('Z', [(byte)'I'])
        );

        private readonly ManualResetEventSlim _answer = new();
        private readonly TaskCompletionSource _answered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private byte[] _current = prologue;
        private int _at;
        private bool _answerServed;

        // Row bytes served after the prologue.
        public long Produced { get; private set; }

        public bool GaveUp { get; private set; }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public void Answer()
        {
            _answer.Set();
            _answered.TrySetResult();
        }

        public override int Read(Span<byte> buffer)
        {
            int written = 0;
            int most = Math.Min(buffer.Length, MaxRead);
            while (written < most)
            {
                if (_at == _current.Length)
                {
                    if (_answerServed)
                    {
                        break;
                    }

                    if (_answer.IsSet)
                    {
                        _current = Cancelled;
                        _answerServed = true;
                    }
                    else if (_clock.Elapsed > GiveUpAfter)
                    {
                        throw GiveUp();
                    }
                    else if (Produced >= blockAfter)
                    {
                        if (written > 0)
                        {
                            break;
                        }

                        if (!_answer.Wait(Remaining()))
                        {
                            throw GiveUp();
                        }

                        continue;
                    }
                    else
                    {
                        _current = row;
                    }

                    _at = 0;
                }

                int count = Math.Min(most - written, _current.Length - _at);
                _current.AsSpan(_at, count).CopyTo(buffer[written..]);
                if (ReferenceEquals(_current, row))
                {
                    Produced += count;
                }

                _at += count;
                written += count;
            }

            return written;
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_at == _current.Length && !_answerServed && !_answer.IsSet && Produced >= blockAfter)
            {
                try
                {
                    await _answered.Task.WaitAsync(Remaining(), cancellationToken).ConfigureAwait(false);
                }
                catch (TimeoutException)
                {
                    throw GiveUp();
                }
            }

            return Read(buffer.Span);
        }

        private TimeSpan Remaining()
        {
            TimeSpan left = GiveUpAfter - _clock.Elapsed;
            return left > TimeSpan.Zero ? left : TimeSpan.Zero;
        }

        private IOException GiveUp()
        {
            GaveUp = true;
            return new IOException("the drain sent no cancel");
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            Task.FromResult(Read(buffer.AsSpan(offset, count)));

        public override void Write(ReadOnlySpan<byte> buffer) { }

        public override void Write(byte[] buffer, int offset, int count) { }

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public override void Flush() { }

        public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _answer.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
