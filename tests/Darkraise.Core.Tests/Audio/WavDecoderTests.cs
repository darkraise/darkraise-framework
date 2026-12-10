using System.Buffers.Binary;
using Darkraise.Audio;
using Darkraise.Audio.Wav;
using Darkraise.Imaging;
using static Darkraise.Tests.Audio.AudioTestFiles;

namespace Darkraise.Tests.Audio;

public sealed class WavDecoderTests
{
    private readonly WavDecoder _decoder = new();

    [Fact]
    public void Open_ReadsTheToneFixture()
    {
        byte[] file = File.ReadAllBytes(Fixture("wav/tone.wav"));

        using AudioStream stream = Open(_decoder, file);
        float[] samples = ReadAll(stream);

        Assert.Equal(new AudioStreamInfo("PCM", 8000, 1, 2000, 128_000, 16), stream.Info);
        Assert.Equal(2000, samples.Length);
        for (int i = 0; i < samples.Length; i++)
            Assert.Equal(BinaryPrimitives.ReadInt16LittleEndian(file.AsSpan(44 + (2 * i))) / 32768f, samples[i]);
    }

    [Theory]
    [InlineData(8, new byte[] { 0, 128, 255 }, new[] { -1f, 0f, 127 / 128f })]
    [InlineData(16, new byte[] { 0x00, 0x80, 0xFF, 0x7F, 0x00, 0x00 }, new[] { -1f, 32767 / 32768f, 0f })]
    [InlineData(24, new byte[] { 0x00, 0x00, 0x80, 0xFF, 0xFF, 0x7F, 0x00, 0x00, 0x40 }, new[] { -1f, 8388607 / 8388608f, 0.5f })]
    [InlineData(32, new byte[] { 0, 0, 0, 0x80, 0, 0, 0, 0xC0 }, new[] { -1f, -0.5f })]
    public void Read_ScalesIntegerPcmByItsWidth(int bits, byte[] data, float[] expected)
    {
        using AudioStream stream = Open(_decoder, Wav(Fmt(1, 1, 44100, bits), data));

        Assert.Equal(expected, ReadAll(stream));
        Assert.Equal(bits, stream.Info.BitsPerSample);
    }

    [Fact]
    public void Read_ScalesAContainerByItsWidthAndReportsTheValidBits()
    {
        // 20 valid bits at the top of 3-byte containers: 0x800000 is the lowest value, 0x400000 half the highest.
        byte[] fmt = Extensible(1, 1, 48000, 24, 20);

        using AudioStream stream = Open(_decoder, Wav(fmt, [0x00, 0x00, 0x80, 0x00, 0x00, 0x40]));

        Assert.Equal([-1f, 0.5f], ReadAll(stream));
        Assert.Equal(20, stream.Info.BitsPerSample);
    }

    [Fact]
    public void Read_ConvertsFloats()
    {
        var data32 = new byte[8];
        BinaryPrimitives.WriteSingleLittleEndian(data32, 0.25f);
        BinaryPrimitives.WriteSingleLittleEndian(data32.AsSpan(4), -1.5f);
        var data64 = new byte[8];
        BinaryPrimitives.WriteDoubleLittleEndian(data64, -0.125);

        using AudioStream single = Open(_decoder, Wav(Fmt(3, 2, 48000, 32), data32));
        using AudioStream wide = Open(_decoder, Wav(Extensible(3, 1, 48000, 64, 64), data64));

        Assert.Equal([0.25f, -1.5f], ReadAll(single));
        Assert.Equal("IEEE float", single.Info.Codec);
        Assert.Equal([-0.125f], ReadAll(wide));
    }

    [Fact]
    public void Read_ExpandsG711()
    {
        // ITU-T G.711: µ-law 0x00 and A-law 0x2A are -32124 and -32256; µ-law 0xFF and A-law 0xD5 are 0 and 8.
        using AudioStream mu = Open(_decoder, Wav(Fmt(7, 1, 8000, 8), [0x00, 0xFF, 0x80]));
        using AudioStream a = Open(_decoder, Wav(Fmt(6, 1, 8000, 8), [0x2A, 0xD5]));

        Assert.Equal([-32124 / 32768f, 0f, 32124 / 32768f], ReadAll(mu));
        Assert.Equal("µ-law", mu.Info.Codec);
        Assert.Equal([-32256 / 32768f, 8 / 32768f], ReadAll(a));
        Assert.Equal("A-law", a.Info.Codec);
    }

    [Fact]
    public void Open_SkipsOtherChunksAndTheirPadByte()
    {
        byte[] file = Wav(Fmt(1, 1, 8000, 16), [0x00, 0x40], Chunk("LIST", [1, 2, 3]));

        using AudioStream stream = Open(_decoder, file);

        Assert.Equal([0.5f], ReadAll(stream));
    }

    [Fact]
    public void Open_CutsADataChunkLongerThanTheFile()
    {
        byte[] file = Wav(Fmt(1, 2, 8000, 16), new byte[12]);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(40), 1_000_000);
        Array.Resize(ref file, file.Length - 2);

        using AudioStream stream = Open(_decoder, file);

