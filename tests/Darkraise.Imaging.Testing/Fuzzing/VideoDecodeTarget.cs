using System.Buffers.Binary;
using Darkraise.IO;
using Darkraise.Media;
using Darkraise.Video;
using Darkraise.Video.H264;
using Darkraise.Video.Hevc;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>video-decode</c> target: an <c>F</c> and a file with video, which is read, sought and read again, or a <c>P</c> and the
/// packets of a track, which are decoded on one thread and on several: a byte for the codec, and then each packet behind two bytes
/// with its length.
/// </summary>
public static class VideoDecodeTarget
{
    /// <summary>A longer input is not run.</summary>
    public const int MaxInputBytes = 65_536;

    // A picture that a few bytes can ask for, and all that one input may ask for.
    private const int MaxPixels = 1 << 17,
        MaxWork = 1 << 21;

    private static readonly string[] Codecs =
    [
        MediaCodecs.Vp8,
        MediaCodecs.Vp9,
        MediaCodecs.Av1,
        MediaCodecs.H264,
        MediaCodecs.Hevc,
    ];

    /// <summary>The target.</summary>
    public static FuzzTarget Target { get; } =
        new(
            "video-decode",
            ["Darkraise.Video", "Darkraise.Imaging.Codecs.Avif.Av1", "Darkraise.Imaging.Codecs.Heic.Hevc"],
            [
                "src/Darkraise/Video",
                "src/Darkraise/Imaging/Codecs/Avif/Av1",
                "src/Darkraise/Imaging/Codecs/Heic/Hevc",
                "tests/Darkraise.Imaging.Testing/Fuzzing/VideoDecodeTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            new FuzzBudgets(MaxRequest: 4_194_304, IdentifyBudget: 1_048_576, BufferBudget: 67_108_864, HeapCeiling: 268_435_456),
            "video-decode.dict",
            false,
            Run
        );

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length is < 2 or > MaxInputBytes)
            return;
        if (input.Span[0] == 'F')
            RunFile(input[1..], context);
        else if (input.Span[0] == 'P' && input.Span[1] < Codecs.Length)
            RunPackets(input[2..], Codecs[input.Span[1]], context);
    }

    private static VideoDecodeOptions With(int threads) =>
        new VideoDecodeOptions
        {
            Threads = threads,
            Limits = new VideoLimits { MaxPixels = MaxPixels },
        }
            .WithH264()
            .WithHevc();

    private static void RunFile(ReadOnlyMemory<byte> file, FuzzContext context)
    {
        using VideoReader reader = VideoReader.Open(ByteSource.FromMemory(file), With(1));
        context.MarkIdentifyDone();
        var seen = new List<(TimeSpan Time, ulong Sum)>();
        for (long work = 0; work < MaxWork && reader.TryRead(out VideoFrame? frame); )
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            using (frame)
            {
                seen.Add((frame.Time, SumOf(frame)));
                work += WorkOf(frame);
            }
        }

        if (seen.Count == 0)
            return;
        TimeSpan time = seen[seen.Count / 2].Time;
        reader.Seek(time);
        if (reader.TryRead(out VideoFrame? other))
            other.Dispose();
    }

    private static void RunPackets(ReadOnlyMemory<byte> input, string codec, FuzzContext context)
    {
        var track = new MediaTrack
        {
            Kind = MediaKind.Video,
            Codec = codec,
            TimeBase = MediaTimeBase.PerSecond(1000),
        };
        using VideoPacketDecoder one = VideoPacketDecoder.TryCreate(track, With(1))!,
            several = VideoPacketDecoder.TryCreate(track, With(3))!;
        context.MarkIdentifyDone();
        for (long work = 0, time = 0; input.Length > 2 && work < MaxWork; time++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            int length = Math.Min(BinaryPrimitives.ReadUInt16LittleEndian(input.Span), input.Length - 2);
            var packet = new MediaPacket(0, time, time, 1, time == 0, input.Slice(2, length));
            input = input[(2 + length)..];
            if (one.TryDecode(packet) != several.TryDecode(packet))
                throw new InvalidOperationException($"Packet {time} is damaged on some threads only.");
            // What is decoded and not shown costs too.
            work += MaxPixels / 16;
            Compare(ref work, time);
        }

        one.Finish();
        several.Finish();
        long rest = MaxWork / 4;
        Compare(ref rest, -1);

        void Compare(ref long work, long time)
        {
            while (one.TryTake(out VideoFrame? frame))
            {
                if (!several.TryTake(out VideoFrame? other))
                    throw new InvalidOperationException($"Packet {time} has no frame on several threads.");
                using (frame)
                using (other)
                {
                    if (SumOf(frame) != SumOf(other))
                        throw new InvalidOperationException($"Packet {time} has another frame on several threads.");
                    if (work < MaxWork / 4)
                        frame.ToPixels().Dispose();
                    work += WorkOf(frame);
                }
            }
        }
    }

    private static long WorkOf(VideoFrame frame) => (long)frame.Width * frame.Height;

    private static ulong SumOf(VideoFrame frame)
    {
        if (WorkOf(frame) is 0 or > MaxPixels)
            throw new InvalidOperationException($"A frame has {frame.Width} x {frame.Height} pixels.");
        ulong sum = 0;
        for (int plane = 0; plane < frame.PlaneCount; plane++)
        {
            (int width, int height) = frame.GetPlaneSize(plane);
            byte[] samples = new byte[width * height * frame.BytesPerSample];
            frame.CopyPlane(plane, samples, width * frame.BytesPerSample);
            foreach (byte sample in samples)
                sum = (sum ^ sample) * 1099511628211;
            if (frame.BytesPerSample == 2)
            {
                for (int i = 0; i < samples.Length; i += 2)
                {
                    if (BinaryPrimitives.ReadUInt16LittleEndian(samples.AsSpan(i)) >> frame.BitDepth != 0)
                        throw new InvalidOperationException($"A sample has more than {frame.BitDepth} bits.");
                }
            }
        }

        return sum;
    }
}
