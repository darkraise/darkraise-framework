using Darkraise.Audio;
using Darkraise.Audio.Mpeg;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Tests.Audio;

public sealed class MpegDecoderTests
{
    private const int FrameBytes = 417;

    [Fact]
    public void Every_frame_counts_and_junk_between_them_does_not()
    {
        byte[] tag = [.. "ID3"u8, 3, 0, 0, 0, 0, 0, 5, .. new byte[5]],
            old = [.. "TAG"u8, .. new byte[125]];

        using AudioStream plain = Open(Silence(10)),
            dressed = Open([.. tag, .. Silence(12), 1, 2, 3, .. Silence(6), .. old]);

        Assert.Equal(new AudioStreamInfo("MP3", 44100, 2, 10 * 1152, plain.Info.BitRate, null), plain.Info);
        Assert.InRange(plain.Info.BitRate!.Value, 127_000, 129_000);
        Assert.Equal(18 * 1152, dressed.Info.FrameCount);
        Assert.Equal(new float[18 * 1152 * 2], AudioTestFiles.ReadAll(dressed));
    }

    [Fact]
    public void What_an_encoder_added_is_not_heard()
    {
        // The frame that LAME puts first, of which 576 samples before the sound and 1000 behind it are to be left out.
        byte[] first = Silence(1);
        "Info"u8.CopyTo(first.AsSpan(36));
        // Ten frames, and the bytes of eleven.
        (first[43], first[47], first[50], first[51]) = (3, 10, 11 * FrameBytes >> 8, 11 * FrameBytes & 0xFF);
        "LAME3.100"u8.CopyTo(first.AsSpan(36 + 16));
        int delays = 576 << 12 | 1000;
        (first[36 + 37], first[36 + 38], first[36 + 39]) = ((byte)(delays >> 16), (byte)(delays >> 8), (byte)delays);

        using AudioStream stream = Open([.. first, .. Silence(10)]);

        Assert.Equal(10 * 1152 - 576 - 1000, stream.Info.FrameCount);
        Assert.Equal(stream.Info.FrameCount * 2, AudioTestFiles.ReadAll(stream).Length);
    }

    [Fact]
    public void A_seek_stops_at_the_end()
    {
        using AudioStream stream = Open(Silence(20));

        stream.Seek(12345);
        Assert.Equal((20 * 1152 - 12345) * 2, AudioTestFiles.ReadAll(stream).Length);
        stream.Seek(1_000_000);
        Assert.Equal(20 * 1152, stream.Position);
        Assert.Equal(0, stream.Read(new float[4]));
    }

    [Theory]
    [InlineData((byte)0xFD, (byte)0x80, "MP2", 1152)]
    [InlineData((byte)0xFF, (byte)0x40, "MP1", 384)]
    public void Lower_layers_are_named(byte second, byte third, string name, int samples)
    {
        // Both have 128 kbit/s.
        int length = name == "MP2" ? FrameBytes : 12 * 128_000 / 44100 * 4;
        byte[] file = new byte[4 * length];
        for (int i = 0; i < 4; i++)
            ((ReadOnlySpan<byte>)[0xFF, second, third, 0]).CopyTo(file.AsSpan(i * length));

        using AudioStream stream = Open(file);

        Assert.Equal((name, 4L * samples), (stream.Info.Codec, stream.Info.FrameCount));
    }

    [Fact]
    public void Limits_are_kept_and_files_without_frames_refused()
    {
        Assert.Throws<AudioLimitExceededException>(() => Open(Silence(10), new AudioLimits { MaxFrames = 11519 }));
        Assert.Throws<AudioLimitExceededException>(() => Open(Silence(10), new AudioLimits { MaxChannels = 1 }));
        Assert.Throws<AudioLimitExceededException>(() => Open(Silence(10), new AudioLimits { MaxInputBytes = 4169 }));
        Assert.Throws<MalformedFileException>(() => Open(new byte[5000]));
    }

    // Frames of 128 kbit/s without any sound in them.
    private static byte[] Silence(int frames)
    {
        byte[] file = new byte[frames * FrameBytes];
        for (int i = 0; i < frames; i++)
            ((ReadOnlySpan<byte>)[0xFF, 0xFB, 0x90, 0]).CopyTo(file.AsSpan(i * FrameBytes));
        return file;
    }

    private static AudioStream Open(byte[] file, AudioLimits? limits = null) =>
        new MpegDecoder().Open(ByteSource.FromMemory(file), new AudioDecodeOptions { Limits = limits ?? AudioLimits.Default });
}
