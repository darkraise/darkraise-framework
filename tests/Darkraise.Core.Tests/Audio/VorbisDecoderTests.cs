using System.Buffers.Binary;
using Darkraise.Audio;
using Darkraise.Audio.Vorbis;
using Darkraise.Imaging;
using Darkraise.Media.Ogg;
using static Darkraise.Tests.Audio.AudioTestFiles;

namespace Darkraise.Tests.Audio;

public sealed class VorbisDecoderTests
{
    private readonly VorbisDecoder _decoder = new();

    [Fact]
    public void Open_ReportsTheStream()
    {
        using AudioStream stream = Open(_decoder, File.ReadAllBytes(VorbisCase("mono-44100-odd-length")));

        Assert.Equal("Vorbis", stream.Info.Codec);
        Assert.Equal(44100, stream.Info.SampleRate);
        Assert.Equal(1, stream.Info.Channels);
        Assert.Equal(12345, stream.Info.FrameCount);
        Assert.True(stream.Info.BitRate > 0);
        Assert.Null(stream.Info.BitsPerSample);
        Assert.Equal(12345, ReadAll(stream).Length);
    }

    [Theory]
    [InlineData("stereo-44100-transients")]
    [InlineData("six-48000")]
    [InlineData("mono-8000-best")]
    public void Seek_LandsOnTheFrameTheStraightDecodeHasThere(string id)
    {
        byte[] file = File.ReadAllBytes(VorbisCase(id));
        using AudioStream straight = Open(_decoder, file);
        float[] all = ReadAll(straight, 333);
        int channels = straight.Info.Channels;
        long frames = straight.Info.FrameCount!.Value;
        using AudioStream stream = Open(_decoder, file);
        var part = new float[50 * channels];

        foreach (long frame in new[] { frames / 2, 0, 1, 255, 1023, frames - 50, frames / 3, 2049, 7 })
        {
            stream.Seek(frame);
            int read = stream.Read(part);

            Assert.Equal(frame, stream.Position - read);
            Assert.Equal(
                all.AsSpan((int)(frame * channels), read * channels).ToArray(),
                part.AsSpan(0, read * channels).ToArray()
            );
        }
    }

    [Fact]
    public void Seek_PastTheEndReadsNothing()
    {
        using AudioStream stream = Open(_decoder, File.ReadAllBytes(VorbisCase("mono-8000-best")));

        stream.Seek(1_000_000);

        Assert.Equal(4000, stream.Position);
        Assert.Equal(0, stream.Read(new float[100]));
    }

    [Fact]
    public void Read_ContinuesPastADamagedPage()
    {
        byte[] file = File.ReadAllBytes(VorbisCase("stereo-44100-transients"));
        List<long> pages = PageOffsets(file);
        file[pages[^2] + 40] ^= 0xFF;

        using AudioStream stream = Open(_decoder, file);
        float[] samples = ReadAll(stream);

        Assert.InRange(samples.Length, 1, 22050 * 2);
    }

    [Fact]
    public void Open_RefusesAFileOfNothingButStartsOfPages()
    {
        byte[] file = new byte[27 * 40_000];
        for (int at = 0; at < file.Length; at += 27)
        {
            "OggS"u8.CopyTo(file.AsSpan(at));
            file[at + 26] = 255;
        }

        Assert.Throws<MalformedFileException>(() => Open(_decoder, file));
    }

    [Fact]
    public void Open_ReadsATruncatedFileUpToItsLastWholePage()
    {
        byte[] file = File.ReadAllBytes(VorbisCase("stereo-44100-transients"));
        List<long> pages = PageOffsets(file);
        byte[] cut = file[..(int)(pages[^1] + 30)];

        using AudioStream stream = Open(_decoder, cut);
        long granule = BinaryPrimitives.ReadInt64LittleEndian(file.AsSpan((int)pages[^2] + 6));

        Assert.Equal(granule, stream.Info.FrameCount);
        Assert.Equal(granule * 2, ReadAll(stream).Length);
    }

