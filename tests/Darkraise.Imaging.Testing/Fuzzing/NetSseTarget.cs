using Darkraise.Net.Sse;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>net-sse</c> target: two selector bytes, then what a server sends as an event stream. An odd first byte bounds a line
/// to 1 KiB, and with it the data of one event to eight times that; an even one leaves the default. The second byte is the
/// most bytes that one read returns, 0 for no limit. The stream is read twice, whole and in such pieces.
/// </summary>
/// <remarks>
/// These are findings too: readings that differ in an event or in how they end, and an event that the standard rules out, whose
/// type is empty, whose text holds a line end it cannot hold, whose id holds a NUL or whose time is negative.
/// </remarks>
public static class NetSseTarget
{
    /// <summary>libfuzzer-dotnet's input ceiling: a larger input returns before the reader.</summary>
    public const int MaxInputBytes = 1_048_576;

    // The default bound is as long as the longest input, so this is the one that an input can pass.
    private const int ShortLineBytes = 1_024;

    // The module takes nothing from the pools that the oracle counts, so what the thread allocates is the one budget. The most is
    // an event for every eight bytes, with its text once as it was decoded and once in the event, in each of two readings.
    private const long HeapCeiling = 67_108_864;

    /// <summary>The target.</summary>
    public static FuzzTarget Target { get; } =
        new(
            "net-sse",
            ["Darkraise.Net.Sse"],
            [
                "tests/Darkraise.Imaging.Testing/Fuzzing/NetSseTarget.cs",
                "src/Darkraise/Net/Sse/SseReader.cs",
                "src/Darkraise/Net/Sse/ServerSentEvent.cs",
                // Its SplitReadStream.
                "tests/Darkraise.Imaging.Testing/Fuzzing/MySqlPacketsTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            new FuzzBudgets(0, 0, 0, HeapCeiling),
            "net-sse.dict",
            false,
            Run,
            e => e is InvalidDataException
        );

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length < 2 || input.Length > MaxInputBytes)
            return;
        context.MarkIdentifyDone();
        int maxLineBytes = input.Span[0] % 2 == 0 ? SseReader.DefaultMaxLineBytes : ShortLineBytes;
        int chunk = input.Span[1] == 0 ? int.MaxValue : input.Span[1];
        // The streams complete every read at once, so the awaits below finish on the oracle's thread.
        RunAsync(input[2..].ToArray(), maxLineBytes, chunk, context.CancellationToken).GetAwaiter().GetResult();
    }

    private static async Task RunAsync(byte[] body, int maxLineBytes, int chunk, CancellationToken cancellation)
    {
        Reading whole = await ReadAsync(new MemoryStream(body), maxLineBytes, cancellation);
        Reading pieces = await ReadAsync(new SplitReadStream(new MemoryStream(body), chunk), maxLineBytes, cancellation);
        if (!whole.Events.SequenceEqual(pieces.Events) || whole.Refusal?.Message != pieces.Refusal?.Message)
        {
            throw new InvalidOperationException(
                $"The stream gives {whole} in one piece and {pieces} in pieces of at most {chunk} bytes."
            );
        }

        if (whole.Events.Find(IsImpossible) is { } impossible)
            throw new InvalidOperationException($"No stream holds the event {impossible}.");
        if (whole.Refusal is { } refusal)
            throw refusal;
    }

    private static async Task<Reading> ReadAsync(Stream stream, int maxLineBytes, CancellationToken cancellation)
    {
        List<ServerSentEvent> events = [];
        try
        {
            await foreach (ServerSentEvent received in SseReader.ReadAsync(stream, maxLineBytes, cancellation))
                events.Add(received);
        }
        catch (InvalidDataException refusal)
        {
            return new Reading(events, refusal);
        }

        return new Reading(events, null);
    }

    private static bool IsImpossible(ServerSentEvent received) =>
        received.Event.AsSpan().ContainsAny('\r', '\n')
        || received.Event.Length == 0
        || received.Data.Contains('\r')
        || received.Id is { } id && id.AsSpan().ContainsAny('\r', '\n', '\0')
        || received.Retry < 0;

    // The events of one reading, and what ended it before the stream did.
    private sealed record Reading(List<ServerSentEvent> Events, InvalidDataException? Refusal)
    {
        public override string ToString() => $"{Events.Count} events and {Refusal?.Message ?? "its end"}";
    }
}
