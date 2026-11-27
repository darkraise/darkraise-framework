using System.Globalization;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.IO;
using SharpFuzz;

namespace Darkraise.Fuzzing;

internal static class Program
{
    private const string Prefix = "spike=";

    private static readonly PngCodec Codec = new();

    // A fuzzed IHDR may declare any size; a small pixel cap keeps one input from allocating gigabytes.
    private static readonly DecodeLimits Limits = new() { MaxPixels = 1 << 20 };

    private static readonly SemaphoreSlim WorkReady = new(0);
    private static readonly SemaphoreSlim WorkDone = new(0);
    private static byte[] _work = [];

    public static int Main(string[] args)
    {
        string behaviour = args.Length > 0 && args[0].StartsWith(Prefix, StringComparison.Ordinal) ? args[0][Prefix.Length..] : "";
        ReadOnlySpanAction? action = behaviour switch
        {
            "return" => input => Decode(input.ToArray()),
            "return-thread" => StartWorker(),
            "throw" => _ => throw new InvalidOperationException("spike: throw"),
            "spin" => _ => Spin(),
            "abort" => _ => Environment.FailFast("spike: abort"),
            "args" => _ =>
                Console.Error.WriteLine("spike args: " + args.Length.ToString(CultureInfo.InvariantCulture) + " [" + string.Join(", ", args) + "]"),
            _ => null,
        };
        if (action is null)
        {
            Console.Error.WriteLine("usage: darkraise-fuzz spike=<return|return-thread|throw|spin|abort|args>");
            return 2;
        }
        Fuzzer.LibFuzzer.Run(input =>
        {
            if (!input.IsEmpty)
                action(input);
        });
        return 0;
    }

    private static void Decode(byte[] input)
    {
        if (!Codec.Sniff(input))
            return;
        try
        {
            using IByteSource source = ByteSource.FromMemory(input);
            using var sink = new BufferSink();
            Codec.Decode(source, new DecodeRequest { Limits = Limits }, sink, CancellationToken.None);
        }
        catch (FileFormatException) { }
    }

    // The worker starts on the first callback: its first touch of these statics runs the instrumented PngCodec
    // constructor, which needs the trace map Fuzzer.LibFuzzer.Run sets up.
    private static ReadOnlySpanAction StartWorker()
    {
        Thread? worker = null;
        return input =>
        {
            if (worker is null)
            {
                worker = new Thread(() =>
                {
                    while (true)
                    {
                        WorkReady.Wait();
                        Decode(_work);
                        WorkDone.Release();
                    }
                })
                {
                    IsBackground = true,
                    Name = "spike decode",
                };
                worker.Start();
            }
            _work = input.ToArray();
            WorkReady.Release();
            WorkDone.Wait();
        };
    }

    private static void Spin()
    {
        while (true)
            Thread.SpinWait(1000);
    }
}
