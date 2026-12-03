using System.Buffers.Binary;
using System.Text;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Postgres.Protocol;

namespace Darkraise.Tests.Data.Drivers.Postgres;

public sealed class MessageReaderTests
{
    [Fact]
    public async Task Reads_every_backend_message_type()
    {
        byte[] stream = Backend.Join(
            Backend.Message('R', Backend.Int32(0)),
            Backend.Message('R', Backend.Int32(5), [1, 2, 3, 4]),
            Backend.Message('R', Backend.Int32(10), Backend.CString("SCRAM-SHA-256"), [0]),
            Backend.Message('R', Backend.Int32(11), Encoding.ASCII.GetBytes("r=abc")),
            Backend.Message('R', Backend.Int32(12), Encoding.ASCII.GetBytes("v=xyz")),
            Backend.Message('K', Backend.Int32(1234), [9, 8, 7, 6]),
            Backend.Message('S', Backend.CString("client_encoding"), Backend.CString("UTF8")),
            Backend.Message('Z', [(byte)'I']),
            Backend.Message('T', Backend.Int16(2), Backend.Column("a", 23, 4), Backend.Column("b", 25, -1)),
            Backend.Message('D', Backend.Int16(2), Backend.Int32(4), [0, 0, 0, 1], Backend.Int32(-1)),
            Backend.Message('C', Backend.CString("SELECT 1")),
            Backend.Message(
                'E',
                Backend.Fields(('S', "ERROR"), ('V', "ERROR"), ('C', "42601"), ('M', "syntax error"), ('P', "8"))
            ),
            Backend.Message('N', Backend.Fields(('S', "NOTICE"), ('C', "00000"), ('M', "note"))),
            Backend.Message('1'),
            Backend.Message('2'),
            Backend.Message('3'),
            Backend.Message('n'),
            Backend.Message('s'),
            Backend.Message('t', Backend.Int16(1), Backend.Int32(23)),
            Backend.Message('A', Backend.Int32(7), Backend.CString("chan"), Backend.CString("payload")),
            Backend.Message('v', Backend.Int32(0), Backend.Int32(1), Backend.CString("_pq_.x")),
            Backend.Message('G', [0], Backend.Int16(1), Backend.Int16(0)),
            Backend.Message('H', [1], Backend.Int16(1), Backend.Int16(1)),
            Backend.Message('W', [0], Backend.Int16(0))
        );
        using var reader = new MessageReader(ScriptedStream.OneByteReads(stream), new DatabaseLimits());

        BackendMessage ok = await reader.ReadAsync(CancellationToken.None);
        Assert.Equal((byte)'R', ok.Type);
        Assert.Equal(0, ok.AuthenticationCode());

        BackendMessage md5 = await reader.ReadAsync(CancellationToken.None);
        Assert.Equal(5, md5.AuthenticationCode());
        Assert.Equal([1, 2, 3, 4], md5.Md5Salt().ToArray());

        BackendMessage sasl = await reader.ReadAsync(CancellationToken.None);
        Assert.Equal(10, sasl.AuthenticationCode());
        Assert.Equal(["SCRAM-SHA-256"], sasl.ReadSaslMechanisms());

        BackendMessage saslContinue = await reader.ReadAsync(CancellationToken.None);
        Assert.Equal(11, saslContinue.AuthenticationCode());
        Assert.Equal("r=abc", Encoding.ASCII.GetString(saslContinue.AuthenticationData()));

        BackendMessage saslFinal = await reader.ReadAsync(CancellationToken.None);
        Assert.Equal(12, saslFinal.AuthenticationCode());
        Assert.Equal("v=xyz", Encoding.ASCII.GetString(saslFinal.AuthenticationData()));

        BackendMessage key = await reader.ReadAsync(CancellationToken.None);
        Assert.Equal((byte)'K', key.Type);
        Assert.Equal(1234, key.BackendProcessId());
        Assert.Equal([9, 8, 7, 6], key.BackendSecretKey().ToArray());

        BackendMessage status = await reader.ReadAsync(CancellationToken.None);
        Assert.Equal(("client_encoding", "UTF8"), status.ReadParameterStatus());

        BackendMessage ready = await reader.ReadAsync(CancellationToken.None);
        Assert.Equal((byte)'Z', ready.Type);
        Assert.Equal((byte)'I', ready.TransactionStatus());

        BackendMessage description = await reader.ReadAsync(CancellationToken.None);
        ColumnDescription[] columns = description.ReadRowDescription(new DatabaseLimits());
        Assert.Equal(["a", "b"], columns.Select(c => c.Name));
        Assert.Equal([23u, 25u], columns.Select(c => c.TypeOid));
        Assert.Equal([(short)1, (short)1], columns.Select(c => c.Format));

        BackendMessage row = await reader.ReadAsync(CancellationToken.None);
        Assert.Equal((byte)'D', row.Type);
        Assert.Equal(2, reader.FieldCount);
        Assert.False(reader.IsNull(0));
        Assert.Equal([0, 0, 0, 1], reader.GetField(0).ToArray());
        Assert.True(reader.IsNull(1));

        BackendMessage complete = await reader.ReadAsync(CancellationToken.None);
        Assert.Equal("SELECT 1", complete.ReadCommandTag());

        BackendMessage error = await reader.ReadAsync(CancellationToken.None);
        Assert.Equal((byte)'E', error.Type);
        ErrorFields fields = error.ReadErrorFields();
        Assert.Equal(("ERROR", "42601", "syntax error", 8), (fields.Severity, fields.Code, fields.Message, fields.Position));

        BackendMessage notice = await reader.ReadAsync(CancellationToken.None);
        Assert.Equal((byte)'N', notice.Type);
        Assert.Equal("note", notice.ReadErrorFields().Message);

        foreach (char empty in "123ns")
        {
            BackendMessage message = await reader.ReadAsync(CancellationToken.None);
            Assert.Equal((byte)empty, message.Type);
            Assert.Equal(0, message.Body.Length);
        }

        BackendMessage parameters = await reader.ReadAsync(CancellationToken.None);
        Assert.Equal([23u], parameters.ReadParameterDescription());

        BackendMessage notification = await reader.ReadAsync(CancellationToken.None);
        Assert.Equal((7, "chan", "payload"), notification.ReadNotification());

        BackendMessage negotiate = await reader.ReadAsync(CancellationToken.None);
        (int minor, string[] unrecognized) = negotiate.ReadNegotiateProtocolVersion();
        Assert.Equal(0, minor);
        Assert.Equal(["_pq_.x"], unrecognized);

        BackendMessage copyIn = await reader.ReadAsync(CancellationToken.None);
        Assert.Equal((byte)'G', copyIn.Type);
        (byte copyInFormat, short[] copyInColumns) = copyIn.ReadCopyResponse();
        Assert.Equal((byte)0, copyInFormat);
        Assert.Equal([0], copyInColumns);

        BackendMessage copyOut = await reader.ReadAsync(CancellationToken.None);
        Assert.Equal((byte)'H', copyOut.Type);
        (byte copyOutFormat, short[] copyOutColumns) = copyOut.ReadCopyResponse();
        Assert.Equal((byte)1, copyOutFormat);
        Assert.Equal([1], copyOutColumns);

        BackendMessage copyBoth = await reader.ReadAsync(CancellationToken.None);
        Assert.Equal((byte)'W', copyBoth.Type);
        (byte copyBothFormat, short[] copyBothColumns) = copyBoth.ReadCopyResponse();
        Assert.Equal((byte)0, copyBothFormat);
        Assert.Equal([], copyBothColumns);
    }

