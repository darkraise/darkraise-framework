using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.MySql;
using Darkraise.Data.Drivers.MySql.Authentication;
using Darkraise.Data.Drivers.MySql.Protocol;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>data-mysql-packets</c> target: a selector byte, then what a MySQL server sends. The selector modulo 3 picks
/// the path: 0 runs the login (the handshake or a first-packet ERR, then the authentication exchange: auth switch,
/// auth-more-data, OK or ERR); 1 reads the answer to a text query through the connection (OK, ERR and EOF packets with
/// session-state data, column definitions, text rows, several results, the <c>LOCAL INFILE</c> header); 2 runs a
/// command through the connection (the prepare answer, the execute answer's column definitions and binary rows, every
/// result).
/// </summary>
public static class MySqlPacketsTarget
{
    /// <summary>libfuzzer-dotnet's input ceiling: a larger input returns before the reader.</summary>
    public const int MaxInputBytes = 1_048_576;

    // Above MaxPayload, so a physical packet of MaxPayload bytes is accepted and the reader starts the continued
    // packet's assembly; under the input ceiling its second piece never arrives, so the largest request is the
    // assembly's first rental.
    private const int Limit = 2 * PacketReader.MaxPayload;

    internal const long MaxRequest = PacketReader.MaxPayload;

    internal static readonly string[] SharedSources =
    [
        "src/Darkraise/Data/Drivers/DatabaseBuffers.cs",
        "src/Darkraise/Data/Drivers/DatabaseLimits.cs",
        "src/Darkraise/Data/Drivers/DatabaseException.cs",
        "src/Darkraise/Data/Drivers/DatabaseProtocolException.cs",
        "src/Darkraise/Data/Drivers/DatabaseConnectionException.cs",
        "src/Darkraise/Data/Drivers/DatabaseServerException.cs",
        "src/Darkraise/Data/Drivers/DatabaseTimeoutException.cs",
        "src/Darkraise/Data/Drivers/MySql/MySqlSourceOptions.cs",
        "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
        "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
        "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
    ];

    public static FuzzTarget Target { get; } =
        new(
            "data-mysql-packets",
            [PostgresMessagesTarget.Prefix],
            [
                "tests/Darkraise.Imaging.Testing/Fuzzing/MySqlPacketsTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/PostgresMessagesTarget.cs",
                "src/Darkraise/Data/Drivers/MySql",
                "src/Darkraise/Data/Drivers/DatabaseCommand.cs",
                "src/Darkraise/Data/Drivers/DatabaseConnection.cs",
                "src/Darkraise/Data/Drivers/RowReader.cs",
                .. SharedSources,
            ],
            PostgresMessagesTarget.Budgets(MaxRequest),
            null,
            false,
            Run,
            e => e is DatabaseException || IsPlaceholderMismatch(e)
        );

    // The command runs with no parameters, so a prepare answer announcing placeholders meets the driver's refusal of a
    // caller who added too few: the server's count is the statement's own, and the caller's error is the right report.
    private static bool IsPlaceholderMismatch(Exception e) =>
        e.GetType() == typeof(ArgumentException) && e.Message.StartsWith("The statement has ", StringComparison.Ordinal);

    // Built per run, never in a static initializer: under a campaign, instrumented code may run only once the fuzzer's
    // trace map exists, and the options and limits are instrumented.
    internal static MySqlSourceOptions Options(int limit) =>
        new()
        {
            Server = "fuzz",
            Database = "fuzz",
            UserId = "fuzz",
            Password = "fuzz",
            SslMode = MySqlSslMode.None,
            AllowPublicKeyRetrieval = true,
            DefaultCommandTimeout = TimeSpan.Zero,
            Limits = new DatabaseLimits
            {
                MaxMessageBytes = limit,
                MaxRowBytes = limit,
                MaxFieldBytes = limit,
                MaxDrainBytes = 1_048_576,
                MaxColumns = 4096,
            },
        };

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.IsEmpty || input.Length - 1 > MaxInputBytes)
            return;
        // The stream completes every read at once, so the awaits below finish on the oracle's thread.
        Task run = (input.Span[0] % 3) switch
        {
            0 => LoginAsync(input[1..], context),
            1 => QueryAsync(input[1..], context),
            _ => CommandAsync(input[1..], context),
        };
        run.GetAwaiter().GetResult();
    }

    // The login as MySqlConnection.StartAsync runs it, without TLS: the handshake, the response, the exchange.
    private static async Task LoginAsync(ReadOnlyMemory<byte> server, FuzzContext context)
    {
        MySqlSourceOptions options = Options(Limit);
        CancellationToken cancellation = context.CancellationToken;
        using var stream = new FuzzServerStream(server);
        using var reader = new PacketReader(stream, options.Limits);
        using var writer = new PacketWriter();
        ReadOnlyMemory<byte> first = await reader.ReadAsync(PacketKind.Handshake, cancellation);
        if (!first.IsEmpty && first.Span[0] == PacketHeaders.Err)
        {
            _ = ServerErrors.ConnectFailure(ErrPacket.Parse(first.Span), options).Message;
            return;
        }

        Handshake handshake = Handshake.Parse(first.Span);
        handshake.Check();
        context.MarkIdentifyDone();
        uint flags = Handshake.ClientFlags(options);
        var flow = new AuthenticationFlow(options, isSecure: false, static (_, _) => ValueTask.CompletedTask);
        byte[] authData = flow.Begin(handshake.Plugin, handshake.PluginData);
        writer.SequenceId = reader.SequenceId;
        handshake.WriteResponse(writer, options, flags, authData);
        reader.SequenceId = writer.SequenceId;
        writer.Clear();
        if (await flow.CompleteAsync(reader, writer, long.MaxValue, cancellation) is { } refused)
            _ = ServerErrors.ConnectFailure(refused, options).Message;
    }

    // A driver statement over COM_QUERY, its answer read from sequence id 1 with every text field kept.
    private static async Task QueryAsync(ReadOnlyMemory<byte> server, FuzzContext context)
    {
        using var stream = new FuzzServerStream(server);
        await using MySqlConnection connection = MySqlConnection.ForStream(stream, Options(Limit));
        context.MarkIdentifyDone();
        _ = await connection.QueryTextAsync("SELECT v", context.CancellationToken);
    }

    private static async Task CommandAsync(ReadOnlyMemory<byte> server, FuzzContext context)
    {
        CancellationToken cancellation = context.CancellationToken;
        using var stream = new FuzzServerStream(server);
        await using MySqlConnection connection = MySqlConnection.ForStream(stream, Options(Limit));
        context.MarkIdentifyDone();
        await using RowReader reader = await connection.CreateCommand("SELECT v").ExecuteReaderAsync(cancellation);
        do
        {
            while (await reader.ReadAsync(cancellation))
            {
                for (int i = 0; i < reader.FieldCount; i++)
                {
                    _ = reader.GetFieldName(i);
                    _ = reader.IsNull(i);
                }
            }
        } while (await reader.NextResultAsync(cancellation));
    }
}
