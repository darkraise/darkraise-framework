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
    public void A_floor_with_heights_that_no_floor_has_is_drawn_all_the_same()
    {
        // A codebook in which each entry is its own code, so that heights are told far beyond the 64 that this floor has. Drawn as they
        // are, two of them are as far from each other as no number tells.
        const int Entries = 1 << 22,
            CodeBits = 22;
        (int Place, int Value)[] points =
        [
            (3547, Entries - 1),
            .. new[]
            {
                513,
                963,
                1356,
                1697,
                1992,
                2248,
                2468,
                2658,
                2818,
                2955,
                3072,
                3171,
                3254,
                3321,
                3378,
                3424,
                3461,
                3489,
                3512,
                3528,
                3539,
                3546,
                3545,
            }.Select(place => (place, 0)),
            (3540, 3_706_704),
        ];
        var bits = new List<bool>();
        Put(1, 16);
        Put(points.Length, 5);
        foreach (var _ in points)
            Put(0, 4);
        // One class of one point without choices, which takes the first codebook; heights count four times.
        Put(0, 3 + 2);
        Put(1, 8);
        Put(3, 2);
        Put(15, 4);
        foreach ((int place, _) in points)
            Put(place, 15);
        Put(0x564342, 24);
        Put(1, 16);
        Put(Entries, 24);
        Put(1, 1);
        Put(CodeBits - 1, 5);
        Put(Entries, 23);
        Put(0, 4);
        Put(1, 1);
        Put(0, 6 + 6);
        foreach ((_, int value) in points)
        {
            for (int i = CodeBits - 1; i >= 0; i--)
                Put(value >> i & 1, 1);
        }

        Put(0, 32);
        byte[] data = new byte[(bits.Count + 7) / 8];
        for (int i = 0; i < bits.Count; i++)
            data[i / 8] |= (byte)(bits[i] ? 1 << i % 8 : 0);
        var reader = new VorbisBits();
        reader.Start(data, data.Length);
        long budget = 0;
        VorbisFloor floor = VorbisFloor.Read(reader, 1);
        VorbisCodebook book = VorbisCodebook.Read(reader, ref budget, AudioLimits.Default.MaxCodebookValues);
        float[] curve = new float[4096];

        Assert.True(floor.Decode(reader, [book], new int[floor.Values], new bool[floor.Values], curve, curve.Length));

        Assert.All(curve, height => Assert.InRange(height, 1e-8f, 1f));
        // The curve rises to the first point, which is as high as can be.
        Assert.Equal(1f, curve[3547]);
        for (int i = 1; i < 3500; i++)
            Assert.True(curve[i] >= curve[i - 1], $"The curve falls at {i}.");

        void Put(int value, int count)
        {
            for (int i = 0; i < count; i++)
                bits.Add((value >> i & 1) != 0);
        }
    }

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
        byte[] whole = VorbisEncoder.Encode(new AudioClip(22_050, 1, tone), new VorbisEncoderOptions()),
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
        byte[] whole = VorbisEncoder.Encode(new AudioClip(22_050, 1, tone), new VorbisEncoderOptions());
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
