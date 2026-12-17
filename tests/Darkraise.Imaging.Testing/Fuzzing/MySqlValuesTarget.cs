using System.Buffers.Binary;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.MySql;
using Darkraise.Data.Drivers.MySql.Protocol;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>data-mysql-values</c> target: a kind byte, a type byte, a flags byte, a column-length byte, then the payload of
/// one row. The type byte picks the column's type from every type the driver names; the flags pick the protocol (bit 0: text, else
/// binary), an unsigned column (bit 1), the binary character set rather than utf8mb4 (bit 2), the GUID format
/// <see cref="MySqlGuidFormat.Binary16"/> (bit 3) and the column's decimals (bits 4 to 7); the length byte is the
/// column's declared length, which tells BIT(1) apart. The server's answer (one
/// column of that type, the row, the end of rows) is read through a command's reader and the getter of the chosen
/// <see cref="ScalarKind"/>, so a value meets every decoder of both protocols, and every getter meets every type (the
/// seeds read INT and BIGINT columns through the Boolean getter in both protocols). A
/// kind byte of <see cref="ScriptSelector"/> or more instead takes every byte after it as the server's whole answer to
/// a script, read by the connection's script loop.
/// </summary>
public static class MySqlValuesTarget
{
    /// <summary>libfuzzer-dotnet's input ceiling: a larger input returns before the reader.</summary>
    public const int MaxInputBytes = 1_048_576;

    /// <summary>The lowest kind byte that runs the script path.</summary>
    public const byte ScriptSelector = 0xC0;

    private const int Limit = 1_048_576;

    private const ushort Utf8mb4 = 255;
    private const ushort BinaryCharset = 63;

    // An input's type byte indexes this table: a new type goes last, so the committed corpus keeps its low bytes' types.
    internal static ReadOnlySpan<byte> Types =>
        [
            ColumnTypes.Decimal,
            ColumnTypes.Tiny,
            ColumnTypes.Short,
            ColumnTypes.Long,
            ColumnTypes.Float,
            ColumnTypes.Double,
            ColumnTypes.Null,
            ColumnTypes.Timestamp,
            ColumnTypes.LongLong,
            ColumnTypes.Int24,
            ColumnTypes.Date,
            ColumnTypes.Time,
            ColumnTypes.DateTime,
            ColumnTypes.Year,
            ColumnTypes.VarChar,
            ColumnTypes.Bit,
            ColumnTypes.Vector,
            ColumnTypes.Json,
            ColumnTypes.NewDecimal,
            ColumnTypes.Enum,
            ColumnTypes.Set,
            ColumnTypes.TinyBlob,
            ColumnTypes.MediumBlob,
            ColumnTypes.LongBlob,
            ColumnTypes.Blob,
            ColumnTypes.VarString,
            ColumnTypes.String,
            ColumnTypes.Geometry,
        ];

