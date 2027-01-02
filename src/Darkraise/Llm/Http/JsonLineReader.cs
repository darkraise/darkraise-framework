using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

namespace Darkraise.Llm.Http;

/// <summary>Reads a stream of JSON values that stand on one line each (NDJSON).</summary>
internal static class JsonLineReader
{
    private static ReadOnlySpan<byte> Utf8Bom => [0xEF, 0xBB, 0xBF];

    /// <summary>Reads lines until the stream ends.</summary>
    /// <param name="stream">The stream. It is not disposed.</param>
    /// <param name="maxLineBytes">The most bytes of one line.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>
    /// The lines without their ends, and none that is empty. A last line without an end is given only when it is a whole JSON value:
    /// otherwise the stream broke off inside it.
    /// </returns>
    /// <exception cref="InvalidDataException">A line is longer than the limit.</exception>
    internal static async IAsyncEnumerable<string> ReadAsync(
        Stream stream,
        int maxLineBytes,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        var line = new ArrayBufferWriter<byte>(256);
        var buffer = ArrayPool<byte>.Shared.Rent(8192);
        var isFirst = true;
        try
        {
            while (true)
            {
                var read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                if (read == 0)
                    break;

                for (var offset = 0; offset < read; )
                {
                    var end = buffer.AsSpan(offset, read - offset).IndexOf((byte)'\n');
                    var count = end < 0 ? read - offset : end;
                    if (line.WrittenCount + count > maxLineBytes)
                        throw new InvalidDataException($"A line of the response is longer than {maxLineBytes} bytes.");
                    line.Write(buffer.AsSpan(offset, count));
                    if (end < 0)
                        break;

                    offset += end + 1;
                    var text = TextOf(line.WrittenSpan, isFirst);
                    isFirst = false;
                    line.Clear();
                    if (text.Length > 0)
                        yield return text;
                }
            }

            var last = TextOf(line.WrittenSpan, isFirst);
            if (last.Length > 0 && IsWhole(last))
                yield return last;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static string TextOf(ReadOnlySpan<byte> line, bool isFirst)
    {
        if (isFirst && line.StartsWith(Utf8Bom))
            line = line[Utf8Bom.Length..];
        return Encoding.UTF8.GetString(line.Trim(" \t\r"u8));
    }

    private static bool IsWhole(string line)
    {
        try
        {
            JsonText.Parse(line);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