        Assert.Equal(2, stream.Info.FrameCount);
        Assert.Equal(4, ReadAll(stream).Length);
    }

    [Fact]
    public void Seek_ThenReadMatchesTheStraightRead()
    {
        var data = new byte[2 * 3 * 500];
        for (int i = 0; i < data.Length; i++)
            data[i] = (byte)(i * 7);
        byte[] file = Wav(Fmt(1, 2, 22050, 24), data);
        using AudioStream straight = Open(_decoder, file);
        float[] all = ReadAll(straight, 37);

        using AudioStream stream = Open(_decoder, file);
        var part = new float[20];
        stream.Seek(123);
        int read = stream.Read(part);

        Assert.Equal(10, read);
        Assert.Equal(133, stream.Position);
        Assert.Equal(all.AsSpan(246, 20).ToArray(), part);
        stream.Seek(10_000);
        Assert.Equal(500, stream.Position);
        Assert.Equal(0, stream.Read(part));
    }

    [Theory]
    [InlineData("RIFX")]
    [InlineData("RF64")]
    public void Open_RefusesOtherContainersAsUnsupported(string magic)
    {
        byte[] file = Wav(Fmt(1, 1, 8000, 16), [0, 0]);
        System.Text.Encoding.ASCII.GetBytes(magic).CopyTo(file, 0);

        Assert.True(_decoder.CanDecode(file.AsSpan(0, 16), null));
        Assert.Throws<UnsupportedFormatException>(() => Open(_decoder, file));
    }

    [Fact]
    public void Open_RefusesOtherCodecsAsUnsupported()
    {
        Assert.Throws<UnsupportedFormatException>(() => Open(_decoder, Wav(Fmt(2, 1, 8000, 4, 256), new byte[256])));
        Assert.Throws<UnsupportedFormatException>(() =>
            Open(_decoder, Wav(Extensible(1, 1, 8000, 16, 16, new byte[14]), [0, 0]))
        );
    }

    [Fact]
    public void Open_RefusesMalformedFiles()
    {
        byte[] noData = Wav(Fmt(1, 1, 8000, 16), [0, 0]);
        "junk"u8.CopyTo(noData.AsSpan(36));

        Assert.Throws<MalformedFileException>(() => Open(_decoder, "RIFF\0\0\0\0WAVE"u8.ToArray()));
        Assert.Throws<MalformedFileException>(() => Open(_decoder, noData));
        Assert.Throws<MalformedFileException>(() => Open(_decoder, Wav(Fmt(1, 0, 8000, 16), [0, 0])));
        Assert.Throws<MalformedFileException>(() => Open(_decoder, Wav(Fmt(1, 1, 0, 16), [0, 0])));
        Assert.Throws<MalformedFileException>(() => Open(_decoder, Wav(Fmt(3, 1, 8000, 16), [0, 0])));
        Assert.Throws<MalformedFileException>(() => Open(_decoder, Wav(Fmt(1, 1, 8000, 72), new byte[9])));
        Assert.Throws<MalformedFileException>(() => Open(_decoder, Wav(Fmt(1, 1, 8000, 16)[..12], [0, 0])));
        Assert.Throws<MalformedFileException>(() => Open(_decoder, "OggS0123456789ab"u8.ToArray()));
    }

    [Fact]
    public void Open_EnforcesEachLimit()
    {
        byte[] file = Wav(Fmt(1, 2, 44100, 16), new byte[400]);

        Assert.Throws<AudioLimitExceededException>(() => Open(_decoder, file, new AudioLimits { MaxChannels = 1 }));
        Assert.Throws<AudioLimitExceededException>(() => Open(_decoder, file, new AudioLimits { MaxSampleRate = 44099 }));
        Assert.Throws<AudioLimitExceededException>(() => Open(_decoder, file, new AudioLimits { MaxFrames = 99 }));
        Assert.Throws<AudioLimitExceededException>(() =>
            Open(_decoder, file, new AudioLimits { MaxInputBytes = file.Length - 1 })
        );
        using AudioStream atLimits = Open(
            _decoder,
            file,
            new AudioLimits
            {
                MaxChannels = 2,
                MaxSampleRate = 44100,
                MaxFrames = 100,
                MaxInputBytes = file.Length,
            }
        );
        Assert.Equal(100, atLimits.Info.FrameCount);
    }

    [Fact]
    public void OpenAndRead_ObserveCancellation()
    {
        byte[] file = Wav(Fmt(1, 1, 8000, 16), new byte[100]);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        Assert.Throws<OperationCanceledException>(() =>
            _decoder.Open(Darkraise.IO.ByteSource.FromMemory(file), AudioDecodeOptions.Default, cancelled.Token)
        );
        using AudioStream stream = Open(_decoder, file);
        Assert.Throws<OperationCanceledException>(() => stream.Read(new float[10], cancelled.Token));
    }

    [Fact]
    public void CanDecode_TakesTheSignatureOrTheExtension()
    {
        Assert.True(_decoder.CanDecode("RIFF\0\0\0\0WAVEfmt "u8, null));
        Assert.False(_decoder.CanDecode("RIFF\0\0\0\0WEBPVP8 "u8, ".webp"));
        Assert.True(_decoder.CanDecode([], ".WAV"));
    }
}
