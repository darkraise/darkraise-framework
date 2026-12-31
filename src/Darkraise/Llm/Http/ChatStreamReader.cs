using System.Runtime.CompilerServices;
using Darkraise.Net.Sse;

namespace Darkraise.Llm.Http;

/// <summary>Cuts a streamed answer into the pieces that an <see cref="IStreamAssembler"/> takes.</summary>
internal static class ChatStreamReader
{
    /// <summary>
    /// The most bytes of one line. The default of <see cref="SseReader"/> is too short for an event that repeats the whole answer.
    /// </summary>
    internal const int MaxLineBytes = 16 * 1024 * 1024;

    private const string EndSentinel = "[DONE]";

    /// <summary>Reads pieces until the stream ends or the sentinel <c>[DONE]</c> comes.</summary>
    /// <exception cref="InvalidDataException">A line is longer than the limit.</exception>
    internal static async IAsyncEnumerable<string> ReadAsync(
        Stream stream,
        ChatStreamFormat format,
        int maxLineBytes,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        if (format == ChatStreamFormat.JsonLines)
        {
            await foreach (var line in JsonLineReader.ReadAsync(stream, maxLineBytes, cancellationToken).ConfigureAwait(false))
                yield return line;
            yield break;
        }

        await foreach (var item in SseReader.ReadAsync(stream, maxLineBytes, cancellationToken).ConfigureAwait(false))
        {
            if (item.Data == EndSentinel)
                yield break;
            yield return item.Data;
        }
    }
}
