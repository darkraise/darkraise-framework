using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Postgres;
using Darkraise.Data.Drivers.Postgres.Authentication;
using Darkraise.Data.Drivers.Postgres.Protocol;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>data-postgres-messages</c> target: a selector byte, then what a PostgreSQL server sends. An even selector
/// runs the startup first (the authentication exchange, then ParameterStatus, BackendKeyData, notices and errors up to
/// ReadyForQuery); then every further message is read and parsed by its type: row descriptions, data rows, command
/// tags, errors and notices, ParameterStatus, NotificationResponse, NegotiateProtocolVersion, the copy responses and
/// the rest, until the input ends. A selector of 0xF0 or above runs the read-ahead walk instead (the
/// <c>ReadyForQuery</c> messages counted while a long write is in flight, as <c>BoundedSend</c> drives it), then reads
/// what it buffered as messages.
/// </summary>
public static class PostgresMessagesTarget
{
    /// <summary>libfuzzer-dotnet's input ceiling: a larger input returns before the reader.</summary>
    public const int MaxInputBytes = 1_048_576;

    internal const string Prefix = "Darkraise.Data.Drivers";

    // MaxRequest is the largest buffer the reader rents for a 1 MiB message: the message plus its type byte and length
    // word. The other budgets keep PngDecodeTarget's ratios to it (4, 10 and 24 times).
    internal static FuzzBudgets Budgets(long maxRequest) => new(maxRequest, 4 * maxRequest, 10 * maxRequest, 24 * maxRequest);

    internal const long MessageMaxRequest = Limit + 5;

    private const int Limit = 1_048_576;

    // At or above it the selector picks the read-ahead walk.
    private const byte ReadAheadSelector = 0xF0;

    internal static readonly string[] SharedSources =
    [
        "src/Darkraise/Data/Drivers/DatabaseBuffers.cs",
        "src/Darkraise/Data/Drivers/DatabaseLimits.cs",
        "src/Darkraise/Data/Drivers/DatabaseException.cs",
        "src/Darkraise/Data/Drivers/DatabaseProtocolException.cs",
        "src/Darkraise/Data/Drivers/DatabaseConnectionException.cs",
        "src/Darkraise/Data/Drivers/DatabaseServerException.cs",
        "src/Darkraise/Data/Drivers/DatabaseTimeoutException.cs",
        "src/Darkraise/Data/Drivers/Postgres/PostgresSourceOptions.cs",
        "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
        "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
        "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
    ];

    public static FuzzTarget Target { get; } =
        new(
            "data-postgres-messages",
            [Prefix],
            [
                "tests/Darkraise.Imaging.Testing/Fuzzing/PostgresMessagesTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/MySqlPacketsTarget.cs",
                "src/Darkraise/Data/Drivers/Postgres/Protocol",
                "src/Darkraise/Data/Drivers/Postgres/Authentication",
                "src/Darkraise/Data/Drivers/Postgres/ServerErrors.cs",
                "src/Darkraise/Data/Drivers/Postgres/ErrorCodes.cs",
                "src/Darkraise/Data/Drivers/Postgres/DriverLog.cs",
                .. SharedSources,
            ],
            Budgets(MessageMaxRequest),
            null,
            false,
            Run,
            e => e is DatabaseException
        );