    public static FuzzTarget Target { get; } =
        new(
            "data-mysql-values",
            [PostgresMessagesTarget.Prefix],
            [
                "tests/Darkraise.Imaging.Testing/Fuzzing/MySqlValuesTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/MySqlPacketsTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/PostgresMessagesTarget.cs",
                "src/Darkraise/Data/Drivers/MySql",
                "src/Darkraise/Data/Drivers/DatabaseCommand.cs",
                "src/Darkraise/Data/Drivers/DatabaseConnection.cs",
                "src/Darkraise/Data/Drivers/ParameterWriter.cs",
                "src/Darkraise/Data/Drivers/RowReader.cs",
                "src/Darkraise/Data/Drivers/ScalarKind.cs",
                .. MySqlPacketsTarget.SharedSources,
            ],
            PostgresMessagesTarget.Budgets(Limit),
            null,
            false,
            Run,
            e => e is DatabaseException or InvalidCastException
        );

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.IsEmpty || input.Length - 1 > MaxInputBytes)
            return;
        // The stream completes every read at once, so the awaits below finish on the oracle's thread.
        if (input.Span[0] >= ScriptSelector)
        {
            RunScriptAsync(input[1..], context).GetAwaiter().GetResult();
            return;
        }

        if (input.Length < 4)
            return;
        var kind = (ScalarKind)(input.Span[0] % Enum.GetValues<ScalarKind>().Length);
        byte type = Types[input.Span[1] % Types.Length];
        RunAsync(kind, type, input.Span[2], input.Span[3], input[4..], context).GetAwaiter().GetResult();
    }

    private static async Task RunAsync(
        ScalarKind kind,
        byte type,
        byte flags,
        byte length,
        ReadOnlyMemory<byte> row,
        FuzzContext context
    )
    {
        bool text = (flags & 1) != 0;
        MySqlSourceOptions options = MySqlPacketsTarget.Options(Limit);
        options.ForceTextProtocolForTest = text;
        options.GuidFormat = (flags & 8) != 0 ? MySqlGuidFormat.Binary16 : MySqlGuidFormat.Char36;
        byte[] column = Column(
            type,
            length,
            (flags & 2) != 0 ? ColumnFlags.Unsigned : (ushort)0,
            (flags & 4) != 0 ? BinaryCharset : Utf8mb4,
            (byte)(flags >> 4)
        );
        using var stream = new FuzzServerStream(Answer(text, column, row.Span));
        await using MySqlConnection connection = MySqlConnection.ForStream(stream, options);
        await using RowReader reader = await connection.CreateCommand("SELECT v").ExecuteReaderAsync(context.CancellationToken);
        context.MarkIdentifyDone();
        while (await reader.ReadAsync(context.CancellationToken))
        {
            // As the module's provider reads, then as a plain driver connection does. The provider's way comes first:
            // it rounds the decimals the other one refuses, and a refusal ends the run.
            foreach (bool provider in (ReadOnlySpan<bool>)[true, false])
            {
                connection.RoundsDecimals = provider;
                connection.DateTimeReadKind = provider ? DateTimeKind.Utc : DateTimeKind.Unspecified;
                Read(reader, kind);
            }
        }
    }

    private static async Task RunScriptAsync(ReadOnlyMemory<byte> server, FuzzContext context)
    {
        using var stream = new FuzzServerStream(server);
        await using MySqlConnection connection = MySqlConnection.ForStream(stream, MySqlPacketsTarget.Options(Limit));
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

    // The binary protocol answers COM_STMT_PREPARE (PREPARE_OK and the column's definition) and then COM_STMT_EXECUTE;
    // the text protocol answers COM_QUERY alone. Each result is the column count, the definition, the row and the OK
    // that ends the rows.
    private static byte[] Answer(bool text, byte[] column, ReadOnlySpan<byte> row)
    {
        var answer = new List<byte>();
        if (!text)
        {
            Packet(answer, 1, [0, 1, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0]);
            Packet(answer, 2, column);
        }

        Packet(answer, 1, [1]);
        Packet(answer, 2, column);
        Packet(answer, 3, row);
        Packet(answer, 4, [PacketHeaders.Eof, 0, 0, 2, 0, 0, 0]);
        return [.. answer];
    }

    // A column definition (Protocol::ColumnDefinition41) named v.
    private static byte[] Column(byte type, byte length, ushort flags, ushort charset, byte decimals)
    {
        var column = new List<byte>();
        foreach (string part in new[] { "def", "fuzz", "t", "t", "v", "v" })
        {
            column.Add((byte)part.Length);
            column.AddRange(System.Text.Encoding.ASCII.GetBytes(part));
        }

        column.Add(0x0C);
        Span<byte> fixedPart = stackalloc byte[12];
        BinaryPrimitives.WriteUInt16LittleEndian(fixedPart, charset);
        BinaryPrimitives.WriteUInt32LittleEndian(fixedPart[2..], length);
        fixedPart[6] = type;
        BinaryPrimitives.WriteUInt16LittleEndian(fixedPart[7..], flags);
        fixedPart[9] = decimals;
        column.AddRange(fixedPart);
        return [.. column];
    }

    // A physical packet: the 3-byte length, the sequence id, the payload; the payload stays under MaxPayload.
    private static void Packet(List<byte> to, byte sequenceId, ReadOnlySpan<byte> payload)
    {
        to.Add((byte)payload.Length);
        to.Add((byte)(payload.Length >> 8));
        to.Add((byte)(payload.Length >> 16));
        to.Add(sequenceId);
        to.AddRange(payload);
    }
}