    public static TheoryData<string> Caps => new() { "MaxMessageBytes", "MaxRowBytes", "MaxFieldBytes", "MaxColumns" };

    [Theory]
    [MemberData(nameof(Caps))]
    public async Task Rejects_a_declared_size_above_its_cap_before_requesting_it(string property)
    {
        // Byte caps sit above the reader's initial buffer, so honouring a declared size would need a larger request.
        const int byteCap = 100_000;
        const int columnCap = 1_000;
        (DatabaseLimits limits, int cap, byte[] stream, bool decode) = property switch
        {
            "MaxMessageBytes" => (
                new DatabaseLimits { MaxMessageBytes = byteCap },
                byteCap,
                Backend.Header('S', byteCap + 1),
                false
            ),
            "MaxRowBytes" => (new DatabaseLimits { MaxRowBytes = byteCap }, byteCap, Backend.Header('D', byteCap + 1), false),
            "MaxFieldBytes" => (
                new DatabaseLimits { MaxFieldBytes = byteCap },
                byteCap,
                Backend.Join(Backend.Header('D', 2 + 4 + byteCap + 1), Backend.Int16(1), Backend.Int32(byteCap + 1)),
                false
            ),
            _ => (
                new DatabaseLimits { MaxColumns = columnCap },
                columnCap,
                Backend.Message('T', Backend.Int16(columnCap + 1)),
                true
            ),
        };
        using var reader = new MessageReader(new ScriptedStream(stream), limits);
        var requested = new List<long>();
        DatabaseBuffers.RequestedForTests = requested.Add;
        try
        {
            DatabaseProtocolException failure = await Assert.ThrowsAsync<DatabaseProtocolException>(async () =>
            {
                BackendMessage message = await reader.ReadAsync(CancellationToken.None);
                if (decode)
                {
                    message.ReadRowDescription(limits);
                }
            });

            Assert.Contains(property, failure.Message, StringComparison.Ordinal);
            Assert.Contains($"{property} is {cap};", failure.Message, StringComparison.Ordinal);
            Assert.Contains($"declared {cap + 1} ", failure.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(requested, length => length >= cap + 1);
        }
        finally
        {
            DatabaseBuffers.RequestedForTests = null;
        }
    }

    [Fact]
    public async Task Grows_its_buffer_only_to_the_message_it_reads()
    {
        const int body = 50_000;
        byte[] stream = Backend.Message('S', new byte[body - 1], [0]);
        using var reader = new MessageReader(new ScriptedStream(stream, maxRead: 4096), new DatabaseLimits());
        var requested = new List<long>();
        DatabaseBuffers.RequestedForTests = requested.Add;
        try
        {
            BackendMessage message = await reader.ReadAsync(CancellationToken.None);

            Assert.Equal(body, message.Body.Length);
            Assert.NotEmpty(requested);
            Assert.All(requested, length => Assert.True(length <= body + 5, $"requested {length}"));
        }
        finally
        {
            DatabaseBuffers.RequestedForTests = null;
        }
    }

    [Fact]
    public async Task Shrinks_its_buffer_once_nothing_is_left_unread()
    {
        // The third message arrives in a later read, so it is not in the buffer when the reader shrinks.
        using var reader = new MessageReader(
            new ChunkedStream(
                Backend.Join(Backend.Message('S', new byte[49_999], [0]), Backend.Message('Z', [(byte)'I'])),
                Backend.Message('Z', [(byte)'T'])
            ),
            new DatabaseLimits()
        );
        Assert.Equal((byte)'S', (await reader.ReadAsync(CancellationToken.None)).Type);
        Assert.True(reader.HasBufferedMessage);
        var requested = new List<long>();
        DatabaseBuffers.RequestedForTests = requested.Add;
        try
        {
            reader.Reset();
            Assert.Empty(requested);

            Assert.Equal((byte)'Z', (await reader.ReadAsync(CancellationToken.None)).Type);
            reader.Reset();
            Assert.Equal([(long)MessageReader.InitialBufferSize], requested);

            BackendMessage next = await reader.ReadAsync(CancellationToken.None);
            Assert.Equal((byte)'Z', next.Type);
            Assert.Equal((byte)'T', next.Body[0]);
        }
        finally
        {
            DatabaseBuffers.RequestedForTests = null;
        }
    }

    public static TheoryData<string> Malformed =>
        new()
        {
            "length below 4",
            "negative field length",
            "column count overruns the body",
            "unknown message type",
            "unterminated C-string",
            "invalid UTF-8 in a column name",
            "trailing bytes in a row",
            "ReadyForQuery of two bytes",
            "row shorter than its field count",
            "field header past the row body",
        };

    [Theory]
    [MemberData(nameof(Malformed))]
    public async Task Rejects_malformed_bytes(string fault)
    {
        byte[] stream = fault switch
        {
            "length below 4" => [(byte)'Z', 0, 0, 0, 3],
            "negative field length" => Backend.Message('D', Backend.Int16(1), Backend.Int32(-2)),
            "column count overruns the body" => Backend.Message('T', Backend.Int16(3), Backend.Column("a", 23, 4)),
            "unknown message type" => Backend.Message('X'),
            "unterminated C-string" => Backend.Message('C', Encoding.ASCII.GetBytes("SELECT 1")),
            "invalid UTF-8 in a column name" => Backend.Message(
                'T',
                Backend.Int16(1),
                [0xC3, 0x28, 0],
                Backend.ColumnTail(23, 4)
            ),
            "trailing bytes in a row" => Backend.Message('D', Backend.Int16(1), Backend.Int32(1), [7], [0]),
            "row shorter than its field count" => Backend.Message('D', [0]),
            "field header past the row body" => Backend.Message('D', Backend.Int16(2), Backend.Int32(4), [1, 2, 3, 4]),
            _ => Backend.Message('Z', [(byte)'I', (byte)'I']),
        };
        // Whole-message reads take the buffered path, one-byte reads the incremental one; both must refuse the bytes.
        foreach (int maxRead in new[] { int.MaxValue, 1 })
        {
            using var reader = new MessageReader(new ScriptedStream(stream, maxRead), new DatabaseLimits());
            using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(10));

            Exception? failure = await Record.ExceptionAsync(async () =>
            {
                BackendMessage message = await reader.ReadAsync(guard.Token);
                Backend.Decode(message);
            });

            Assert.IsType<DatabaseProtocolException>(failure);
        }
    }

