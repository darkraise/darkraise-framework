using System.Buffers.Binary;
using System.Text;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Postgres;

namespace Darkraise.Tests.Data.Drivers.Postgres;

public sealed class PreparedStatementTests
{
    private const int Int4 = 23;
    private const int Text = 25;

    [Fact]
    public async Task Prepares_on_the_second_use_and_evicts_lru()
    {
        var stream = new ScriptedStream(
            Backend.Join(
                Unnamed(1),
                Preparing(1),
                Prepared(1),
                Unnamed(1),
                Preparing(1),
                Unnamed(1),
                Closed(),
                Preparing(1),
                Unnamed(1),
                Closed(),
                Preparing(1)
            )
        );
        var pipelines = new Pipelines(stream);
        await using PostgresConnection connection = PostgresConnection.ForStream(stream, Options(maxAutoPrepare: 2));

        await RunAsync(connection, "SELECT a");
        Frontend first = pipelines.Next();
        Assert.Equal("PBDES", first.Types);
        Assert.Equal("", first.ParseName);

        await RunAsync(connection, "SELECT a");
        Frontend preparing = pipelines.Next();
        Assert.Equal("PDBES", preparing.Types);
        string a = preparing.ParseName!;
        Assert.StartsWith("_dr", a, StringComparison.Ordinal);
        Assert.Equal(((byte)'S', a), preparing.Describe);
        Assert.Equal(a, preparing.BindStatement);

        Assert.Equal("a", await RunAsync(connection, "SELECT a"));
        Frontend prepared = pipelines.Next();
        Assert.Equal("BES", prepared.Types);
        Assert.Equal(a, prepared.BindStatement);

        await RunAsync(connection, "SELECT b");
        Assert.Equal("PBDES", pipelines.Next().Types);
        await RunAsync(connection, "SELECT b");
        string b = pipelines.Next().ParseName!;

        await RunAsync(connection, "SELECT c");
        Assert.Equal("PBDES", pipelines.Next().Types);
        await RunAsync(connection, "SELECT c");
        Frontend evicting = pipelines.Next();
        Assert.Equal("CPDBES", evicting.Types);
        Assert.Equal(((byte)'S', a), evicting.Close);
        string c = evicting.ParseName!;

        await RunAsync(connection, "SELECT a");
        Assert.Equal("PBDES", pipelines.Next().Types);
        await RunAsync(connection, "SELECT a");
        Frontend again = pipelines.Next();
        Assert.Equal("CPDBES", again.Types);
        Assert.Equal(((byte)'S', b), again.Close);
        Assert.Equal(4, new HashSet<string> { a, b, c, again.ParseName! }.Count);
        Assert.Equal(2, connection.Statements.Count);

        var off = new ScriptedStream(Backend.Join(Unnamed(1), Unnamed(1), Unnamed(1)));
        var offPipelines = new Pipelines(off);
        await using PostgresConnection disabled = PostgresConnection.ForStream(off, Options(maxAutoPrepare: 0));
        for (int i = 0; i < 3; i++)
        {
            await RunAsync(disabled, "SELECT a");
            Assert.Equal("PBDES", offPipelines.Next().Types);
        }

        var typed = new ScriptedStream(Backend.Join(Unnamed(1), Unnamed(1), Preparing(1)));
        var typedPipelines = new Pipelines(typed);
        await using PostgresConnection keyed = PostgresConnection.ForStream(typed, Options(maxAutoPrepare: 64));
        await RunAsync(keyed, "SELECT $1", 5);
        Assert.Equal("PBDES", typedPipelines.Next().Types);
        await RunAsync(keyed, "SELECT $1", "five");
        Assert.Equal("PBDES", typedPipelines.Next().Types);
        await RunAsync(keyed, "SELECT $1", 6);
        Assert.Equal("PDBES", typedPipelines.Next().Types);
    }

