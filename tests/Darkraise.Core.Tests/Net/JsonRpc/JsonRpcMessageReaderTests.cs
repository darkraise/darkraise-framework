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

    private static async Task WriteLineAsync(Pipe pipe, string line) =>
        await pipe.Writer.WriteAsync(Encoding.UTF8.GetBytes(line + "\n"));
}
