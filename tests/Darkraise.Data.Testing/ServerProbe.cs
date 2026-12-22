using System.Buffers.Binary;
using System.Net.Sockets;
using System.Text;

namespace Darkraise.Data.Testing;

/// <summary>
/// Opens a connection to a database server and reads the first answer of its own protocol, with no driver: enough to
/// tell that the announced server is there and which version it is.
/// </summary>
public static class ServerProbe
{
    private const int MaximumAnswer = 4096;
    private const int TdsHeader = 8;
    private const byte TdsPrelogin = 0x12;
    private const byte TdsResponse = 0x04;
    private const byte MySqlProtocol10 = 0x0A;

    // SSLRequest: length 8, code 80877103.
    private static readonly byte[] PostgresRequest = [0x00, 0x00, 0x00, 0x08, 0x04, 0xD2, 0x16, 0x2F];

    // PRELOGIN with the VERSION option (six zero bytes) and the ENCRYPTION option set to "not supported".
    private static readonly byte[] SqlServerRequest =
    [
        TdsPrelogin,
        0x01,
        0x00,
        0x1A,
        0x00,
        0x00,
        0x01,
        0x00,
        0x00,
        0x00,
        0x0B,
        0x00,
        0x06,
        0x01,
        0x00,
        0x11,
        0x00,
        0x01,
        0xFF,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x02,
    ];

    private static readonly Dictionary<string, int> SqlServerMajorVersions = new()
    {
        ["2025"] = 17,
        ["2022"] = 16,
        ["2019"] = 15,
    };

    public static TimeSpan DefaultLimit { get; } = TimeSpan.FromSeconds(5);

    public static Task<string?> OpenAsync(DatabaseServer server, CancellationToken cancellation) =>
        OpenAsync(server, DefaultLimit, cancellation);

    /// <summary>
    /// The version the server's first answer reports, or null for PostgreSQL, whose first answer carries none.
    /// </summary>
    /// <exception cref="BehaviourFailedException">The peer is not that server, or gave no answer within the limit.</exception>
    public static async Task<string?> OpenAsync(DatabaseServer server, TimeSpan limit, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(server);
        cancellation.ThrowIfCancellationRequested();
        byte[] request = server.Provider switch
        {
            "postgres" => PostgresRequest,
            "mysql" => [],
            "sqlserver" => SqlServerRequest,
            _ => throw new BehaviourFailedException($"{server.Id}: unknown provider {server.Provider}"),
        };

        using CancellationTokenSource limited = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limited.CancelAfter(limit);
        byte[] answer = new byte[MaximumAnswer];
        int received = 0;
        try
        {
            using TcpClient client = new();
            await client.ConnectAsync(server.Host, server.Port, limited.Token).ConfigureAwait(false);
            NetworkStream stream = client.GetStream();
            if (request.Length > 0)
                await stream.WriteAsync(request, limited.Token).ConfigureAwait(false);
            while (received < answer.Length && !IsWhole(server.Provider, answer.AsSpan(0, received)))
            {
                int read = await stream.ReadAsync(answer.AsMemory(received), limited.Token).ConfigureAwait(false);
                if (read == 0)
                    break;
                received += read;
            }
            if (received == 0)
                throw new BehaviourFailedException($"{server.Id}: the peer closed the connection without an answer");
            return Parse(server.Provider, answer.AsSpan(0, received));
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            string arrived = received > 0 ? $"; received {Convert.ToHexString(answer, 0, Math.Min(16, received))}" : "";
            throw new BehaviourFailedException($"{server.Id}: no answer within {limit.TotalMilliseconds:0} ms{arrived}");
        }
        catch (SocketException exception)
        {
            throw new BehaviourFailedException($"{server.Id}: no connection to {server.Host}:{server.Port}: {exception.Message}");
        }
        catch (IOException exception)
        {
            throw new BehaviourFailedException($"{server.Id}: the connection broke: {exception.Message}");
        }
        catch (FormatException exception)
        {
            throw new BehaviourFailedException($"{server.Id}: {exception.Message}");
        }
    }

