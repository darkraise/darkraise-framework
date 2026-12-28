using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tests.Conformance;
using Darkraise.IO;
using Darkraise.Video;
using Darkraise.Video.H264;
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
                new VideoDecodeOptions { Threads = threads }.WithH264()
            );
            string[] own = [.. ReadAll(reader).Select(frame => frame.Sum)];
            int same = own.AsSpan().CommonPrefixLength(sums);
            if (same != sums.Length || own.Length != same)
                wrong.Add($"{name}: frame {same} of {own.Length} differs, and there should be {sums.Length}");
            count += own.Length;
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
        Assert.Equal(1603, count);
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
                VideoDecodeOptions.Default.WithH264()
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
                byte[] samples = [.. Enumerable.Range(0, frame.PlaneCount).SelectMany(plane => Read(frame, plane))];
                frames.Add((frame.Time, Convert.ToHexStringLower(Md5(samples))));
            }
        }

        return frames;
    }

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
