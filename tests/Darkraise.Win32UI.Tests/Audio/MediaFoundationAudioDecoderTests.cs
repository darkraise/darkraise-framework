using Darkraise.Audio;
using Darkraise.DependencyInjection;
using Darkraise.Imaging;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Darkraise.Win32UI.Audio;
using Xunit;

namespace Darkraise.Win32UI.Tests.Audio;

// fixtures/mp3/tone.mp3: half a second of a 440 Hz sine at amplitude 0.4, 22050 Hz mono, LAME through libsndfile.
public sealed class MediaFoundationAudioDecoderTests
{
    private const int Rate = 22_050;
    private const int ToneFrames = 11_025;

    private static string Tone => Path.Combine(VerificationAssets.Path("fixtures"), "mp3", "tone.mp3");

    [Fact]
    public void It_recognises_mp3_by_header_or_extension()
    {
        var decoder = new MediaFoundationAudioDecoder();

        Assert.True(decoder.CanDecode("ID3\x04\0"u8, null));
        Assert.True(decoder.CanDecode([0xFF, 0xFB, 0x90, 0x64], null));
        Assert.True(decoder.CanDecode([0xFF, 0xF3, 0x90, 0x64], null));
        Assert.True(decoder.CanDecode([0, 0, 0, 0], ".MP3"));
        Assert.False(decoder.CanDecode([0xFF, 0xFD, 0x90, 0x64], null));
        Assert.True(decoder.CanDecode([0xFF, 0xE3, 0x90, 0x64], null));
        Assert.False(decoder.CanDecode([0xFF, 0xFF, 0x90, 0x64], null));
        Assert.False(decoder.CanDecode("RIFF\0\0\0\0WAVE"u8, ".wav"));
        Assert.False(decoder.CanDecode("OggS"u8, null));
    }

    [Fact]
    public void The_tone_decodes_to_its_format_length_and_signal()
    {
        using AudioStream stream = AudioDecoderRegistry.CreateDefault().WithWindowsAudio().OpenFile(Tone);

        Assert.Equal("MP3", stream.Info.Codec);
        Assert.Equal(Rate, stream.Info.SampleRate);
        Assert.Equal(1, stream.Info.Channels);
        Assert.NotNull(stream.Info.FrameCount);
        Assert.InRange(stream.Info.FrameCount.Value, ToneFrames, ToneFrames + (3 * 1152));
        Assert.NotNull(stream.Info.BitRate);

        float[] samples = ReadAll(stream);
        Assert.InRange(samples.Length, ToneFrames, stream.Info.FrameCount.Value);
        Assert.Equal(samples.Length, stream.Position);
        Assert.Equal(0, stream.Read(new float[16]));

        // The middle of the tone, clear of the encoder's delay and padding at either end.
        (double amplitude, double frequency) = Measure(samples.AsSpan(4096, 4096));
        Assert.InRange(amplitude, 0.37, 0.43);
        Assert.InRange(frequency, 435, 445);
    }

    [Fact]
    public void A_seek_forward_or_back_reads_what_the_sequential_decode_holds()
    {
        float[] whole;
        using (AudioStream first = Open())
            whole = ReadAll(first);

        using AudioStream stream = Open();
        foreach (long frame in new long[] { 6000, 1000, 9000 })
        {
            stream.Seek(frame);
            Assert.Equal(frame, stream.Position);
            var again = new float[1024];
            Assert.Equal(again.Length, stream.Read(again));
            float worst = 0;
            for (int i = 0; i < again.Length; i++)
                worst = MathF.Max(worst, MathF.Abs(again[i] - whole[frame + i]));
            Assert.True(worst == 0, $"after a seek to {frame} the samples are up to {worst} from the sequential decode");
        }
    }

    [Fact]
    public void A_seek_past_the_end_reads_nothing()
    {
        using AudioStream stream = Open();

        stream.Seek(long.MaxValue);

        Assert.Equal(stream.Info.FrameCount, stream.Position);
        Assert.Equal(0, stream.Read(new float[64]));
    }

