using System.Text.Json.Nodes;
using Darkraise.Net.JsonRpc;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>net-jsonrpc</c> target: two selector bytes, then what the other side of a JSON-RPC connection sends. An even first
/// byte frames the messages as lines, an odd one with <c>Content-Length</c> headers. The second byte is the most bytes that one
/// read returns, 0 for no limit. The stream is taken apart twice, whole and in such pieces, and then each message is read.
/// </summary>
/// <remarks>
/// A connection itself has threads of its own and is not run. These are findings too: readings that differ in a message or in
/// how they end, a message that the framing or the bound rules out, any exception while a message is read, and a message whose
/// parts do not fit its kind.
/// </remarks>
public static class NetJsonRpcTarget
{
    /// <summary>
    /// The largest input run. It is over <see cref="MaxMessageBytes"/>, so that a message can be too long, and little more,
    /// because every second byte can be a message that is no JSON, which costs an exception.
    /// </summary>
    public const int MaxInputBytes = 81_920;

    /// <summary>The bound on one message.</summary>
    internal const int MaxMessageBytes = 65_536;

    // The module takes nothing from the pools that the oracle counts, so what the thread allocates is the one budget. The most
    // goes into the exceptions.
    private const long HeapCeiling = 268_435_456;

    /// <summary>The target.</summary>
    public static FuzzTarget Target { get; } =
        new(
            "net-jsonrpc",
            ["Darkraise.Net.JsonRpc"],
            [
                "tests/Darkraise.Imaging.Testing/Fuzzing/NetJsonRpcTarget.cs",
                // The files that it runs and not the folder, so that an edit of the connection does not void its campaign.
                "src/Darkraise/Net/JsonRpc/JsonRpcMessageReader.cs",
                "src/Darkraise/Net/JsonRpc/JsonRpcMessage.cs",
                "src/Darkraise/Net/JsonRpc/JsonRpcFraming.cs",
                // Its JsonRpcErrorCodes.
                "src/Darkraise/Net/JsonRpc/JsonRpcException.cs",
                // Its SplitReadStream.
                "tests/Darkraise.Imaging.Testing/Fuzzing/MySqlPacketsTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            new FuzzBudgets(0, 0, 0, HeapCeiling),
            "net-jsonrpc.dict",
            false,
            Run,
            e => e is InvalidDataException
        );

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length < 2 || input.Length > MaxInputBytes)
            return;
        context.MarkIdentifyDone();
        JsonRpcFraming framing = input.Span[0] % 2 == 0 ? JsonRpcFraming.NewlineDelimited : JsonRpcFraming.ContentLength;
        int chunk = input.Span[1] == 0 ? int.MaxValue : input.Span[1];
        // The streams complete every read at once, so the awaits below finish on the oracle's thread.
        RunAsync(input[2..].ToArray(), framing, chunk, context.CancellationToken).GetAwaiter().GetResult();
    }

    private static async Task RunAsync(byte[] sent, JsonRpcFraming framing, int chunk, CancellationToken cancellation)
    {
        Reading whole = await ReadAsync(new MemoryStream(sent), framing, cancellation);
        Reading pieces = await ReadAsync(new SplitReadStream(new MemoryStream(sent), chunk), framing, cancellation);
        if (!whole.IsSameAs(pieces))
        {
            throw new InvalidOperationException(
                $"The stream gives {whole} in one piece and {pieces} in pieces of at most {chunk} bytes."
            );
        }

        foreach (byte[]? payload in whole.Payloads)
        {
            cancellation.ThrowIfCancellationRequested();
            if (payload is null)
                continue;
            if (!FitsFraming(payload, framing))
                throw new InvalidOperationException($"The framing gives no message of these {payload.Length} bytes.");
            JsonRpcMessage message = JsonRpcMessage.Read(payload);
            if (!FitsKind(message))
                throw new InvalidOperationException($"The parts of a message do not fit its kind: {message}");
        }

        if (whole.Refusal is { } refusal)
            throw refusal;
    }

    private static async Task<Reading> ReadAsync(Stream stream, JsonRpcFraming framing, CancellationToken cancellation)
    {
        var reader = new JsonRpcMessageReader(stream, framing, MaxMessageBytes);
        List<byte[]?> payloads = [];
        try
        {
            while (true)
            {
                JsonRpcMessageReader.Status status = await reader.ReadAsync(cancellation);
                if (status == JsonRpcMessageReader.Status.End)
                    return new Reading(payloads, null);
                payloads.Add(status == JsonRpcMessageReader.Status.Message ? reader.Payload.ToArray() : null);
            }
        }
        catch (InvalidDataException refusal)
        {
            return new Reading(payloads, refusal);
        }
    }

    // A blank line is no message, and a header may announce one of no bytes.
    private static bool FitsFraming(byte[] payload, JsonRpcFraming framing) =>
        payload.Length <= MaxMessageBytes
        && (
            framing == JsonRpcFraming.ContentLength
            || !payload.AsSpan().Contains((byte)'\n') && payload.AsSpan().ContainsAnyExcept((byte)' ', (byte)'\t')
        );

    private static bool FitsKind(JsonRpcMessage message) =>
        message.Kind switch
        {
            JsonRpcMessageKind.Request => message
                is { Id: not null, Key: not null, Method: not null, ErrorCode: 0, Reason: null },
            JsonRpcMessageKind.Notification => message is { Id: null, Key: null, Method: not null, ErrorCode: 0, Reason: null },
            JsonRpcMessageKind.Response => message
                is { Id: not null, Key: not null, Method: null, Body: JsonObject, ErrorCode: 0, Reason: null },
            JsonRpcMessageKind.Ignored => message
                is { Id: null, Key: null, Method: null, Body: null, ErrorCode: 0, Reason: null },
            JsonRpcMessageKind.Rejected => message
                is {
                    Method: null,
                    Body: null,
                    ErrorCode: JsonRpcErrorCodes.ParseError or JsonRpcErrorCodes.InvalidRequest,
                    Reason: not null
                }
                && (message.Id is null) == (message.Key is null),
            _ => false,
        };

    // The messages of one reading, null for one that was too long, and what ended it before the stream did.
    private sealed record Reading(List<byte[]?> Payloads, InvalidDataException? Refusal)
    {
        public bool IsSameAs(Reading other) =>
            Refusal?.Message == other.Refusal?.Message
            && Payloads.Count == other.Payloads.Count
            && Payloads.Zip(other.Payloads).All(pair => AreSame(pair.First, pair.Second));

        public override string ToString() => $"{Payloads.Count} messages and {Refusal?.Message ?? "its end"}";

        private static bool AreSame(byte[]? first, byte[]? second) =>
            (first is null) == (second is null) && first.AsSpan().SequenceEqual(second);
    }
}