    [Fact]
    public void Open_DecodesTheFirstLinkOfAChainedFile()
    {
        byte[] first = File.ReadAllBytes(VorbisCase("mono-8000-best"));
        byte[] second = File.ReadAllBytes(VorbisCase("mono-22050-default"));

        using AudioStream stream = Open(_decoder, [.. first, .. second]);

        Assert.Equal(8000, stream.Info.SampleRate);
        Assert.Equal(4000, ReadAll(stream).Length);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Seek_InAChainedFileWithADamagedPageGivesWhatPlayingGives(int fromTheEnd)
    {
        float[] tone = [.. Enumerable.Range(0, 110_250).Select(i => MathF.Sin(i * 0.0001f * (1000 + (i / 100f))) / 2)];
        byte[] whole = VorbisEncoder.Encode(new AudioClip(tone, 1, 22_050), new VorbisEncoderOptions()),
            damaged = [.. whole];
        Assert.True(PageOffsets(whole).Count > 4);
        damaged[PageOffsets(damaged)[^fromTheEnd] + 60] ^= 1;
        using AudioStream stream = Open(_decoder, [.. damaged, .. whole]);
        float[] played = ReadAll(stream);

        for (int frame = 0; frame < played.Length; frame += 9_973)
        {
            stream.Seek(frame, TestContext.Current.CancellationToken);
            Assert.Equal(played[frame..], ReadAll(stream));
        }

        using AudioStream one = Open(_decoder, whole);
        Assert.True(played.Length > ReadAll(one).Length);
    }

    [Fact]
    public void Seek_InFilesWhosePagesAreLostRepeatedOrMovedGivesWhatPlayingGives()
    {
        const int Files = 200;
        float[] tone = [.. Enumerable.Range(0, 60_000).Select(i => MathF.Sin(i * 0.02f * (1 + (i / 90_000f))) / 2)];
        byte[] whole = VorbisEncoder.Encode(new AudioClip(tone, 1, 22_050), new VorbisEncoderOptions());
        List<long> offsets = [.. PageOffsets(whole), whole.Length];
        int heard = 0;
        for (int seed = 0; seed < Files; seed++)
        {
            var random = new Random(seed);
            List<byte[]> pages = [];
            for (int link = random.Next(1, 3); link > 0; link--)
            {
                List<byte[]> own = [.. offsets.Zip(offsets.Skip(1), (from, to) => whole[(int)from..(int)to])];
                for (int change = random.Next(4); change > 0; change--)
                    Change(own, random);
                pages.AddRange(own);
            }

            try
            {
                using AudioStream stream = Open(_decoder, [.. pages.SelectMany(page => page)]);
                float[] played = ReadAll(stream);
                for (int i = 0; i < 3 && played.Length > 0; i++)
                {
                    int frame = random.Next(played.Length);
                    stream.Seek(frame, TestContext.Current.CancellationToken);
                    Assert.True(played.AsSpan(frame).SequenceEqual(ReadAll(stream)), $"File {seed}, frame {frame}");
                }

                heard++;
            }
            catch (FileFormatException) { }
        }

        Assert.InRange(heard, Files / 2, Files);

        static void Change(List<byte[]> pages, Random random)
        {
            const int FlagsAt = 5,
                GranuleAt = 6;
            int one = random.Next(pages.Count),
                other = random.Next(pages.Count);
            byte[] page = pages[one];
            switch (random.Next(6))
            {
                case 0 when pages.Count > 1:
                    pages.RemoveAt(one);
                    break;
                case 1:
                    pages.Insert(other, [.. page]);
                    break;
                case 2:
                    (pages[one], pages[other]) = (pages[other], page);
                    break;
                case 3:
                    page[^1] ^= 1;
                    break;
                case 4:
                    page[FlagsAt] ^= OggPage.Last;
                    OggPage.Seal(page);
                    break;
                default:
                    BinaryPrimitives.WriteInt64LittleEndian(page.AsSpan(GranuleAt), random.Next(-1, 60_000));
                    OggPage.Seal(page);
                    break;
            }
        }
    }

    [Fact]
    public void Open_RefusesAnOggFileWithoutVorbis()
    {
        byte[] file = File.ReadAllBytes(VorbisCase("mono-8000-best"));
        int body = 28 + file[26] - 1;
        "\u0001opus\0\0"u8.CopyTo(file.AsSpan(body));
        RepairCrc(file, 0);

        Assert.Throws<UnsupportedFormatException>(() => Open(_decoder, file));
        Assert.Throws<UnsupportedFormatException>(() => Open(_decoder, new byte[100]));
    }

    [Fact]
    public void Open_RefusesAStreamWithoutItsSetupHeader()
    {
        byte[] file = File.ReadAllBytes(VorbisCase("mono-8000-best"));
        List<long> pages = PageOffsets(file);

        Assert.Throws<MalformedFileException>(() => Open(_decoder, file[..(int)pages[1]]));
    }

    [Fact]
    public void Open_EnforcesEachLimit()
    {
        byte[] file = File.ReadAllBytes(VorbisCase("stereo-44100-transients"));

        Assert.Throws<AudioLimitExceededException>(() => Open(_decoder, file, new AudioLimits { MaxChannels = 1 }));
        Assert.Throws<AudioLimitExceededException>(() => Open(_decoder, file, new AudioLimits { MaxSampleRate = 44099 }));
        Assert.Throws<AudioLimitExceededException>(() => Open(_decoder, file, new AudioLimits { MaxFrames = 22049 }));
        Assert.Throws<AudioLimitExceededException>(() => Open(_decoder, file, new AudioLimits { MaxPacketBytes = 64 }));
        Assert.Throws<AudioLimitExceededException>(() => Open(_decoder, file, new AudioLimits { MaxCodebookValues = 100 }));
        Assert.Throws<AudioLimitExceededException>(() =>
            Open(_decoder, file, new AudioLimits { MaxInputBytes = file.Length - 1 })
        );
    }

    [Fact]
    public void Open_ObservesCancellation()
    {
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        Assert.Throws<OperationCanceledException>(() =>
            _decoder.Open(
                Darkraise.IO.ByteSource.FromMemory(File.ReadAllBytes(VorbisCase("mono-8000-best"))),
                AudioDecodeOptions.Default,
                cancelled.Token
            )
        );
    }

    [Fact]
    public void FloorType0_IsUnsupported()
    {
        var bits = new VorbisBits();
        bits.Start(new byte[4], 4);

        Assert.Throws<UnsupportedFormatException>(() => VorbisFloor.Read(bits, 1));
    }

    [Theory]
    [InlineData(64)]
    [InlineData(256)]
    [InlineData(2048)]
    public void Imdct_MatchesTheSpecificationsSum(int n)
    {
        var random = new Random(n);
        float[] x = [.. Enumerable.Range(0, n / 2).Select(_ => (float)((random.NextDouble() * 2) - 1))];
        var y = new float[n];

        new Imdct(n).Inverse(x, y);

        for (int i = 0; i < n; i++)
        {
            double sum = 0;
            for (int k = 0; k < n / 2; k++)
                sum += x[k] * Math.Cos(Math.PI / 2 / n * ((2 * i) + 1 + (n / 2.0)) * ((2 * k) + 1));
            Assert.Equal(sum, y[i], 0.0005 * Math.Sqrt(n));
        }
    }

    private static List<long> PageOffsets(byte[] file)
    {
        var offsets = new List<long>();
        int at = 0;
        while (at + 27 <= file.Length)
        {
            offsets.Add(at);
            int segments = file[at + 26];
            at += 27 + segments + file.AsSpan(at + 27, segments).ToArray().Sum(b => b);
        }

        return offsets;
    }

    private static void RepairCrc(byte[] file, int page)
    {
        int segments = file[page + 26];
        int length = 27 + segments + file.AsSpan(page + 27, segments).ToArray().Sum(b => b);
        file.AsSpan(page + 22, 4).Clear();
        uint crc = 0;
        for (int i = 0; i < length; i++)
        {
            crc ^= (uint)file[page + i] << 24;
            for (int b = 0; b < 8; b++)
                crc = (crc & 0x80000000) != 0 ? (crc << 1) ^ 0x04C11DB7 : crc << 1;
        }

        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(page + 22), crc);
    }
}
