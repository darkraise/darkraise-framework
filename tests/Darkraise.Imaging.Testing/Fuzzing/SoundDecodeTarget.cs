using System.Buffers.Binary;
using Darkraise.Audio;
using Darkraise.Audio.Aac;
using Darkraise.IO;
using Darkraise.Media;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>sound-decode</c> target: an <c>F</c> and a file with sound, which is read, sought and read again, or a <c>P</c> and the
/// packets of a track, which are decoded one after the other: a byte for the codec, one for the sample rate, one for the channels,
/// two for the length of what the decoder needs, that, and then each packet behind two bytes with its length.
/// </summary>
public static class SoundDecodeTarget
{
    /// <summary>A longer input is not run.</summary>
    public const int MaxInputBytes = 65_536;

    private const int MaxSamples = 1 << 20;

    private static readonly string[] Codecs = ["opus", "vorbis", "flac", "mp3", "pcm_le", "aac"];
    private static readonly int[] Rates = [48000, 44100, 32000, 24000, 22050, 16000, 12000, 11025, 8000];

    /// <summary>The target.</summary>
    public static FuzzTarget Target { get; } =
        new(
            "sound-decode",
            ["Darkraise.Audio"],
            [
                "src/Darkraise/Audio/Aac",
                "src/Darkraise/Audio/AudioDecoderRegistry.cs",
                "src/Darkraise/Audio/AudioLimits.cs",
                "src/Darkraise/Audio/AudioPacketDecoder.cs",
                "src/Darkraise/Audio/AudioStream.cs",
                "src/Darkraise/Audio/ChannelOrder.cs",
                "src/Darkraise/Audio/Flac",
                "src/Darkraise/Audio/Frequencies.cs",
                "src/Darkraise/Audio/MediaAudioDecoder.cs",
                "src/Darkraise/Audio/MediaAudioStream.cs",
                "src/Darkraise/Audio/MediaSound.cs",
                "src/Darkraise/Audio/Mpeg",
                "src/Darkraise/Audio/Opus",
                "src/Darkraise/Audio/Vorbis",
                "src/Darkraise/Audio/Wav",
                "src/Darkraise/Media/Adts",
                "src/Darkraise/Media/Codecs/AacConfig.cs",
                "src/Darkraise/Media/Id3v2.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/SoundDecodeTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            new FuzzBudgets(MaxRequest: 1_048_576, IdentifyBudget: 1_048_576, BufferBudget: 1_048_576, HeapCeiling: 268_435_456),
            "sound-decode.dict",
            false,
            Run
        );

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length is < 2 or > MaxInputBytes)
            return;
        var options = new AudioDecodeOptions { Limits = new AudioLimits { MaxCodebookValues = 1 << 22 } };
        if (input.Span[0] == 'F')
            RunFile(input[1..], options, context);
        else if (input.Span[0] == 'P')
            RunPackets(input.Span[1..], options, context);
    }

    private static void RunFile(ReadOnlyMemory<byte> file, AudioDecodeOptions options, FuzzContext context)
    {
        using AudioStream stream = AudioDecoderRegistry
            .CreateDefault()
            .WithAac()
            .Open(ByteSource.FromMemory(file), null, options, context.CancellationToken);
        context.MarkIdentifyDone();
        int channels = stream.Info.Channels;
        float[] samples = new float[MaxSamples / channels / 4 * channels];
        long read = Read(stream, samples, context.CancellationToken);
        if (stream.Info.FrameCount is { } count && read > count)
            throw new InvalidOperationException($"The stream has {read} frames and tells {count}.");
        stream.Seek(long.MaxValue, context.CancellationToken);
        if (stream.Info.FrameCount is { } end && stream.Position != end && stream.Position > read)
            throw new InvalidOperationException($"A seek to the end went to {stream.Position} of {end}.");
        foreach (long frame in (long[])[read / 2, read * 7 / 8, read / 3])
        {
            stream.Seek(frame, context.CancellationToken);
            if (stream.Position > frame)
                throw new InvalidOperationException($"A seek to {frame} went to {stream.Position}.");
            long before = stream.Position,
                more = Read(stream, samples.AsSpan(0, samples.Length / 4), context.CancellationToken);
            if (stream.Info.FrameCount is { } all && before + more > all)
                throw new InvalidOperationException($"After a seek the stream has {before + more} frames and tells {all}.");
        }
    }

    private static long Read(AudioStream stream, Span<float> samples, CancellationToken cancellationToken)
    {
        long start = stream.Position;
        int done = 0;
        while (stream.Read(samples[done..], cancellationToken) is > 0 and var frames)
            done += frames * stream.Info.Channels;
        if (stream.Position - start != done / stream.Info.Channels)
            throw new InvalidOperationException($"{done} samples were read from {start} to {stream.Position}.");
        return done / stream.Info.Channels;
    }

    private static void RunPackets(ReadOnlySpan<byte> input, AudioDecodeOptions options, FuzzContext context)
    {
        const int Head = 5;
        if (input.Length < Head || input[0] >= Codecs.Length || input[1] >= Rates.Length)
            return;
        int length = Math.Min(BinaryPrimitives.ReadUInt16LittleEndian(input[3..]), input.Length - Head);
        var track = new MediaTrack
        {
            Kind = MediaKind.Audio,
            Codec = Codecs[input[0]],
            TimeBase = MediaTimeBase.PerSecond(Rates[input[1]]),
            SampleRate = Rates[input[1]],
            Channels = input[2],
            BitsPerSample = 16,
            CodecData = input.Slice(Head, length).ToArray(),
        };
        AudioPacketDecoder decoder =
            track.Codec == MediaCodecs.Aac
                ? AacAudio.CreatePacketDecoder(track, options)
                : AudioPacketDecoder.TryCreate(track, options)!;
        context.MarkIdentifyDone();
        bool isFlac = Codecs[input[0]] == MediaCodecs.Flac;
        input = input[(Head + length)..];
        for (long samples = 0; input.Length > 2 && samples < 4 * MaxSamples; )
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            length = Math.Min(BinaryPrimitives.ReadUInt16LittleEndian(input), input.Length - 2);
            byte[] packet = input.Slice(2, length).ToArray();
            input = input[(2 + length)..];
            if (isFlac)
                RepairHeader(packet);
            decoder.TryDecode(packet, out ReadOnlySpan<float> decoded);
            if (decoded.Length % decoder.Channels != 0)
                throw new InvalidOperationException($"{decoded.Length} samples for {decoder.Channels} channels.");
            if (decoded.ContainsAnyExceptInRange(float.MinValue, float.MaxValue))
                throw new InvalidOperationException("A sample is no number.");
            samples += decoded.Length + decoder.Channels * 100;
        }
    }

    // Puts the checksum behind the header of a frame of FLAC, which no change by chance would keep.
    private static void RepairHeader(byte[] packet)
    {
        const int NumberAt = 4,
            Most = 16;
        if (packet.Length < Most)
            return;
        int more = System.Numerics.BitOperations.LeadingZeroCount(~((uint)packet[NumberAt] << 24)),
            end = NumberAt + Math.Max(more, 1);
        end += (packet[2] >> 4) switch
        {
            6 => 1,
            7 => 2,
            _ => 0,
        };
        end += (packet[2] & 15) switch
        {
            12 => 1,
            13 or 14 => 2,
            _ => 0,
        };
        if (end >= packet.Length)
            return;
        int check = 0;
        foreach (byte part in packet.AsSpan(0, end))
        {
            check ^= part;
            for (int i = 0; i < 8; i++)
                check = (check << 1 ^ ((check & 0x80) != 0 ? 0x07 : 0)) & 0xFF;
        }

        packet[end] = (byte)check;
    }
}
