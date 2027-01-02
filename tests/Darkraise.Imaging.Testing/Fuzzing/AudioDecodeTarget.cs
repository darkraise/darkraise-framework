using Darkraise.Audio;
using Darkraise.Audio.Vorbis;
using Darkraise.Audio.Wav;
using Darkraise.IO;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>wav-decode</c> and <c>vorbis-decode</c> targets: the whole input is a file for the one decoder. A run reads
/// up to <see cref="MaxSamples"/> samples, then seeks to the middle of what it read and reads again; the samples after
/// the seek must equal the first pass's bit for bit, since both decoders seek to the exact frame.
/// </summary>
/// <remarks>
/// The decoders request nothing from <c>CodecBuffers</c>, so the request budgets only bound what they might. The heap
/// ceiling of 256 MiB holds because every allocation a file can steer is charged to <see cref="Limits"/> first: the
/// Vorbis codebooks to <c>MaxCodebookValues</c> (each charged value costs at most about 20 bytes: a length byte, a code,
/// the decode tree's two entries and a multiplicand or vector float), the per-channel blocks to <c>MaxChannels</c>
/// times the largest Vorbis block, and what is kept of each part of a chained file to the limits of its container. The run
/// keeps its own samples, <see cref="MaxSamples"/> floats. The sample cap also bounds the time: a Vorbis packet yields
/// at least 32 frames for a transform of at most 8192 per channel.
/// </remarks>
public static class AudioDecodeTarget
{
    /// <summary>libfuzzer-dotnet's input ceiling: a larger file returns before the decoder.</summary>
    public const int MaxFileBytes = 1_048_576;

    /// <summary>The most samples, over every channel, a run's first pass reads.</summary>
    public const int MaxSamples = 1_048_576;

    /// <summary>The limits every run decodes with, built on each access (see <see cref="Wav"/>).</summary>
    // Built on every access, never in a static initializer: under a campaign, instrumented code may run only once the
    // fuzzer's trace map exists, and AudioLimits is instrumented.
    public static AudioLimits Limits =>
        new()
        {
            MaxInputBytes = MaxFileBytes,
            MaxChannels = 32,
            MaxSampleRate = 768_000,
            MaxPacketBytes = MaxFileBytes,
            MaxCodebookValues = 4_194_304,
        };

    private static readonly FuzzBudgets Budgets = new(
        MaxRequest: 1_048_576,
        IdentifyBudget: 1_048_576,
        BufferBudget: 1_048_576,
        HeapCeiling: 268_435_456
    );

    private static readonly string[] SharedSources =
    [
        "src/Darkraise/Audio/AudioStream.cs",
        "src/Darkraise/Audio/AudioLimits.cs",
        "src/Darkraise/Audio/IAudioDecoder.cs",
        "src/Darkraise/Audio/Frequencies.cs",
        "src/Darkraise/IO/ByteSource.cs",
        "src/Darkraise/IO/IByteSource.cs",
        "src/Darkraise/Imaging/FileFormatException.cs",
        "src/Darkraise/IO/LimitExceededException.cs",
        "src/Darkraise/Imaging/ImagingException.cs",
        "tests/Darkraise.Imaging.Testing/Fuzzing/AudioDecodeTarget.cs",
        "tests/Darkraise.Imaging.Testing/Fuzzing/ContractSink.cs",
        "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
        "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
        "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
    ];

    /// <summary>The <c>wav-decode</c> target.</summary>
    public static FuzzTarget Wav { get; } =
        new(
            "wav-decode",
            ["Darkraise.Audio"],
            ["src/Darkraise/Audio/Wav", .. SharedSources],
            Budgets,
            "wav-decode.dict",
            false,
            RunWav
        );

    /// <summary>The <c>vorbis-decode</c> target.</summary>
    public static FuzzTarget Vorbis { get; } =
        new(
            "vorbis-decode",
            ["Darkraise.Audio", "Darkraise.Media"],
            [
                "src/Darkraise/Audio/Vorbis",
                "src/Darkraise/Audio/AudioPacketDecoder.cs",
                "src/Darkraise/Audio/ChannelOrder.cs",
                "src/Darkraise/Audio/MediaAudioStream.cs",
                "src/Darkraise/Audio/MediaSound.cs",
                "src/Darkraise/Media/Codecs/VorbisConfig.cs",
                "src/Darkraise/Media/MediaReader.cs",
                "src/Darkraise/Media/MediaSource.cs",
                "src/Darkraise/Media/Ogg",
                "src/Darkraise/Media/SeekFilter.cs",
                .. SharedSources,
            ],
            Budgets,
            "vorbis-decode.dict",
            false,
            RunVorbis
        );

    private static void RunWav(ReadOnlyMemory<byte> input, FuzzContext context) => Run(new WavDecoder(), input, context);

    private static void RunVorbis(ReadOnlyMemory<byte> input, FuzzContext context) => Run(new VorbisDecoder(), input, context);

    private static void Run(IAudioDecoder decoder, ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length > MaxFileBytes)
            return;
        CancellationToken cancellationToken = context.CancellationToken;
        using IByteSource source = ByteSource.FromMemory(input);
        using AudioStream stream = decoder.Open(source, new AudioDecodeOptions { Limits = Limits }, cancellationToken);
        context.MarkIdentifyDone();

        int channels = stream.Info.Channels;
        if (channels < 1)
            throw new InvalidOperationException($"The stream reports {channels} channels.");
        var first = new float[MaxSamples / channels * channels];
        int frames = Fill(stream, first, cancellationToken);
        if (stream.Position != frames)
            throw new InvalidOperationException($"After {frames} frames the stream is at frame {stream.Position}.");
        if (stream.Info.FrameCount is long count && frames > count)
            throw new InvalidOperationException($"The stream read {frames} frames of the {count} it declares.");
        if (frames < 2)
            return;

        int middle = frames / 2;
        stream.Seek(middle, cancellationToken);
        if (stream.Position != middle)
            throw new InvalidOperationException($"A seek to frame {middle} reached frame {stream.Position}.");
        var again = new float[(frames - middle) * channels];
        int reread = Fill(stream, again, cancellationToken);
        if (reread != frames - middle)
            throw new InvalidOperationException(
                $"After a seek to frame {middle} the stream read {reread} frames, not {frames - middle}."
            );
        for (int i = 0; i < again.Length; i++)
        {
            if (BitConverter.SingleToInt32Bits(again[i]) != BitConverter.SingleToInt32Bits(first[(middle * channels) + i]))
                throw new InvalidOperationException(
                    $"After a seek to frame {middle}, frame {middle + (i / channels)} channel {i % channels} differs from the first pass."
                );
        }
    }

    // Reads until the destination is full or the stream ends; returns the frames read.
    private static int Fill(AudioStream stream, float[] destination, CancellationToken cancellationToken)
    {
        int channels = stream.Info.Channels;
        int at = 0;
        while (at < destination.Length)
        {
            int read = stream.Read(destination.AsSpan(at), cancellationToken);
            if (read == 0)
                break;
            at += read * channels;
        }

        return at / channels;
    }
}
