using Darkraise.Audio;
using Darkraise.Audio.Flac;
using Darkraise.Imaging;
using Darkraise.IO;
using static Darkraise.Tests.Audio.FlacSamples;

namespace Darkraise.Tests.Audio;

public sealed class FlacDecoderTests
{
    private static readonly int[] Ramp = [.. Enumerable.Range(0, 16).Select(i => 1000 * i - 7000)];

    [Fact]
    public void Samples_are_the_same_however_they_are_written()
    {
        int[] odd = [3, -3, 7, 100, -32768, 32767, 0, 1, -1, 5, 5, 5, 8, 13, 21, 34];
        byte[] file = File(
            1,
            64,
            Frame(0, 0, bits => Verbatim(bits, odd)),
            Frame(1, 0, bits => Predicted(bits, Ramp, 3)),
            Frame(2, 0, bits => Predicted(bits, odd, 14)),
            Frame(3, 0, bits => Constant(bits, -5))
        );

        using AudioStream stream = Open(file);

        Assert.Equal(new AudioStreamInfo("FLAC", SampleRate, 1, 64, stream.Info.BitRate, 16), stream.Info);
        Assert.Equal([.. odd, .. Ramp, .. odd, .. Enumerable.Repeat(-5, 16)], Read(stream));
    }

    [Fact]
    public void Two_channels_come_back_from_their_middle_and_difference()
    {
        int[] left = Ramp,
            right = [.. Ramp.Select((sample, i) => sample / 3 + i)],
            sides = [.. left.Zip(right, (one, other) => one - other)],
            middles = [.. left.Zip(right, (one, other) => one + other >> 1)];
        byte[] file = File(
            2,
            64,
            Frame(0, 1, bits => Both(bits, left, 16, right, 16)),
            Frame(1, 8, bits => Both(bits, left, 16, sides, 17)),
            Frame(2, 9, bits => Both(bits, sides, 17, right, 16)),
            Frame(3, 10, bits => Both(bits, middles, 16, sides, 17))
        );

        int[] read = Read(Open(file));

        int[] expected = [.. left.Zip(right, (one, other) => (int[])[one, other]).SelectMany(pair => pair)];
        Assert.Equal([.. expected, .. expected, .. expected, .. expected], read);

        static void Both(Bits bits, int[] first, int firstSize, int[] second, int secondSize)
        {
            Verbatim(bits, first, firstSize);
            Verbatim(bits, second, secondSize);
        }
    }

    [Fact]
    public void A_seek_reaches_every_frame()
    {
        using AudioStream stream = Open(Steps(12, 12 * 16));
        int[] all = Read(stream);

        for (int frame = all.Length; frame >= 0; frame -= 7)
        {
            stream.Seek(frame);
            Assert.Equal(frame, stream.Position);
            Assert.Equal(all[frame..], Read(stream));
        }
    }

    [Fact]
    public void A_damaged_frame_is_silent_for_as_long_as_it_was()
    {
        byte[] file = Steps(6, 6 * 16);
        int frameLength = (file.Length - 42) / 6;
        file[42 + 2 * frameLength + 9] ^= 0x10;

        int[] read = Read(Open(file));

        Assert.Equal(6 * 16, read.Length);
        Assert.Equal([.. Enumerable.Range(0, 96).Select(i => i / 16 == 2 ? 0 : 100 * (i / 16 + 1))], read);
    }

    [Fact]
    public void The_frames_tell_the_length_that_the_head_does_not()
    {
        Assert.Equal(5 * 16, Open(Steps(5, 0)).Info.FrameCount);
        // A cut file has fewer than its head says.
        Assert.Equal(5 * 16, Open(Steps(5, 1000)).Info.FrameCount);
    }

    [Fact]
    public void A_tag_before_the_file_is_passed_over()
    {
        byte[] file = [.. "ID3"u8, 4, 0, 0, 0, 0, 0, 20, .. new byte[20], .. Steps(3, 48)];
        using IByteSource source = ByteSource.FromMemory(file);

        Assert.IsType<FlacDecoder>(AudioDecoderRegistry.CreateDefault().Find(source, null));
        Assert.Equal(48, Read(Open(file)).Length);
    }

    [Fact]
    public void Limits_are_kept_and_files_without_frames_refused()
    {
        byte[] file = Steps(3, 48);

        Assert.Throws<AudioLimitExceededException>(() => Open(file, new AudioLimits { MaxFrames = 47 }));
        Assert.Throws<AudioLimitExceededException>(() => Open(file, new AudioLimits { MaxSampleRate = 7999 }));
        Assert.Throws<AudioLimitExceededException>(() => Open(file, new AudioLimits { MaxInputBytes = 50 }));
        Assert.Throws<MalformedFileException>(() => Open(File(1, 48)));
        Assert.Throws<MalformedFileException>(() => Open("no sound"u8.ToArray()));
    }

    // Each frame has one value: 100, 200 and so on.
    private static byte[] Steps(int frames, long told) =>
        File(1, told, [.. Enumerable.Range(0, frames).Select(i => Frame(i, 0, bits => Constant(bits, 100 * (i + 1))))]);

    private static AudioStream Open(byte[] file, AudioLimits? limits = null) =>
        new FlacDecoder().Open(ByteSource.FromMemory(file), new AudioDecodeOptions { Limits = limits ?? AudioLimits.Default });

    private static int[] Read(AudioStream stream) => [.. AudioTestFiles.ReadAll(stream).Select(sample => (int)(sample * 32768))];
}
