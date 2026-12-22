using System.Data;
using System.Net.Security;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.SqlServer;
using Darkraise.Data.Drivers.SqlServer.Authentication;
using Darkraise.Data.Drivers.SqlServer.Protocol;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>data-sqlserver-tokens</c> target: a selector byte, a chunk byte, then what a SQL Server sends, packet headers
/// included. The chunk byte is the most bytes one stream read returns (0 for no limit), so headers, tokens and values
/// arrive split across reads. The selector modulo 6 picks the path: 0 parses the pre-login answer (TDS 8.0's rules when
/// the selector is 0x80 or above); 1 runs the login after TLS (<c>LOGINACK</c>, <c>ENVCHANGE</c>, <c>ERROR</c>,
/// <c>INFO</c>, <c>FEATUREEXTACK</c>, then the session check's answer), with an integrated login answering every
/// <c>SSPI</c> token when the selector is 0x80 or above; 2 reads a command's answer (<c>COLMETADATA</c>, <c>ROW</c>,
/// <c>NBCROW</c>, <c>ORDER</c>, <c>RETURNSTATUS</c>, <c>RETURNVALUE</c>, the <c>DONE</c> family, several results); 3
/// reads a batch of two calls; 4 reads a script's answer; 5 begins a transaction and commits it.
/// </summary>
public static class SqlServerTokensTarget
{
    /// <summary>libfuzzer-dotnet's input ceiling: a larger input returns before the reader.</summary>
    public const int MaxInputBytes = 1_048_576;

    private const int Limit = 1_048_576;

    // A row or a reassembled field rents at most MaxRowBytes; packet buffers stay at or under 32 KiB.
    internal const long MaxRequest = Limit;

    private const byte HighSelector = 0x80;

    internal static readonly string[] SharedSources =
    [
        "src/Darkraise/Data/Drivers/SqlServer",
        "src/Darkraise/Data/Drivers/DatabaseBuffers.cs",
        "src/Darkraise/Data/Drivers/DatabaseLimits.cs",
        "src/Darkraise/Data/Drivers/DatabaseException.cs",
        "src/Darkraise/Data/Drivers/DatabaseProtocolException.cs",
        "src/Darkraise/Data/Drivers/DatabaseConnectionException.cs",
        "src/Darkraise/Data/Drivers/DatabaseServerException.cs",
        "src/Darkraise/Data/Drivers/DatabaseTimeoutException.cs",
        "src/Darkraise/Data/Drivers/DatabaseBatch.cs",
        "src/Darkraise/Data/Drivers/DatabaseCommand.cs",
        "src/Darkraise/Data/Drivers/DatabaseConnection.cs",
        "src/Darkraise/Data/Drivers/DatabaseTransaction.cs",
        "src/Darkraise/Data/Drivers/RowReader.cs",
        "tests/Darkraise.Imaging.Testing/Fuzzing/PostgresMessagesTarget.cs",
        "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
        "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
        "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
    ];

    public static FuzzTarget Target { get; } =
        new(
            "data-sqlserver-tokens",
            [PostgresMessagesTarget.Prefix],
            ["tests/Darkraise.Imaging.Testing/Fuzzing/SqlServerTokensTarget.cs", .. SharedSources],
            PostgresMessagesTarget.Budgets(MaxRequest),
            null,
            false,
            Run,
            e => e is DatabaseException
        );

