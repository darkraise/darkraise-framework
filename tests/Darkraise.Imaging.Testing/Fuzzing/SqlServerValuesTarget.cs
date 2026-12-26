using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.SqlServer;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>data-sqlserver-values</c> target: a kind byte, then the tokens of a command's answer (<c>COLMETADATA</c>,
/// <c>ROW</c> or <c>NBCROW</c> tokens, the <c>DONE</c> family), which the target frames into tabular-result packets of
/// the session's packet size so that a mutation lands in a column's type information or a value rather than in the
/// framing. Every field of every row is read through the getter of the chosen <see cref="ScalarKind"/>, so a value
/// meets every decoder (integers, floats, <c>decimal</c> and money, text through its collation's code page, binary,
/// <c>uniqueidentifier</c>, the date and time family, <c>PLP</c> reassembly), and every getter meets every type,
/// the framed-but-unread ones included.
/// </summary>
public static class SqlServerValuesTarget
{
    /// <summary>libfuzzer-dotnet's input ceiling: a larger input returns before the reader.</summary>
    public const int MaxInputBytes = 1_048_576;

    private const int HeaderSize = 8;
    private const byte TabularResult = 0x04;

    public static FuzzTarget Target { get; } =
        new(
            "data-sqlserver-values",
            [PostgresMessagesTarget.Prefix],
            [
                "tests/Darkraise.Imaging.Testing/Fuzzing/SqlServerValuesTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/SqlServerTokensTarget.cs",
                "src/Darkraise/Data/Drivers/ParameterWriter.cs",
                "src/Darkraise/Data/Drivers/ScalarKind.cs",
                .. SqlServerTokensTarget.SharedSources,
            ],
            PostgresMessagesTarget.Budgets(SqlServerTokensTarget.MaxRequest),
            null,
            false,
            Run,
            e => e is DatabaseException or InvalidCastException
        );

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.IsEmpty || input.Length - 1 > MaxInputBytes)
            return;
        var kind = (ScalarKind)(input.Span[0] % Enum.GetValues<ScalarKind>().Length);
        // The stream completes every read at once, so the awaits below finish on the oracle's thread.
        RunAsync(kind, input[1..], context).GetAwaiter().GetResult();
    }

    private static async Task RunAsync(ScalarKind kind, ReadOnlyMemory<byte> tokens, FuzzContext context)
    {
        SqlServerSourceOptions options = SqlServerTokensTarget.Options();
        using var stream = new FuzzServerStream(Packets(tokens.Span, options.PacketSize));
        await using SqlServerConnection connection = SqlServerConnection.ForStream(stream, options);
        context.MarkIdentifyDone();
        await using RowReader reader = await connection.CreateCommand("SELECT v").ExecuteReaderAsync(context.CancellationToken);
        do
        {
            while (await reader.ReadAsync(context.CancellationToken))
            {
                // As the module's provider reads, then as a plain driver connection does. The provider's way comes first:
                // it rounds the decimals the other one refuses, and a refusal ends the run.
                foreach (bool provider in (ReadOnlySpan<bool>)[true, false])
                {
                    connection.RoundsDecimals = provider;
                    connection.DateTimeReadKind = provider ? DateTimeKind.Utc : DateTimeKind.Unspecified;
                    for (int i = 0; i < reader.FieldCount; i++)
                        Read(reader, i, kind);
                }
            }
        } while (await reader.NextResultAsync(context.CancellationToken));
    }

    private static void Read(RowReader reader, int ordinal, ScalarKind kind)
    {
        if (reader.IsNull(ordinal))
            return;
        _ = kind switch
        {
            ScalarKind.Boolean => reader.GetBoolean(ordinal),
            ScalarKind.Int16 => reader.GetInt16(ordinal),
            ScalarKind.Int32 => reader.GetInt32(ordinal),
            ScalarKind.Int64 => reader.GetInt64(ordinal),
            ScalarKind.Single => reader.GetSingle(ordinal),
            ScalarKind.Double => reader.GetDouble(ordinal),
            ScalarKind.Decimal => reader.GetDecimal(ordinal),
            ScalarKind.String => reader.GetString(ordinal),
            ScalarKind.Bytes => reader.GetBytes(ordinal),
            ScalarKind.Guid => reader.GetGuid(ordinal),
            ScalarKind.DateOnly => reader.GetDateOnly(ordinal),
            ScalarKind.TimeOnly => reader.GetTimeOnly(ordinal),
            ScalarKind.DateTime => reader.GetDateTime(ordinal),
            ScalarKind.DateTimeOffset => reader.GetDateTimeOffset(ordinal),
            ScalarKind.TimeSpan => (object)reader.GetTimeSpan(ordinal),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
    }

    // The tokens as one tabular-result message: full packets of packetSize bytes, the last one marked EndOfMessage.
    private static byte[] Packets(ReadOnlySpan<byte> payload, int packetSize)
    {
        int chunk = packetSize - HeaderSize;
        int count = Math.Max(1, (payload.Length + chunk - 1) / chunk);
        byte[] packets = new byte[payload.Length + count * HeaderSize];
        int written = 0;
        for (int i = 0; i < count; i++)
        {
            int length = Math.Min(chunk, payload.Length - i * chunk);
            Span<byte> header = packets.AsSpan(written, HeaderSize);
            header[0] = TabularResult;
            header[1] = (byte)(i == count - 1 ? 0x01 : 0x00);
            header[2] = (byte)((length + HeaderSize) >> 8);
            header[3] = (byte)(length + HeaderSize);
            header[6] = (byte)(i + 1);
            payload.Slice(i * chunk, length).CopyTo(packets.AsSpan(written + HeaderSize));
            written += HeaderSize + length;
        }

        return packets;
    }
}