    [Fact]
    public async Task Reports_a_closed_connection_as_a_connection_failure()
    {
        using var reader = new MessageReader(new ScriptedStream(Backend.Header('C', 20)), new DatabaseLimits());

        DatabaseConnectionException failure = await Assert.ThrowsAsync<DatabaseConnectionException>(async () =>
            await reader.ReadAsync(CancellationToken.None)
        );

        Assert.True(failure.OutcomeUnknown);
    }

    [Fact]
    public async Task Reports_a_failed_adopted_read_ahead_as_a_connection_failure()
    {
        using var reader = new MessageReader(new ScriptedStream(Backend.Message('Z', [(byte)'I'])), new DatabaseLimits());
        reader.Adopt(Task.FromException<int>(new IOException("Connection reset by peer")));

        DatabaseConnectionException failure = await Assert.ThrowsAsync<DatabaseConnectionException>(async () =>
            await reader.ReadAsync(CancellationToken.None)
        );

        Assert.True(failure.OutcomeUnknown);
        Assert.IsType<IOException>(failure.InnerException);
    }

    [Fact]
    public async Task Checks_the_token_once_per_message()
    {
        byte[] stream = Backend.Join(Backend.Message('1'), Backend.Message('2'), Backend.Message('3'));
        using var reader = new MessageReader(new ScriptedStream(stream), new DatabaseLimits());
        using var cancellation = new CancellationTokenSource();

        BackendMessage first = await reader.ReadAsync(cancellation.Token);
        cancellation.Cancel();

        Assert.Equal((byte)'1', first.Type);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await reader.ReadAsync(cancellation.Token));
    }

    [Fact]
    public async Task Checks_the_deadline_once_per_message()
    {
        byte[] stream = Backend.Join(Backend.Message('1'), Backend.Message('2'));
        using var reader = new MessageReader(new ScriptedStream(stream), new DatabaseLimits());

        BackendMessage first = await reader.ReadAsync(long.MaxValue, CancellationToken.None);

        Assert.Equal((byte)'1', first.Type);
        await Assert.ThrowsAsync<DatabaseTimeoutException>(async () => await reader.ReadAsync(0, CancellationToken.None));
    }

    [Fact]
    public async Task The_startup_bound_ends_at_the_first_ready()
    {
        const int bound = MessageReader.MaxStartupMessageBytes;
        byte[] atBound = Backend.Message('S', Backend.CString("p"), Backend.CString(new string('v', bound - 3)));
        byte[] aboveBound = Backend.Message('S', Backend.CString("p"), Backend.CString(new string('v', bound - 2)));
        byte[] row = Backend.Message('D', Backend.Int16(1), Backend.Int32(65 * 1024), new byte[65 * 1024]);

        using (var before = new MessageReader(new ScriptedStream(Backend.Join(atBound, aboveBound)), new DatabaseLimits()))
        {
            before.InStartup = true;
            BackendMessage fits = await before.ReadAsync(CancellationToken.None);
            Assert.Equal(bound, fits.Body.Length);

            DatabaseProtocolException failure = await Assert.ThrowsAsync<DatabaseProtocolException>(async () =>
                await before.ReadAsync(CancellationToken.None)
            );
            Assert.Contains(
                $"MaxStartupMessageBytes (a fixed protocol bound before the first ReadyForQuery) is {bound};",
                failure.Message,
                StringComparison.Ordinal
            );
            Assert.Contains($"declared {bound + 1} bytes in ParameterStatus", failure.Message, StringComparison.Ordinal);
        }

        using var after = new MessageReader(
            new ScriptedStream(Backend.Join(Backend.Message('Z', [(byte)'I']), row)),
            new DatabaseLimits()
        );
        after.InStartup = true;
        Assert.Equal((byte)'Z', (await after.ReadAsync(CancellationToken.None)).Type);
        Assert.False(after.InStartup);

        BackendMessage read = await after.ReadAsync(CancellationToken.None);
        Assert.Equal((byte)'D', read.Type);
        Assert.Equal(65 * 1024, after.GetField(0).Length);
    }
}

