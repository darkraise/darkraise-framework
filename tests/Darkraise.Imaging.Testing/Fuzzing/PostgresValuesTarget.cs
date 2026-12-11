using System.Buffers.Binary;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Postgres;
using Darkraise.Data.Drivers.Postgres.Types;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>data-postgres-values</c> target: a kind byte, a type byte, then one binary column value. The type byte picks
/// the column's server type from every type the driver names; the server's answer (one column of that type, one row
/// holding the value) is read through a command's reader and the getter of the chosen <see cref="ScalarKind"/>, so a
/// value meets every codec, and every getter meets every type. A kind byte of <see cref="ScriptSelector"/> or more
/// instead takes every byte after it as the server's whole answer to a script's simple Query, read by the
/// connection's script loop: results, rows, command tags, errors, copy responses and ReadyForQuery.
/// </summary>
public static class PostgresValuesTarget
{
    /// <summary>libfuzzer-dotnet's input ceiling: a larger input returns before the reader.</summary>
    public const int MaxInputBytes = 1_048_576;

    /// <summary>The lowest kind byte that runs the script path.</summary>
    public const byte ScriptSelector = 0xC0;

    // An input's type byte indexes this table: a new type goes last, so the committed corpus keeps its low bytes' types.
    internal static ReadOnlySpan<uint> Types =>
        [
            TypeOids.Bool,
            TypeOids.Bytea,
            TypeOids.Name,
            TypeOids.Int8,
            TypeOids.Int2,
            TypeOids.Int4,
            TypeOids.Text,
            TypeOids.Json,
            TypeOids.Xml,
            TypeOids.Float4,
            TypeOids.Float8,
            TypeOids.Unknown,
            TypeOids.Bpchar,
            TypeOids.Varchar,
            TypeOids.Date,
            TypeOids.Time,
            TypeOids.Timestamp,
            TypeOids.Timestamptz,
            TypeOids.Interval,
            TypeOids.Numeric,
            TypeOids.Uuid,
            TypeOids.Jsonb,
            TypeOids.Xid,
        ];

    public static FuzzTarget Target { get; } =
        new(
            "data-postgres-values",
            [PostgresMessagesTarget.Prefix],
            [
                "tests/Darkraise.Imaging.Testing/Fuzzing/PostgresValuesTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/PostgresMessagesTarget.cs",
                "src/Darkraise/Data/Drivers/Postgres",
                "src/Darkraise/Data/Drivers/DatabaseCommand.cs",
                "src/Darkraise/Data/Drivers/DatabaseConnection.cs",
                "src/Darkraise/Data/Drivers/ParameterWriter.cs",
                "src/Darkraise/Data/Drivers/RowReader.cs",
                "src/Darkraise/Data/Drivers/ScalarKind.cs",
                .. PostgresMessagesTarget.SharedSources,
            ],
            PostgresMessagesTarget.Budgets(PostgresMessagesTarget.MessageMaxRequest),
            null,
            false,
            Run,
            e => e is DatabaseException or InvalidCastException
        );

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length < 2 || input.Length - 2 > MaxInputBytes)
            return;
        // The stream completes every read at once, so the awaits below finish on the oracle's thread.
        if (input.Span[0] >= ScriptSelector)
        {
            RunScriptAsync(input[1..], context).GetAwaiter().GetResult();
            return;
        }

        var kind = (ScalarKind)(input.Span[0] % (Enum.GetValues<ScalarKind>().Length));
        uint type = Types[input.Span[1] % Types.Length];
        RunAsync(kind, type, input[2..], context).GetAwaiter().GetResult();
    }

    private static async Task RunAsync(ScalarKind kind, uint type, ReadOnlyMemory<byte> value, FuzzContext context)
    {
        using var stream = new FuzzServerStream(Answer(type, value.Span));
        await using PostgresConnection connection = PostgresConnection.ForStream(stream, PostgresMessagesTarget.Options());
        await using RowReader reader = await connection.CreateCommand("SELECT v").ExecuteReaderAsync(context.CancellationToken);
        context.MarkIdentifyDone();
        while (await reader.ReadAsync(context.CancellationToken))
            Read(reader, kind);
    }

    private static async Task RunScriptAsync(ReadOnlyMemory<byte> server, FuzzContext context)
    {
        using var stream = new FuzzServerStream(server);
        await using PostgresConnection connection = PostgresConnection.ForStream(stream, PostgresMessagesTarget.Options());
        context.MarkIdentifyDone();
        await connection.ExecuteScriptAsync("SELECT v", context.CancellationToken);
    }

    private static void Read(RowReader reader, ScalarKind kind)
    {
        if (reader.IsNull(0))
            return;
        _ = kind switch
        {
            ScalarKind.Boolean => reader.GetBoolean(0),
            ScalarKind.Int16 => reader.GetInt16(0),
            ScalarKind.Int32 => reader.GetInt32(0),
            ScalarKind.Int64 => reader.GetInt64(0),
            ScalarKind.Single => reader.GetSingle(0),
            ScalarKind.Double => reader.GetDouble(0),
            ScalarKind.Decimal => reader.GetDecimal(0),
            ScalarKind.String => reader.GetString(0),
            ScalarKind.Bytes => reader.GetBytes(0),
            ScalarKind.Guid => reader.GetGuid(0),
            ScalarKind.DateOnly => reader.GetDateOnly(0),
            ScalarKind.TimeOnly => reader.GetTimeOnly(0),
            ScalarKind.DateTime => reader.GetDateTime(0),
            ScalarKind.DateTimeOffset => reader.GetDateTimeOffset(0),
            ScalarKind.TimeSpan => (object)reader.GetTimeSpan(0),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
    }

    // ParseComplete, BindComplete, a one-column RowDescription in binary format, one DataRow holding the value, the
    // command tag and ReadyForQuery.
    private static byte[] Answer(uint type, ReadOnlySpan<byte> value)
    {
        var answer = new List<byte>();
        Message(answer, '1', []);
        Message(answer, '2', []);
        var column = new List<byte>();
        Int16(column, 1);
        column.AddRange("v\0"u8);
        Int32(column, 0);
        Int16(column, 0);
        Int32(column, (int)type);
        Int16(column, -1);
        Int32(column, -1);
        Int16(column, 1);
        Message(answer, 'T', [.. column]);
        var row = new List<byte>();
        Int16(row, 1);
        Int32(row, value.Length);
        row.AddRange(value);
        Message(answer, 'D', [.. row]);
        Message(answer, 'C', "SELECT 1\0"u8);
        Message(answer, 'Z', "I"u8);
        return [.. answer];
    }

    private static void Message(List<byte> to, char type, ReadOnlySpan<byte> body)
    {
        to.Add((byte)type);
        Int32(to, body.Length + 4);
        to.AddRange(body);
    }

    private static void Int16(List<byte> to, short value)
    {
        Span<byte> bytes = stackalloc byte[2];
        BinaryPrimitives.WriteInt16BigEndian(bytes, value);
        to.AddRange(bytes);
    }

    private static void Int32(List<byte> to, int value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(bytes, value);
        to.AddRange(bytes);
    }
}
