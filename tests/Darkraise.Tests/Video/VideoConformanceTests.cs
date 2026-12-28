using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tests.Conformance;
using Darkraise.IO;
using Darkraise.Media;
using Darkraise.Video;
using Darkraise.Video.H264;
using Darkraise.Video.Hevc;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Tests.Video;

/// <summary>The clips of <c>tools/conformance/video_generate.py</c> have the frames that libvpx and FFmpeg decode.</summary>
[Trait("Category", "Conformance")]
public sealed class VideoConformanceTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public void Clips_have_the_frames_of_the_reference_decoders(int threads)
    {
        using ZipArchive archive = OpenCorpus();
        var wrong = new List<string>();
        int count = 0;
        foreach ((string name, string[] sums) in ReadCases(archive))
        {
            using VideoReader reader = VideoReader.Open(
                ByteSource.FromMemory(Unpack(archive, name)),
                new VideoDecodeOptions { Threads = threads }
                    .WithH264()
                    .WithHevc()
            );
            string[] own = [.. ReadAll(reader).Select(frame => frame.Sum)];
            int same = own.AsSpan().CommonPrefixLength(sums);
            if (same != sums.Length || own.Length != same)
                wrong.Add($"{name}: frame {same} of {own.Length} differs, and there should be {sums.Length}");
            count += own.Length;
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
        Assert.Equal(2047, count);
    }

    [Fact]
    public void After_a_seek_the_same_is_seen()
    {
        using ZipArchive archive = OpenCorpus();
        var wrong = new List<string>();
        foreach ((string name, string[] _) in ReadCases(archive))
        {
            using VideoReader reader = VideoReader.Open(
                ByteSource.FromMemory(Unpack(archive, name)),
                VideoDecodeOptions.Default.WithH264().WithHevc()
            );
            List<(TimeSpan Time, string Sum)> all = ReadAll(reader);
            foreach (int number in (int[])[all.Count / 2, all.Count - 1, 0, all.Count / 3])
            {
                reader.Seek(all[number].Time);
                if (!ReadAll(reader).SequenceEqual(all[number..]))
                    wrong.Add($"{name}: from frame {number} on");
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    // x265 leaves small differences where it refreshes, so that the sums are those of FFmpeg for the same packets, for the first and
    // the last frame that is shown.
    [Theory]
    [InlineData(1, 12, "ebbf4699d9a39e360887cd6f7fda4b62", "32db189dd78fd9b558818c561275907d")]
    [InlineData(3, 9, "aaf2ddff130031bf63eef8fb31e1fcc3", "ba42dd55901858609438fd7d9df9ea71")]
    [InlineData(6, 6, "3c969b28ab6143ff281150e9ef3ffcea", "8e925aedcce8277c25bb8bc03494631d")]
    public void Hevc_that_is_refreshed_bit_by_bit_is_decoded_from_the_middle(
        int first,
        int count,
        string firstSum,
        string lastSum
    )
    {
        using ZipArchive archive = OpenCorpus();
        using MediaReader media = MediaReader.Open(ByteSource.FromMemory(Unpack(archive, "hevc-refresh.mp4")));
        var packets = new List<MediaPacket>();
        while (media.TryRead(out MediaPacket packet))
            packets.Add(packet);
        packets.RemoveRange(0, first);
        using VideoPacketDecoder decoder = VideoPacketDecoder.TryCreate(media.Tracks[0], VideoDecodeOptions.Default.WithHevc())!;
        Assert.False(decoder.TryDecode(packets[0]));

        // A message that all is right sixteen pictures later, which x265 does not write.
        packets[0] = packets[0] with
        {
            Data = (byte[])[0, 0, 0, 7, 39 << 1, 1, 6, 2, 0x04, 0x14, 0x80, .. packets[0].Data.Span],
        };
        Assert.All(packets, packet => Assert.True(decoder.TryDecode(packet)));
        decoder.Finish();

        var sums = new List<string>();
        while (decoder.TryTake(out VideoFrame? frame))
        {
            using (frame)
                sums.Add(SumOf(frame));
        }

        Assert.Equal((count, firstSum, lastSum), (sums.Count, sums[0], sums[^1]));
    }

    [Fact]
    public void Red_green_and_blue_are_told_as_they_are()
    {
        using ZipArchive archive = OpenCorpus();
        using VideoReader reader = VideoReader.Open(ByteSource.FromMemory(Unpack(archive, "vp9-rgb.webm")));
        while (reader.TryRead(out VideoFrame? frame))
        {
            using (frame)
            using (PixelBuffer pixels = frame.ToPixels())
            {
                // The planes are green, blue and red.
                byte[][] planes = [Read(frame, 2), Read(frame, 0), Read(frame, 1)];
                for (int y = 0; y < frame.Height; y++)
                {
                    ReadOnlySpan<byte> row = pixels.GetRow(0, y);
                    for (int i = 0; i < 3 * frame.Width; i++)
                        Assert.Equal(planes[i % 3][y * frame.Width + i / 3], row[i]);
                }
            }
        }
    }

    private static byte[] Read(VideoFrame frame, int plane)
    {
        (int width, int height) = frame.GetPlaneSize(plane);
        byte[] samples = new byte[width * height * frame.BytesPerSample];
        frame.CopyPlane(plane, samples, width * frame.BytesPerSample);
        return samples;
    }

    private static List<(TimeSpan Time, string Sum)> ReadAll(VideoReader reader)
    {
        var frames = new List<(TimeSpan, string)>();
        while (reader.TryRead(out VideoFrame? frame))
        {
            using (frame)
            {
                frames.Add((frame.Time, SumOf(frame)));
            }
        }

        return frames;
    }

    private static string SumOf(VideoFrame frame) =>
        Convert.ToHexStringLower(Md5([.. Enumerable.Range(0, frame.PlaneCount).SelectMany(plane => Read(frame, plane))]));

    private static byte[] Md5(byte[] samples)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
        hash.AppendData(samples);
        return hash.GetHashAndReset();
    }

    private static List<(string Name, string[] Sums)> ReadCases(ZipArchive archive) =>
        [
            .. JsonDocument
                .Parse(Unpack(archive, "cases.json"))
                .RootElement.EnumerateObject()
                .Select(one =>
                    (one.Name, (string[])[.. one.Value.GetProperty("frames").EnumerateArray().Select(sum => sum.GetString()!)])
                ),
        ];

    private static byte[] Unpack(ZipArchive archive, string name)
    {
        using Stream entry = archive.GetEntry(name)!.Open();
        using var bytes = new MemoryStream();
        entry.CopyTo(bytes);
        return bytes.ToArray();
    }

    private static ZipArchive OpenCorpus()
    {
        const string Archive = "cases/video.zip";
        CorpusGate.SkipOrFail("conformance.video", PathOf, Archive);
        return ZipFile.OpenRead(PathOf(Archive));

        static string PathOf(string relative) => VerificationAssets.Path(Path.Combine("conformance", "video", relative));
    }
}