internal static class Backend
{
    public static byte[] Message(char type, params byte[][] parts)
    {
        byte[] body = Join(parts);
        return Join(Header(type, body.Length), body);
    }

    public static byte[] Header(char type, int bodyLength) => Join([(byte)type], Int32(bodyLength + 4));

    public static byte[] Int16(short value)
    {
        byte[] bytes = new byte[2];
        BinaryPrimitives.WriteInt16BigEndian(bytes, value);
        return bytes;
    }

    public static byte[] Int16(int value) => Int16(checked((short)value));

    public static byte[] Int32(int value)
    {
        byte[] bytes = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(bytes, value);
        return bytes;
    }

    public static byte[] CString(string value) => Join(Encoding.UTF8.GetBytes(value), [0]);

    public static byte[] Column(string name, int typeOid, short typeSize) => Join(CString(name), ColumnTail(typeOid, typeSize));

    public static byte[] ColumnTail(int typeOid, short typeSize) =>
        Join(Int32(0), Int16(0), Int32(typeOid), Int16(typeSize), Int32(-1), Int16(1));

    public static byte[] Fields(params (char Code, string Value)[] fields) =>
        Join([.. fields.Select(f => Join([(byte)f.Code], CString(f.Value))), [0]]);

    public static byte[] Join(params byte[][] parts) => parts.SelectMany(p => p).ToArray();