    [Fact]
    public void A_file_that_is_not_mp3_is_refused()
    {
        byte[] noise = new byte[4096];
        new Random(7).NextBytes(noise);
        using var source = ByteSource.FromMemory(noise);

        Assert.ThrowsAny<FileFormatException>(() => new MediaFoundationAudioDecoder().Open(source, AudioDecodeOptions.Default));
    }

    [Fact]
    public void A_limit_is_enforced_before_decoding()
    {
        using var source = ByteSource.FromMemory(File.ReadAllBytes(Tone));
        var options = new AudioDecodeOptions { Limits = new AudioLimits { MaxSampleRate = 16_000 } };

        Assert.Throws<AudioLimitExceededException>(() => new MediaFoundationAudioDecoder().Open(source, options));
    }

    [Fact]
    public void A_system_without_Media_Foundation_refuses_the_file_as_unsupported()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has Media Foundation; a system without its libraries is needed.");
        using var source = ByteSource.FromMemory(new byte[64]);

        Assert.Throws<UnsupportedFormatException>(() =>
            new MediaFoundationAudioDecoder().Open(source, AudioDecodeOptions.Default)
        );
    }

    [Fact]
    public void A_read_cancelled_midway_loses_no_frame()
    {
        byte[] file = File.ReadAllBytes(Tone);
        using AudioStream first = OpenHere(file);
        float[] whole = ReadAll(first);

        for (int attempt = 0; attempt < 20; attempt++)
        {
            using AudioStream stream = OpenHere(file);
            var buffer = new float[whole.Length];
            using var cancelling = new CancellationTokenSource();
            using var started = new ManualResetEventSlim();
            int spins = attempt * 2000;
            var canceller = new Thread(() =>
            {
                started.Wait();
                Thread.SpinWait(spins);
                cancelling.Cancel();
            });
            canceller.Start();
            started.Set();
            int read = 0;
            try
            {
                read = stream.Read(buffer, cancelling.Token);
            }
            catch (OperationCanceledException) { }
            canceller.Join();

            Assert.Equal(read, stream.Position);
            float[] rest = ReadAll(stream);
            Assert.Equal(whole.Length, read + rest.Length);
            Assert.True(rest.AsSpan().SequenceEqual(whole.AsSpan(read)), $"the frames after {read} are not the next ones");
        }
    }

    [Fact]
    public void AddWindowsAudio_registers_a_registry_with_the_mp3_decoder_last()
    {
        var container = new ServiceContainer();
        container.AddWindowsAudio();

        AudioDecoderRegistry registry = container.GetRequiredService<AudioDecoderRegistry>();

        Assert.IsType<MediaFoundationAudioDecoder>(registry.Decoders[^1]);
        Assert.Equal(AudioDecoderRegistry.CreateDefault().Decoders.Count + 1, registry.Decoders.Count);
    }

    private static AudioStream Open() => AudioDecoderRegistry.CreateDefault().WithWindowsAudio().OpenFile(Tone);

    private static AudioStream OpenHere(byte[] file) =>
        new MediaFoundationAudioDecoder().Open(ByteSource.FromMemory(file), AudioDecodeOptions.Default);

    private static float[] ReadAll(AudioStream stream)
    {
        var all = new List<float>();
        var buffer = new float[1000 * stream.Info.Channels];
        int read;
        while ((read = stream.Read(buffer)) > 0)
            all.AddRange(buffer.AsSpan(0, read * stream.Info.Channels));
        return [.. all];
    }

    // The peak amplitude and the frequency, from the zero crossings, of a sine.
    private static (double Amplitude, double Frequency) Measure(ReadOnlySpan<float> samples)
    {
        double sumSquares = 0;
        int first = -1,
            last = -1,
            crossings = 0;
        for (int i = 0; i < samples.Length; i++)
        {
            sumSquares += samples[i] * (double)samples[i];
            if (i > 0 && samples[i - 1] < 0 && samples[i] >= 0)
            {
                if (first < 0)
                    first = i;
                last = i;
                crossings++;
            }
        }

        double amplitude = Math.Sqrt(2 * sumSquares / samples.Length);
        double frequency = (crossings - 1) * (double)Rate / (last - first);
        return (amplitude, frequency);
    }
}
