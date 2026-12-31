using System.Text;
using Darkraise.Net.Sse;

namespace Darkraise.Tests.Net.Sse;

public sealed class SseReaderTests
{
    [Fact]
    public async Task ReadAsync_JoinsDataLinesAndAcceptsEveryLineEnding()
    {
        var events = await ReadAllAsync("data: a\rdata: b\r\ndata: c\n\n");

        var single = Assert.Single(events);
        Assert.Equal("message", single.Event);
        Assert.Equal("a\nb\nc", single.Data);
        Assert.Null(single.Id);
        Assert.Null(single.Retry);
    }

    [Fact]
    public async Task ReadAsync_SkipsTheByteOrderMarkAndComments()
    {
        var events = await ReadAllAsync("﻿: keep-alive\ndata: x\n\n: another\n\n");

        Assert.Equal("x", Assert.Single(events).Data);
    }

    [Fact]
    public async Task ReadAsync_ReadsEventIdAndRetryAndCarriesTheIdForward()
    {
        var events = await ReadAllAsync("event: add\nid: 7\nretry: 500\ndata: one\n\ndata: [DONE]\n\n");

        Assert.Equal(2, events.Count);
        Assert.Equal(new ServerSentEvent("add", "one", "7", 500), events[0]);
        Assert.Equal(new ServerSentEvent("message", "[DONE]", "7"), events[1]);
    }

    [Fact]
    public async Task ReadAsync_StripsOneSpaceAfterTheColonAndTreatsAColonlessLineAsAFieldName()
    {
        var events = await ReadAllAsync("data:  two spaces\ndata\ndata:tight\n\n");

        Assert.Equal(" two spaces\n\ntight", Assert.Single(events).Data);
    }

    [Fact]
    public async Task ReadAsync_IgnoresInvalidRetryAndAnIdWithNul()
    {
        var events = await ReadAllAsync("retry: 1s\nid: a\0b\ndata: x\n\n");

        var single = Assert.Single(events);
        Assert.Null(single.Retry);
        Assert.Null(single.Id);
    }

    [Fact]
    public async Task ReadAsync_GivesTheRetryOfABlockWithoutDataToTheNextEventAlone()
    {
        var events = await ReadAllAsync("retry: 500\n\nretry: 700\n\n: comment\n\ndata: one\n\ndata: two\n\n");

        Assert.Equal(2, events.Count);
        Assert.Equal(new ServerSentEvent("message", "one", null, 700), events[0]);
        Assert.Equal(new ServerSentEvent("message", "two"), events[1]);
    }

    [Fact]
    public async Task ReadAsync_DiscardsAnEventWithoutItsBlankLineAndABlockWithoutData()
    {
        var events = await ReadAllAsync("event: empty\n\ndata: kept\n\ndata: dropped");

        var single = Assert.Single(events);
        Assert.Equal("message", single.Event);
        Assert.Equal("kept", single.Data);
    }

    [Fact]
    public async Task ReadAsync_HandlesLineEndsSplitAcrossReads()
    {
        using var stream = new OneByteStream(Encoding.UTF8.GetBytes("data: hé\r\n\r\ndata: z\r\n\r\n"));
        var events = new List<ServerSentEvent>();
        await foreach (var item in SseReader.ReadAsync(stream, CancellationToken.None))
            events.Add(item);

        Assert.Equal(2, events.Count);
        Assert.Equal("hé", events[0].Data);
        Assert.Equal("z", events[1].Data);
    }

    [Fact]
    public async Task ReadAsync_RejectsALineLongerThanTheBound()
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("data: " + new string('x', 64) + "\n\n"));

        await Assert.ThrowsAsync<InvalidDataException>(async () =>
        {
            await foreach (var _ in SseReader.ReadAsync(stream, 32, CancellationToken.None)) { }
        });
    }

    // Eight times the bound of a line. Short lines alone would fill the memory otherwise.
    [Theory]
    [InlineData(15, true)]
    [InlineData(16, false)]
    public async Task ReadAsync_RejectsAnEventWhoseDataIsLongerThanItsBound(int lines, bool taken)
    {
        // Each line counts with its line end: 16 of them are 272 of the 256 characters.
        var text = string.Concat(Enumerable.Repeat("data: " + new string('x', 16) + "\n", lines)) + "\n";
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(text));
        var events = 0;

        var failure = await Record.ExceptionAsync(async () =>
        {
            await foreach (var _ in SseReader.ReadAsync(stream, 32, CancellationToken.None))
                events++;
        });

        Assert.Equal(taken ? 1 : 0, events);
        Assert.Equal(taken ? null : typeof(InvalidDataException), failure?.GetType());
    }

    private static async Task<List<ServerSentEvent>> ReadAllAsync(string text)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(text));
        var events = new List<ServerSentEvent>();
        await foreach (var item in SseReader.ReadAsync(stream, CancellationToken.None))
            events.Add(item);
        return events;
    }

    private sealed class OneByteStream(byte[] bytes) : MemoryStream(bytes)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            base.ReadAsync(buffer[..Math.Min(1, buffer.Length)], cancellationToken);
    }
}
