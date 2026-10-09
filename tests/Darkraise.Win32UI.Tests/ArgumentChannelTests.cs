namespace Darkraise.Win32UI.Tests;

using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using Darkraise.Win32UI.Application;

public class ArgumentChannelTests
{
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(10);

    private static string UniquePipe() => $"darkraise-test-{Guid.NewGuid():N}";

    private static (Task Listener, CancellationTokenSource Cts) Listen(string pipe, ConcurrentQueue<string[]> received)
    {
        var cts = new CancellationTokenSource();
        var listener = Task.Run(() => ArgumentChannel.ListenAsync(pipe, received.Enqueue, cts.Token));
        return (listener, cts);
    }

    private static async Task<string[]> FirstAsync(ConcurrentQueue<string[]> received)
    {
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < Bound)
        {
            if (received.TryDequeue(out var args))
                return args;
            await Task.Delay(20);
        }
        throw new TimeoutException("No payload arrived.");
    }

    private static void SendRaw(string pipe, byte[] bytes)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", pipe, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            client.Connect((int)Bound.TotalMilliseconds);
            client.Write(bytes);
            client.Flush();
            client.WaitForPipeDrain();
        }
        catch (IOException)
        {
            // The listener drops an oversized payload mid-write, which breaks the pipe under the writer.
        }
    }

    [Fact]
    public void PipeName_NamesTheApplicationAndTheSession()
    {
        Assert.Equal("Darkraise.darkfoto.3.args", ArgumentChannel.PipeName("darkfoto", 3));
    }

    [Fact]
    public void EncodeThenDecode_RoundTripsPathsWithSpacesAndNonAscii()
    {
        string[] args = [@"C:\Pictures\my photo.png", @"D:\Ảnh\ảnh đẹp.jpg", ""];

        Assert.True(ArgumentChannel.TryDecode(ArgumentChannel.Encode(args), out var decoded));
        Assert.Equal(args, decoded);
    }

    [Fact]
    public void EncodeThenDecode_RoundTripsAnEmptyList()
    {
        Assert.True(ArgumentChannel.TryDecode(ArgumentChannel.Encode([]), out var decoded));
        Assert.Empty(decoded);
    }

    [Fact]
    public void Decode_RefusesMalformedPayloads()
    {
        byte[] good = ArgumentChannel.Encode(["a.png"]);
        byte[] negativeCount = BitConverter.GetBytes(-1);
        byte[] negativeLength = [.. BitConverter.GetBytes(1), .. BitConverter.GetBytes(-5)];
        byte[] pastTheEnd = [.. BitConverter.GetBytes(1), .. BitConverter.GetBytes(100), 1, 2];
        byte[] trailing = [.. good, 0];

        Assert.False(ArgumentChannel.TryDecode([], out _));
        Assert.False(ArgumentChannel.TryDecode(good.AsSpan(0, good.Length - 1), out _));
        Assert.False(ArgumentChannel.TryDecode(trailing, out _));
        Assert.False(ArgumentChannel.TryDecode(negativeCount, out _));
        Assert.False(ArgumentChannel.TryDecode(negativeLength, out _));
        Assert.False(ArgumentChannel.TryDecode(pastTheEnd, out _));
        Assert.False(ArgumentChannel.TryDecode(new byte[ArgumentChannel.MaxPayloadBytes + 1], out _));
    }

    [Fact]
    public async Task Send_ReachesTheListener()
    {
        var pipe = UniquePipe();
        var received = new ConcurrentQueue<string[]>();
        var (listener, cts) = Listen(pipe, received);
        try
        {
            Assert.True(ArgumentChannel.TrySend(pipe, [@"C:\a b\ảnh.png", "--flag"], Bound));

            Assert.Equal(new[] { @"C:\a b\ảnh.png", "--flag" }, await FirstAsync(received));
        }
        finally
        {
            cts.Cancel();
            await listener.WaitAsync(Bound);
        }
    }

    [Fact]
    public async Task AnEmptyListArrivesAsAnEmptyPayload()
    {
        var pipe = UniquePipe();
        var received = new ConcurrentQueue<string[]>();
        var (listener, cts) = Listen(pipe, received);
        try
        {
            Assert.True(ArgumentChannel.TrySend(pipe, [], Bound));

            Assert.Empty(await FirstAsync(received));
        }
        finally
        {
            cts.Cancel();
            await listener.WaitAsync(Bound);
        }
    }

    [Fact]
    public void Send_WithNothingListening_FailsWithinTheBound()
    {
        var watch = Stopwatch.StartNew();

        Assert.False(ArgumentChannel.TrySend(UniquePipe(), ["a.png"], TimeSpan.FromMilliseconds(300)));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"took {watch.Elapsed}");
    }

    [Fact]
    public async Task MalformedAndOversizedPayloadsAreSkipped_AndListeningContinues()
    {
        var pipe = UniquePipe();
        var received = new ConcurrentQueue<string[]>();
        var (listener, cts) = Listen(pipe, received);
        try
        {
            SendRaw(pipe, [1, 2, 3]);
            SendRaw(pipe, new byte[ArgumentChannel.MaxPayloadBytes + 1]);
            Assert.True(ArgumentChannel.TrySend(pipe, ["good.png"], Bound));

            Assert.Equal(new[] { "good.png" }, await FirstAsync(received));
            Assert.True(received.IsEmpty);
        }
        finally
        {
            cts.Cancel();
            await listener.WaitAsync(Bound);
        }
    }

    [Fact]
    public async Task Cancelling_StopsTheListener()
    {
        var (listener, cts) = Listen(UniquePipe(), new ConcurrentQueue<string[]>());

        cts.Cancel();

        await listener.WaitAsync(Bound);
        Assert.True(listener.IsCompletedSuccessfully);
    }
}