    public static bool VersionMatches(string provider, string label, string reported)
    {
        ArgumentNullException.ThrowIfNull(reported);
        string leadingDigits = reported[..reported.TakeWhile(char.IsAsciiDigit).Count()];
        return provider switch
        {
            "postgres" => leadingDigits == label,
            "mysql" => reported.StartsWith(label + ".", StringComparison.Ordinal),
            "sqlserver" => SqlServerMajorVersions.TryGetValue(label, out int major)
                && int.TryParse(leadingDigits, out int reportedMajor)
                && reportedMajor == major,
            _ => false,
        };
    }

    internal static void ParsePostgres(ReadOnlySpan<byte> answer)
    {
        if (answer.Length != 1 || (answer[0] != (byte)'S' && answer[0] != (byte)'N'))
            throw Malformed("not the one byte S or N that answers an SSLRequest", answer);
    }

    internal static string ParseMySql(ReadOnlySpan<byte> packet)
    {
        if (packet.Length < 5)
            throw Malformed("shorter than a MySQL packet header", packet);
        int length = packet[0] | packet[1] << 8 | packet[2] << 16;
        if (packet[4] != MySqlProtocol10)
            throw Malformed("not a MySQL protocol 10 handshake", packet);
        if (packet.Length < 4 + length)
            throw Malformed($"a MySQL packet shorter than the {length} bytes it declares", packet);
        ReadOnlySpan<byte> version = packet[5..(4 + length)];
        int end = version.IndexOf((byte)0);
        if (end < 0)
            throw Malformed("a MySQL handshake whose version does not end", packet);
        return Encoding.ASCII.GetString(version[..end]);
    }

    internal static string ParseSqlServer(ReadOnlySpan<byte> packet)
    {
        if (packet.Length < TdsHeader || packet[0] != TdsResponse)
            throw Malformed("not a TDS response packet", packet);
        int length = BinaryPrimitives.ReadUInt16BigEndian(packet[2..]);
        if (length < TdsHeader || packet.Length < length)
            throw Malformed($"a TDS packet shorter than the {length} bytes it declares", packet);
        ReadOnlySpan<byte> payload = packet[TdsHeader..length];
        string? version = null;
        for (int option = 0; ; option += 5)
        {
            if (option >= payload.Length)
                throw Malformed("a PRELOGIN response whose option table does not end", packet);
            if (payload[option] == 0xFF)
                break;
            if (option + 5 > payload.Length)
                throw Malformed("a PRELOGIN response whose option table does not end", packet);
            if (payload[option] != 0x00)
                continue;
            int offset = BinaryPrimitives.ReadUInt16BigEndian(payload[(option + 1)..]);
            int size = BinaryPrimitives.ReadUInt16BigEndian(payload[(option + 3)..]);
            if (size < 2 || offset + size > payload.Length)
                throw Malformed("a PRELOGIN response whose VERSION option points outside the packet", packet);
            version = $"{payload[offset]}.{payload[offset + 1]}";
        }
        return version ?? throw Malformed("a PRELOGIN response with no VERSION option", packet);
    }

    // True once the answer is as long as it says it is, or once it cannot be this provider's answer at all.
    private static bool IsWhole(string provider, ReadOnlySpan<byte> answer) =>
        provider switch
        {
            "postgres" => answer.Length >= 1,
            "mysql" => answer.Length >= 5
                && (answer[4] != MySqlProtocol10 || answer.Length >= 4 + (answer[0] | answer[1] << 8 | answer[2] << 16)),
            _ => answer.Length >= 1
                && (
                    answer[0] != TdsResponse
                    || (answer.Length >= TdsHeader && answer.Length >= BinaryPrimitives.ReadUInt16BigEndian(answer[2..]))
                ),
        };

    private static string? Parse(string provider, ReadOnlySpan<byte> answer)
    {
        switch (provider)
        {
            case "postgres":
                ParsePostgres(answer);
                return null;
            case "mysql":
                return ParseMySql(answer);
            default:
                return ParseSqlServer(answer);
        }
    }

    private static FormatException Malformed(string what, ReadOnlySpan<byte> received) =>
        new(
            received.IsEmpty
                ? $"{what}; received nothing"
                : $"{what}; received {Convert.ToHexString(received[..Math.Min(16, received.Length)])}"
        );
}
