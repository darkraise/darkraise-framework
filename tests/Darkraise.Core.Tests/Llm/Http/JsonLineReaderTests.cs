using System.Text;
using Darkraise.Llm.Http;

namespace Darkraise.Tests.Llm.Http;

public sealed class JsonLineReaderTests
{
    // F-OLL-S4 of the research.
    private const string OllamaError =
        "{\"model\":\"gemma4\",\"created_at\":\"2025-10-26T17:21:21.196249Z\",\"response\":\" Yes\",\"done\":false}\n"
        + "{\"error\":\"an error was encountered while running the model\"}\n";

    [Theory]
    [InlineData(int.MaxValue)]
    [InlineData(7)]
    [InlineData(1)]
    public async Task Each_line_is_a_value_however_the_bytes_arrive(int pieceBytes)
    {
        Assert.Equal(OllamaError.TrimEnd('\n').Split('\n'), await ReadAsync(OllamaError, pieceBytes));
        Assert.Equal(
            ["{\"a\":\"Привет, рейнджер 🚀\"}", "2"],
            await ReadAsync("{\"a\":\"Привет, рейнджер 🚀\"}\n2\n", pieceBytes)
        );
        Assert.Equal(["1", "2"], await ReadAsync("\uFEFF1\r\n\r\n \n2\r\n", pieceBytes));
        Assert.Empty(await ReadAsync("", pieceBytes));
    }

    [Theory]
    [InlineData("1\n{\"done\":true}", 2)]
    [InlineData("1\n{\"done\":tr", 1)]
    public async Task A_last_line_without_an_end_counts_when_it_is_whole(string text, int lines)
    {
        Assert.Equal(lines, (await ReadAsync(text)).Count);
    }

    [Theory]
    [InlineData("\"1234567\"\n1\n")]
    [InlineData("\"12345678\"")]
    [InlineData("\"12345678\"\n")]
    public async Task A_line_over_the_limit_is_refused(string text)
    {
        if (text.StartsWith("\"1234567\"", StringComparison.Ordinal))
            Assert.Equal(2, (await ReadAsync(text, 2, maxLineBytes: 9)).Count);
        else
            await Assert.ThrowsAsync<InvalidDataException>(() => ReadAsync(text, 2, maxLineBytes: 9));
    }

    private static async Task<List<string>> ReadAsync(string text, int pieceBytes = int.MaxValue, int maxLineBytes = 1024)
    {
        using var body = new StreamFixture(text, pieceBytes);
        var lines = new List<string>();
        await foreach (var line in JsonLineReader.ReadAsync(await body.ReadAsStreamAsync(), maxLineBytes, default))
            lines.Add(line);
        return lines;
    }
}