    // Runs the decoder a driver would run for the message's type.
    public static void Decode(BackendMessage message)
    {
        switch ((char)message.Type)
        {
            case 'R':
                message.AuthenticationCode();
                break;
            case 'K':
                message.BackendSecretKey();
                break;
            case 'S':
                message.ReadParameterStatus();
                break;
            case 'Z':
                message.TransactionStatus();
                break;
            case 'T':
                message.ReadRowDescription(new DatabaseLimits());
                break;
            case 'C':
                message.ReadCommandTag();
                break;
            case 'E':
            case 'N':
                message.ReadErrorFields();
                break;
            case 't':
                message.ReadParameterDescription();
                break;
            case 'A':
                message.ReadNotification();
                break;
            case 'v':
                message.ReadNegotiateProtocolVersion();
                break;
            case 'G':
            case 'H':
            case 'W':
                message.ReadCopyResponse();
                break;
        }
    }
}

// Each read returns at most the rest of the current chunk, so a later chunk is read only once the earlier ones are.
internal sealed class ChunkedStream(params byte[][] chunks) : Stream
{
    private int _chunk;
    private int _offset;

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override int Read(Span<byte> buffer)
    {
        if (_chunk == chunks.Length)
        {
            return 0;
        }

        byte[] chunk = chunks[_chunk];
        int count = Math.Min(buffer.Length, chunk.Length - _offset);
        chunk.AsSpan(_offset, count).CopyTo(buffer);
        _offset += count;
        if (_offset == chunk.Length)
        {
            _chunk++;
            _offset = 0;
        }

        return count;
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
        new(Read(buffer.Span));

    public override void Flush() { }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
