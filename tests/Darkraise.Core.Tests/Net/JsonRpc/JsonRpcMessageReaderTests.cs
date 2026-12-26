using System.IO.Pipelines;
using System.Text;
using Darkraise.Net.JsonRpc;

namespace Darkraise.Tests.Net.JsonRpc;

public sealed class JsonRpcMessageReaderTests
{
    [Theory]
    [InlineData(JsonRpcFraming.NewlineDelimited)]
    [InlineData(JsonRpcFraming.ContentLength)]
    public async Task ReadAsync_LetsGoOfALargeBufferBeforeItWaitsForTheNextMessage(JsonRpcFraming framing)
    {
        // No threshold: the long message is written before anything reads.
        var input = new Pipe(new PipeOptions(pauseWriterThreshold: 0));
        var reader = new JsonRpcMessageReader(input.Reader.AsStream(), framing, 8 * 1024 * 1024);
        await WriteMessageAsync(new string('x', 2 * 1024 * 1024));
        Assert.Equal(JsonRpcMessageReader.Status.Message, await reader.ReadAsync(TestTimeout.Token));
        Assert.Equal(2 * 1024 * 1024, reader.Payload.Length);
        Assert.InRange(reader.MessageCapacity, 2 * 1024 * 1024, int.MaxValue);

        var next = reader.ReadAsync(TestTimeout.Token).AsTask();

        Assert.False(next.IsCompleted);
        Assert.InRange(reader.MessageCapacity, 1, JsonRpcMessageReader.MaxKeptMessageBytes);
        await WriteMessageAsync("small");
        Assert.Equal(JsonRpcMessageReader.Status.Message, await next);
        Assert.Equal("small", Encoding.UTF8.GetString(reader.Payload.Span));
        await input.Writer.CompleteAsync();

        async Task WriteMessageAsync(string message)
        {
            var bytes = Encoding.ASCII.GetBytes(
                framing == JsonRpcFraming.ContentLength ? $"Content-Length: {message.Length}\r\n\r\n{message}" : message + "\n"
            );
            await input.Writer.WriteAsync(bytes);
        }
    }

    [Fact]
    public async Task ReadAsync_LetsGoOfTheBufferOfALargeBlankLine()
    {
        var input = new Pipe(new PipeOptions(pauseWriterThreshold: 0));
        var reader = new JsonRpcMessageReader(input.Reader.AsStream(), JsonRpcFraming.NewlineDelimited, 8 * 1024 * 1024);
        await WriteLineAsync(input, new string(' ', 2 * 1024 * 1024));

        var next = reader.ReadAsync(TestTimeout.Token).AsTask();
        await WriteLineAsync(input, "small");

        Assert.Equal(JsonRpcMessageReader.Status.Message, await next);
        Assert.Equal("small", Encoding.UTF8.GetString(reader.Payload.Span));
        Assert.InRange(reader.MessageCapacity, 1, JsonRpcMessageReader.MaxKeptMessageBytes);
        await input.Writer.CompleteAsync();
    }

    [Fact]
    public async Task ReadAsync_KeepsABufferOfOrdinarySize()
    {
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(new string('x', 100_000) + "\nsmall\n"));
        var reader = new JsonRpcMessageReader(input, JsonRpcFraming.NewlineDelimited, 8 * 1024 * 1024);
        await reader.ReadAsync(TestTimeout.Token);
        var capacity = reader.MessageCapacity;

        await reader.ReadAsync(TestTimeout.Token);

        Assert.InRange(capacity, 100_000, JsonRpcMessageReader.MaxKeptMessageBytes);
        Assert.Equal(capacity, reader.MessageCapacity);
        Assert.Equal("small", Encoding.UTF8.GetString(reader.Payload.Span));
    }

    [Fact]
    public async Task ReadAsync_RefusesALongHeaderLineWithoutTheMemoryForIt()
    {
        using var input = new MemoryStream(Encoding.ASCII.GetBytes("X-Long: " + new string('x', 1024 * 1024) + "\r\n\r\n"));
        var reader = new JsonRpcMessageReader(input, JsonRpcFraming.ContentLength, 8 * 1024 * 1024);

        var refusal = await Assert.ThrowsAsync<InvalidDataException>(() => reader.ReadAsync(TestTimeout.Token).AsTask());

        Assert.Equal("A JSON-RPC header line is too long.", refusal.Message);
        Assert.InRange(reader.MessageCapacity, 1, 64 * 1024);
    }

    [Fact]
    public async Task ReadAsync_TakesNoMemoryForAContentLengthAboveTheBound()
    {
        const int bound = 100_000;
        using var input = new MemoryStream(
            Encoding.ASCII.GetBytes(
                $"Content-Length: {bound + 1}\r\n\r\n{new string('x', bound + 1)}Content-Length: 5\r\n\r\nsmall"
            )
        );
        var reader = new JsonRpcMessageReader(input, JsonRpcFraming.ContentLength, bound);

        Assert.Equal(JsonRpcMessageReader.Status.TooLarge, await reader.ReadAsync(TestTimeout.Token));

        Assert.InRange(reader.MessageCapacity, 1, 16 * 1024);
        Assert.Equal(JsonRpcMessageReader.Status.Message, await reader.ReadAsync(TestTimeout.Token));
        Assert.Equal("small", Encoding.UTF8.GetString(reader.Payload.Span));
    }

    // Written as Latin-1, in which a character is a byte. Every read returns one byte.
    [Theory]
    [InlineData(JsonRpcFraming.NewlineDelimited, "\u00EF\u00BB\u00BFone\ntwo", "one|two")]
    [InlineData(JsonRpcFraming.NewlineDelimited, "\u00EF\u00BB\u00BF", "")]
    [InlineData(JsonRpcFraming.NewlineDelimited, "\u00EF\u00BB\n1", "\u00EF\u00BB|1")]
    [InlineData(JsonRpcFraming.NewlineDelimited, "\u00EF", "\u00EF")]
    [InlineData(JsonRpcFraming.NewlineDelimited, "1\n\u00EF\u00BB\u00BF2", "1|\u00EF\u00BB\u00BF2")]
    [InlineData(JsonRpcFraming.NewlineDelimited, "\u00EF\u00BB\u00BF\u00EF\u00BB\u00BF1", "\u00EF\u00BB\u00BF1")]
    [InlineData(JsonRpcFraming.ContentLength, "\u00EF\u00BB\u00BFContent-Length: 3\r\n\r\none", "one")]
    [InlineData(JsonRpcFraming.ContentLength, "\u00EF\u00BB\u00BF", "")]
    public async Task ReadAsync_SkipsOneByteOrderMarkAtTheStartAlone(JsonRpcFraming framing, string sent, string expected)
    {
        using var input = new OneByteStream(Encoding.Latin1.GetBytes(sent));
        var reader = new JsonRpcMessageReader(input, framing, 1024);
        var messages = new List<string>();

        while (await reader.ReadAsync(TestTimeout.Token) == JsonRpcMessageReader.Status.Message)
            messages.Add(Encoding.Latin1.GetString(reader.Payload.Span));

        Assert.Equal(expected, string.Join('|', messages));
    }

    private sealed class OneByteStream(byte[] bytes) : MemoryStream(bytes)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            base.ReadAsync(buffer[..Math.Min(1, buffer.Length)], cancellationToken);
    }

    private static async Task WriteLineAsync(Pipe pipe, string line) =>
        await pipe.Writer.WriteAsync(Encoding.UTF8.GetBytes(line + "\n"));
}