    [Fact]
    public async Task Counts_only_after_parse_complete()
    {
        var stream = new ScriptedStream(
            Backend.Join(
                Unnamed(1),
                Backend.Message('1'),
                Backend.Message('2'),
                RowDescription(1),
                Error("22012", "int4div", "division by zero"),
                Ready('I'),
                Unnamed(1)
            )
        );
        var pipelines = new Pipelines(stream);
        await using PostgresConnection connection = PostgresConnection.ForStream(stream, Options(maxAutoPrepare: 64));

        await RunAsync(connection, "SELECT a");
        pipelines.Next();

        DatabaseBatch batch = connection.CreateBatch();
        batch.Add("SELECT 1/0");
        batch.Add("SELECT a");
        DatabaseServerException failure = await Assert.ThrowsAsync<DatabaseServerException>(() => batch.ExecuteAsync().AsTask());
        Assert.Equal(0, failure.StatementIndex);
        Frontend sent = pipelines.Next();
        Assert.Equal("PBDEPDBES", sent.Types);
        string skipped = sent.ParseNames[1];
        Assert.StartsWith("_dr", skipped, StringComparison.Ordinal);
        Assert.Equal(0, connection.Statements.Count);

        await RunAsync(connection, "SELECT a");
        Frontend next = pipelines.Next();
        Assert.Equal("PBDES", next.Types);
        Assert.Equal("", next.ParseName);
    }

    [Fact]
    public async Task Recognises_0A000_by_routine()
    {
        const string German = "zwischengespeicherter Plan darf den Ergebnistyp nicht ändern";

        var outside = new ScriptedStream(
            Backend.Join(
                Unnamed(1),
                Preparing(1),
                Error("0A000", "RevalidateCachedQuery", German),
                Ready('I'),
                Closed(),
                Unnamed(1, value: 42)
            )
        );
        var outsidePipelines = new Pipelines(outside);
        await using (PostgresConnection connection = PostgresConnection.ForStream(outside, Options(maxAutoPrepare: 64)))
        {
            await RunAsync(connection, "SELECT a");
            await RunAsync(connection, "SELECT a");
            outsidePipelines.Next();
            Assert.Equal(42, await ValueAsync(connection, "SELECT a"));
            Assert.Equal("BESCPBDES", outsidePipelines.Next().Types);
            Assert.Equal(0, connection.Statements.Count);
        }

        var inside = new ScriptedStream(
            Backend.Join(Unnamed(1), Preparing(1), Error("0A000", "RevalidateCachedQuery", German), Ready('E'))
        );
        var insidePipelines = new Pipelines(inside);
        await using (PostgresConnection connection = PostgresConnection.ForStream(inside, Options(maxAutoPrepare: 64)))
        {
            await RunAsync(connection, "SELECT a");
            await RunAsync(connection, "SELECT a");
            insidePipelines.Next();
            DatabaseServerException failure = await Assert.ThrowsAsync<DatabaseServerException>(() =>
                ValueAsync(connection, "SELECT a")
            );
            Assert.Equal("0A000", failure.SqlState);
            Assert.Equal("BES", insidePipelines.Next().Types);
            Assert.Equal(0, connection.Statements.Count);
        }

        var reached = new ScriptedStream(
            Backend.Join(Unnamed(1), Preparing(1), Unnamed(1)[..^6], Error("0A000", "RevalidateCachedQuery", German), Ready('I'))
        );
        var reachedPipelines = new Pipelines(reached);
        await using (PostgresConnection connection = PostgresConnection.ForStream(reached, Options(maxAutoPrepare: 64)))
        {
            await RunAsync(connection, "SELECT a");
            await RunAsync(connection, "SELECT a");
            reachedPipelines.Next();
            DatabaseBatch batch = connection.CreateBatch();
            batch.Add("SELECT b");
            batch.Add("SELECT a");
            await using RowReader reader = await batch.ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());
            Assert.Equal(7, reader.GetInt32(0));
            Assert.False(await reader.ReadAsync());
            DatabaseServerException failure = await Assert.ThrowsAsync<DatabaseServerException>(() =>
                reader.NextResultAsync().AsTask()
            );
            Assert.Equal(1, failure.StatementIndex);
            Assert.Equal("PBDEBES", reachedPipelines.Next().Types);
        }