    // Built per run, never in a static initializer: under a campaign, instrumented code may run only once the fuzzer's
    // trace map exists, and the options and limits are instrumented.
    internal static PostgresSourceOptions Options() =>
        new()
        {
            Host = "fuzz",
            Database = "fuzz",
            Username = "fuzz",
            Password = "fuzz",
            SslMode = PostgresSslMode.Disable,
            CommandTimeout = TimeSpan.Zero,
            Limits = new DatabaseLimits
            {
                MaxMessageBytes = Limit,
                MaxRowBytes = Limit,
                MaxFieldBytes = Limit,
                MaxColumns = 1_664,
                MaxScramIterations = 4_096,
            },
        };

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.IsEmpty || input.Length - 1 > MaxInputBytes)
            return;
        // The stream completes every read at once, so the awaits below finish on the oracle's thread.
        Task run =
            input.Span[0] >= ReadAheadSelector
                ? ReadAheadAsync(input[1..], context)
                : RunAsync(input.Span[0], input[1..], context);
        run.GetAwaiter().GetResult();
    }

    // Two bytes give the ReadyForQuery messages the pipeline expects (1 to 4) and the most bytes one stream read returns
    // (0 for no limit), so headers and messages arrive split across reads; then the server's bytes.
    private static async Task ReadAheadAsync(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length < 2)
            return;
        int expected = 1 + input.Span[0] % 4;
        int chunk = input.Span[1] == 0 ? int.MaxValue : input.Span[1];
        CancellationToken cancellation = context.CancellationToken;
        PostgresSourceOptions options = Options();
        using var stream = new SplitReadStream(new FuzzServerStream(input[2..]), chunk);
        using var reader = new MessageReader(stream, options.Limits);
        context.MarkIdentifyDone();
        reader.BeginReadAhead();
        while (reader.ReadyAhead < expected && reader.CanReadAhead)
        {
            cancellation.ThrowIfCancellationRequested();
            if (await reader.ReadAheadAsync() == 0)
                break;
        }

        while (reader.HasBufferedMessage)
            Parse(await reader.ReadAsync(cancellation), reader, options);
    }

    private static async Task RunAsync(byte selector, ReadOnlyMemory<byte> server, FuzzContext context)
    {
        PostgresSourceOptions options = Options();
        using var stream = new FuzzServerStream(server);
        using var reader = new MessageReader(stream, options.Limits);
        using var writer = new MessageWriter();
        CancellationToken cancellation = context.CancellationToken;
        if (selector % 2 == 0)
        {
            // As PostgresConnection.StartAsync sets it: every message is held to the startup bound until ReadyForQuery.
            reader.InStartup = true;
            await Authenticator.RunAsync(reader, writer, stream, options, overTls: true, cancellation);
            await ReadUntilReadyAsync(reader, options, cancellation);
            reader.Reset();
        }

        context.MarkIdentifyDone();
        while (true)
        {
            BackendMessage message = await reader.ReadAsync(cancellation);
            Parse(message, reader, options);
        }
    }

    // The startup's tail as the connection reads it: parameters, the cancel key and notices until ReadyForQuery.
    private static async Task ReadUntilReadyAsync(
        MessageReader reader,
        PostgresSourceOptions options,
        CancellationToken cancellation
    )
    {
        while (true)
        {
            BackendMessage message = await reader.ReadAsync(cancellation);
            if (message.Type == (byte)'E')
                throw ServerErrors.ConnectFailure(message.ReadErrorFields(), options);
            Parse(message, reader, options);
            if (message.Type == (byte)'Z')
                return;
        }
    }

    private static void Parse(BackendMessage message, MessageReader reader, PostgresSourceOptions options)
    {
        switch (message.Type)
        {
            case (byte)'R':
                message.AuthenticationCode();
                break;
            case (byte)'S':
                message.ReadParameterStatus();
                break;
            case (byte)'K':
                message.BackendProcessId();
                message.BackendSecretKey();
                break;
            case (byte)'Z':
                message.TransactionStatus();
                break;
            case (byte)'T':
                message.ReadRowDescription(options.Limits);
                break;
            case (byte)'D':
                for (int i = 0; i < reader.FieldCount; i++)
                {
                    if (!reader.IsNull(i))
                        _ = reader.GetField(i).Length;
                }
                break;
            case (byte)'C':
                message.ReadCommandTag();
                break;
            case (byte)'E':
            case (byte)'N':
                _ = ServerErrors.ToException(message.ReadErrorFields(), options, statementIndex: null).Message;
                break;
            case (byte)'t':
                message.ReadParameterDescription();
                break;
            case (byte)'A':
                message.ReadNotification();
                break;
            case (byte)'v':
                message.ReadNegotiateProtocolVersion();
                break;
            case (byte)'G':
            case (byte)'H':
            case (byte)'W':
                message.ReadCopyResponse();
                break;
        }
    }
}

/// <summary>A server over a fixed byte sequence: every read completes at once from it, and writes are dropped.</summary>
internal sealed class FuzzServerStream(ReadOnlyMemory<byte> server) : Stream
{
    private int _position;

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        int count = Math.Min(buffer.Length, server.Length - _position);
        server.Span.Slice(_position, count).CopyTo(buffer);
        _position += count;
        return count;
    }

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
        cancellationToken.IsCancellationRequested
            ? ValueTask.FromCanceled<int>(cancellationToken)
            : ValueTask.FromResult(Read(buffer.Span));

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override void Write(byte[] buffer, int offset, int count) { }

    public override void Write(ReadOnlySpan<byte> buffer) { }

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
        ValueTask.CompletedTask;

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        Task.CompletedTask;

    public override void Flush() { }

    public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();
}
