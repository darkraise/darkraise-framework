using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;

namespace Darkraise.Benchmarks;

// Every frame of every input composited as Rgba8, against libnsgif's composited frames; the checksum covers each
// file's frames in order.
internal static class GifDecodeRow
{
    public const string Id = "gif.decode";

    public static RowResult Run(CodecRegistry registry, IReadOnlyList<byte[]> inputs, int warmup, int passes)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(inputs);
        List<IByteSource> sources = CodecRowHelpers.Sources(inputs);
        var decoded = new List<PixelBuffer>?[sources.Count];
        try
        {
            double[] times = BenchProtocol.Time(
                warmup,
                passes,
                () =>
                {
                    for (int i = 0; i < sources.Count; i++)
                    {
                        List<PixelBuffer> frames = DecodeFrames(registry, sources[i]);
                        DisposeFrames(decoded[i]);
                        decoded[i] = frames;
                    }
                }
            );
            return new RowResult(times, Checksum.Of([.. decoded.SelectMany(f => f!)]), null);
        }
        finally
        {
            foreach (List<PixelBuffer>? frames in decoded)
            {
                DisposeFrames(frames);
            }

            CodecRowHelpers.DisposeAll(sources);
        }
    }

    // Every frame of the source, composited, as Rgba8 buffers the caller owns.
    internal static List<PixelBuffer> DecodeFrames(CodecRegistry registry, IByteSource source) =>
        DecodeFrames(registry, source, out _);

    internal static List<PixelBuffer> DecodeFrames(CodecRegistry registry, IByteSource source, out List<TimeSpan> delays)
    {
        using var sink = new FrameBuffers();
        registry.DecodeFrames(source, new DecodeRequest(), sink);
        delays = sink.Delays;
        return sink.Take();
    }

    internal static void DisposeFrames(List<PixelBuffer>? frames)
    {
        if (frames is not null)
        {
            CodecRowHelpers.DisposeAll(frames);
        }
    }

    // Gathers each delivered frame as Rgba8; a frame's buffer is taken when the next begins or at the end.
    private sealed class FrameBuffers : IFrameSink, IDisposable
    {
        private readonly List<BufferSink> _sinks = [];
        private readonly List<PixelBuffer> _buffers = [];

        public List<TimeSpan> Delays { get; } = [];

        public IPixelSink? BeginFrame(int index, TimeSpan delay)
        {
            TakeLast();
            Delays.Add(delay);
            var sink = new BufferSink();
            _sinks.Add(sink);
            return new ConvertingSink(sink, PixelFormat.Rgba8);
        }

        public List<PixelBuffer> Take()
        {
            TakeLast();
            List<PixelBuffer> taken = [.. _buffers];
            _buffers.Clear();
            return taken;
        }

        public void Dispose()
        {
            CodecRowHelpers.DisposeAll(_buffers);
            CodecRowHelpers.DisposeAll(_sinks);
        }

        private void TakeLast()
        {
            if (_sinks.Count > _buffers.Count)
            {
                _buffers.Add(_sinks[^1].TakeBuffer());
            }
        }
    }
}