        var otherRoutine = new ScriptedStream(
            Backend.Join(Unnamed(1), Preparing(1), Error("0A000", "transformSelectStmt", German), Ready('I'))
        );
        var otherPipelines = new Pipelines(otherRoutine);
        await using (PostgresConnection connection = PostgresConnection.ForStream(otherRoutine, Options(maxAutoPrepare: 64)))
        {
            await RunAsync(connection, "SELECT a");
            await RunAsync(connection, "SELECT a");
            otherPipelines.Next();
            await Assert.ThrowsAsync<DatabaseServerException>(() => ValueAsync(connection, "SELECT a"));
            Assert.Equal("BES", otherPipelines.Next().Types);
            Assert.Equal(1, connection.Statements.Count);
        }
    }

    // A procedure raises the error itself after a part of it committed, so the driver leaves the call to the caller.
    [Fact]
    public async Task A_statement_that_may_commit_unseen_is_not_sent_again()
    {
        var stream = new ScriptedStream(
            Backend.Join(
                Unnamed(1),
                Preparing(1),
                Error("0A000", "RevalidateCachedQuery", "cached plan must not change result type"),
                Ready('I'),
                Closed(),
                Error("40P01", "DeadLockReport", "deadlock detected"),
                Ready('I'),
                Error("40P01", "DeadLockReport", "deadlock detected"),
                Ready('I')
            )
        );
        var pipelines = new Pipelines(stream);
        await using PostgresConnection connection = PostgresConnection.ForStream(stream, Options(maxAutoPrepare: 64));
        await RunAsync(connection, "CALL p()");
        await RunAsync(connection, "CALL p()");
        pipelines.Next();

        DatabaseServerException stale = await Failure(connection, mark: true);
        Assert.Equal(("0A000", true, false), (stale.SqlState, stale.OutcomeUnknown, stale.IsTransient));
        Assert.Equal("BES", pipelines.Next().Types);

        // The stale statement left the cache, and the mark is the command's own.
        DatabaseServerException marked = await Failure(connection, mark: true);
        Assert.Equal(("40P01", true, false), (marked.SqlState, marked.OutcomeUnknown, marked.IsTransient));
        DatabaseServerException plain = await Failure(connection, mark: false);
        Assert.Equal(("40P01", false, true), (plain.SqlState, plain.OutcomeUnknown, plain.IsTransient));

        static Task<DatabaseServerException> Failure(PostgresConnection connection, bool mark)
        {
            DatabaseCommand command = connection.CreateCommand("CALL p()");
            if (mark)
            {
                command.MayCommitUnseen();
            }

            return Assert.ThrowsAsync<DatabaseServerException>(() => command.ExecuteAsync().AsTask());
        }
    }

    [Fact]
    public async Task Repeated_prepared_executions_allocate_alike()
    {
        long one = await PreparedExecutionBytesAsync(1);
        long ten = await PreparedExecutionBytesAsync(10);
        // Tiered compilation may allocate during either pass; one object more per execution is at least 24 bytes times 49.
        Assert.InRange(ten, one - 1_024, one + 1_024);
    }

    private static async Task<long> PreparedExecutionBytesAsync(int columns)
    {
        const int runs = 50;
        byte[][] answers = new byte[runs + 2][];
        answers[0] = Unnamed(columns);
        answers[1] = Preparing(columns);
        for (int i = 2; i < answers.Length; i++)
        {
            answers[i] = Prepared(columns);
        }

        var stream = new ScriptedStream(Backend.Join(answers));
        await using PostgresConnection connection = PostgresConnection.ForStream(stream, Options(maxAutoPrepare: 64));
        DatabaseCommand command = connection.CreateCommand("SELECT columns");
        long sum = 0;
        for (int i = 0; i < 3; i++)
        {
            sum += await ReadFirstAsync(command);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 3; i < runs + 2; i++)
        {
            sum += await ReadFirstAsync(command);
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(7L * (runs + 2), sum);
        return allocated;
    }

    private static async ValueTask<int> ReadFirstAsync(DatabaseCommand command)
    {
        RowReader reader = await command.ExecuteReaderAsync();
        await using (reader)
        {
            await reader.ReadAsync();
            int value = reader.GetInt32(0);
            await reader.ReadAsync();
            return value;
        }
    }

    private static async Task<string> RunAsync(PostgresConnection connection, string sql, object? parameter = null)
    {
        DatabaseCommand command = connection.CreateCommand(sql);
        if (parameter is int number)
        {
            command.Parameters.Add(number);
        }
        else if (parameter is string text)
        {
            command.Parameters.Add(text);
        }

        await using RowReader reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) { }

        return reader.FieldCount > 0 ? reader.GetFieldName(0) : "";
    }

    private static async Task<int> ValueAsync(PostgresConnection connection, string sql)
    {
        await using RowReader reader = await connection.CreateCommand(sql).ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        return reader.GetInt32(0);
    }

    private static PostgresSourceOptions Options(int maxAutoPrepare) =>
        new()
        {
            Host = "127.0.0.1",
            Username = "user",
            SslMode = PostgresSslMode.Disable,
            MaxAutoPrepare = maxAutoPrepare,
        };

    private static byte[] Unnamed(int columns, int value = 7) =>
        Backend.Join(Backend.Message('1'), Backend.Message('2'), RowDescription(columns), Rows(columns, value));

    private static byte[] Preparing(int columns) =>
        Backend.Join(
            Backend.Message('1'),
            Backend.Message('t', Backend.Int16(0)),
            RowDescription(columns),
            Backend.Message('2'),
            Rows(columns, 7)
        );

    private static byte[] Prepared(int columns) => Backend.Join(Backend.Message('2'), Rows(columns, 7));

    private static byte[] Closed() => Backend.Message('3');

    private static byte[] RowDescription(int columns) =>
        Backend.Message(
            'T',
            [
                Backend.Int16(columns),
                .. Enumerable.Range(0, columns).Select(i => Backend.Column(((char)('a' + i)).ToString(), Int4, 4)),
            ]
        );

    private static byte[] Rows(int columns, int value) =>
        Backend.Join(
            Backend.Message(
                'D',
                [
                    Backend.Int16(columns),
                    .. Enumerable.Range(0, columns).Select(_ => Backend.Join(Backend.Int32(4), Backend.Int32(value))),
                ]
            ),
            Backend.Message('C', Backend.CString("SELECT 1")),
            Ready('I')
        );

    private static byte[] Ready(char status) => Backend.Message('Z', [(byte)status]);

    private static byte[] Error(string code, string routine, string message) =>
        Backend.Message(
            'E',
            [(byte)'S'],
            Backend.CString("ERROR"),
            [(byte)'V'],
            Backend.CString("ERROR"),
            [(byte)'C'],
            Backend.CString(code),
            [(byte)'M'],
            Backend.CString(message),
            [(byte)'R'],
            Backend.CString(routine),
            [0]
        );

    // The frontend messages written since the previous call.
    private sealed class Pipelines(ScriptedStream stream)
    {
        private int _offset;

        public Frontend Next()
        {
            byte[] written = stream.Written;
            var messages = new List<(char Type, byte[] Body)>();
            int at = _offset;
            while (at < written.Length)
            {
                int length = BinaryPrimitives.ReadInt32BigEndian(written.AsSpan(at + 1));
                messages.Add(((char)written[at], written.AsSpan(at + 5, length - 4).ToArray()));
                at += 1 + length;
            }

            _offset = at;
            return new Frontend(messages);
        }
    }

    private sealed class Frontend(List<(char Type, byte[] Body)> messages)
    {
        public string Types => string.Concat(messages.Select(m => m.Type));

        public List<string> ParseNames => [.. messages.Where(m => m.Type == 'P').Select(m => CString(m.Body, 0, out _))];

        public string? ParseName => ParseNames.FirstOrDefault();

        public string? BindStatement =>
            messages.Where(m => m.Type == 'B').Select(m => CString(m.Body, CStringEnd(m.Body, 0), out _)).FirstOrDefault();

        public (byte Kind, string Name) Describe => KindAndName('D');

        public (byte Kind, string Name) Close => KindAndName('C');

        private (byte Kind, string Name) KindAndName(char type)
        {
            byte[] body = messages.First(m => m.Type == type).Body;
            return (body[0], CString(body, 1, out _));
        }

        private static int CStringEnd(byte[] body, int start) => Array.IndexOf(body, (byte)0, start) + 1;

        private static string CString(byte[] body, int start, out int end)
        {
            end = CStringEnd(body, start);
            return Encoding.UTF8.GetString(body, start, end - 1 - start);
        }
    }
}