    // Built per run, never in a static initializer: under a campaign, instrumented code may run only once the fuzzer's
    // trace map exists, and the options and limits are instrumented.
    internal static SqlServerSourceOptions Options() =>
        new()
        {
            DataSource = "fuzz",
            InitialCatalog = "fuzz",
            UserId = "fuzz",
            Password = "fuzz",
            WorkstationId = "fuzz",
            CommandTimeout = TimeSpan.Zero,
            Limits = new DatabaseLimits
            {
                MaxRowBytes = Limit,
                MaxFieldBytes = Limit,
                MaxDrainBytes = Limit,
                MaxColumns = 4096,
            },
        };

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length < 2 || input.Length - 2 > MaxInputBytes)
            return;
        byte selector = input.Span[0];
        int chunk = input.Span[1] == 0 ? int.MaxValue : input.Span[1];
        bool high = selector >= HighSelector;
        using var stream = new ChunkedServerStream(new FuzzServerStream(input[2..]), chunk);
        // The stream completes every read at once, so the awaits below finish on the oracle's thread.
        Task run = (selector % 6) switch
        {
            0 => PreLoginAsync(stream, high, context),
            1 => LoginAsync(stream, high, context),
            2 => CommandAsync(stream, context),
            3 => BatchAsync(stream, context),
            4 => ScriptAsync(stream, context),
            _ => TransactionAsync(stream, context),
        };
        run.GetAwaiter().GetResult();
    }

    private static async Task PreLoginAsync(Stream stream, bool strict, FuzzContext context)
    {
        using var packets = new TdsPacketReader(stream, TlsPreLoginStream.HandshakePacketSize);
        context.MarkIdentifyDone();
        ReadOnlyMemory<byte> message = await packets.ReadMessageAsync(
            PacketType.TabularResult,
            TlsPreLoginStream.HandshakePacketSize,
            long.MaxValue,
            context.CancellationToken
        );
        _ = PreLoginMessage.Parse(message.Span, strict);
    }

    private static async Task LoginAsync(Stream stream, bool integrated, FuzzContext context)
    {
        SqlServerSourceOptions options = Options();
        options.IntegratedSecurity = integrated;
        await using SqlServerConnection connection = SqlServerConnection.ForStream(stream, options);
        context.MarkIdentifyDone();
        using var authenticator = integrated ? new FixedAuthenticator() : null;
        await connection.LoginForTestAsync(authenticator, context.CancellationToken);
    }

    private static async Task CommandAsync(Stream stream, FuzzContext context)
    {
        await using SqlServerConnection connection = SqlServerConnection.ForStream(stream, Options());
        context.MarkIdentifyDone();
        await using RowReader reader = await connection.CreateCommand("SELECT v").ExecuteReaderAsync(context.CancellationToken);
        await StepAsync(reader, context.CancellationToken);
    }

    private static async Task BatchAsync(Stream stream, FuzzContext context)
    {
        await using SqlServerConnection connection = SqlServerConnection.ForStream(stream, Options());
        context.MarkIdentifyDone();
        DatabaseBatch batch = connection.CreateBatch();
        batch.Add("SELECT v");
        batch.Add("UPDATE t SET v = 1");
        await using RowReader reader = await batch.ExecuteReaderAsync(context.CancellationToken);
        await StepAsync(reader, context.CancellationToken);
    }

    private static async Task ScriptAsync(Stream stream, FuzzContext context)
    {
        await using SqlServerConnection connection = SqlServerConnection.ForStream(stream, Options());
        context.MarkIdentifyDone();
        _ = await connection.ExecuteScriptAsync("SELECT v; UPDATE t SET v = 1", context.CancellationToken);
    }

    private static async Task TransactionAsync(Stream stream, FuzzContext context)
    {
        await using SqlServerConnection connection = SqlServerConnection.ForStream(stream, Options());
        context.MarkIdentifyDone();
        await using DatabaseTransaction transaction = await connection.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            context.CancellationToken
        );
        await transaction.CommitAsync(context.CancellationToken);
    }

    private static async Task StepAsync(RowReader reader, CancellationToken cancellationToken)
    {
        do
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                for (int i = 0; i < reader.FieldCount; i++)
                {
                    _ = reader.GetFieldName(i);
                    _ = reader.IsNull(i);
                }
            }
        } while (await reader.NextResultAsync(cancellationToken));
    }

    // Answers every server token with the same short token, so the login's SSPI exchange runs on whatever the server
    // sends; an empty server token asks for the first one.
    private sealed class FixedAuthenticator : IIntegratedAuthenticator
    {
        private static readonly byte[] Token = [0x4E, 0x54, 0x4C, 0x4D, 0x53, 0x53, 0x50, 0x00];

        public ReadOnlyMemory<byte> Next(ReadOnlySpan<byte> serverToken, out NegotiateAuthenticationStatusCode status)
        {
            status = NegotiateAuthenticationStatusCode.ContinueNeeded;
            return Token;
        }

        public void Dispose() { }
    }
}

// Returns at most `chunk` bytes per read of the server's bytes and accepts the driver's requests, which the server
// ignores.
internal sealed class ChunkedServerStream(Stream server, int chunk) : Stream
{
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count) => server.Read(buffer, offset, Math.Min(count, chunk));

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
        server.ReadAsync(buffer[..Math.Min(buffer.Length, chunk)], cancellationToken);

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

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            server.Dispose();
        base.Dispose(disposing);
    }
}
