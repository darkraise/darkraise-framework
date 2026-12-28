using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tests.Conformance;
using Darkraise.IO;
using Darkraise.Media;
using Xunit;

namespace Darkraise.Tests.Media;

/// <summary>The files of <c>tools/conformance/media_generate.py</c> say here what ffprobe reads in them.</summary>
[Trait("Category", "Conformance")]
public sealed class MediaConformanceTests
{
    private const string Asset = "conformance.media";
    private const string Archive = "cases/media.zip";

    // Millionths of a second: a unit of Matroska, and the rounding of what is told in finer ones.
    private const long MostApart = 25;

    [Fact]
    public void Files_have_the_packets_that_FFmpeg_finds()
    {
        CorpusGate.SkipOrFail(Asset, PathOf, Archive);
        using ZipArchive archive = ZipFile.OpenRead(PathOf(Archive));
        var wrong = new List<string>();
        int count = 0;
        foreach (JsonProperty one in JsonDocument.Parse(Unpack(archive, "cases.json")).RootElement.EnumerateObject())
        {
            count++;
            using MediaReader reader = MediaReader.Open(ByteSource.FromMemory(Unpack(archive, one.Name)));
            if (Compare(reader, one.Value) is { } fault)
                wrong.Add($"{one.Name}: {fault}");
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
        Assert.Equal(43, count);
    }

    [Fact]
    public void Files_behind_each_other_play_one_after_the_other()
    {
        CorpusGate.SkipOrFail(Asset, PathOf, Archive);
        using ZipArchive archive = ZipFile.OpenRead(PathOf(Archive));

        using MediaReader reader = MediaReader.Open(ByteSource.FromMemory(Unpack(archive, "opus-chained.ogg")));
        List<MediaPacket> packets = ReadAll(reader);

        Assert.Equal(4, reader.Duration!.Value.TotalSeconds, 3);
        Assert.Equal(101 + 34, packets.Count);
        // The second begins with samples that are not heard, as the first did.
        Assert.Equal(2 * 48000 - 312, packets[101].Time);
        Assert.False(packets[101].CodecData.IsEmpty, "The second has the same header, but a decoder has to begin anew.");
        Assert.Equal(1, packets.Count(packet => !packet.CodecData.IsEmpty));
        reader.Seek(TimeSpan.FromSeconds(3));
        Assert.True(reader.TryRead(out MediaPacket packet));
        Assert.InRange(packet.Time, 3 * 48000 - 2880, 3 * 48000);
    }

    [Theory]
    [InlineData(MediaFormat.Mp4, ".mp4")]
    [InlineData(MediaFormat.Matroska, ".mkv")]
    [InlineData(MediaFormat.MpegTs, ".ts")]
    [InlineData(MediaFormat.Ogg, ".ogg")]
    [InlineData(MediaFormat.Ivf, ".ivf")]
    public void Copies_have_the_same_packets(MediaFormat format, string extension)
    {
        CorpusGate.SkipOrFail(Asset, PathOf, Archive);
        // media_generate.py --check lets FFmpeg play what is written here.
        string? folder = Environment.GetEnvironmentVariable("DARKRAISE_MEDIA_DIR");
        using ZipArchive archive = ZipFile.OpenRead(PathOf(Archive));
        var wrong = new List<string>();
        int count = 0;
        foreach (JsonProperty one in JsonDocument.Parse(Unpack(archive, "cases.json")).RootElement.EnumerateObject())
        {
            byte[] file = Unpack(archive, one.Name);
            using MediaReader source = MediaReader.Open(ByteSource.FromMemory(file)),
                again = MediaReader.Open(ByteSource.FromMemory(file));
            if (!source.Tracks.Any(track => MediaWriter.CanHold(format, track)))
                continue;
            count++;
            using var stream = new MemoryStream();
            using MediaWriter writer = MediaWriter.Create(stream, format);
            IReadOnlyList<MediaTrack> left = writer.CopyFrom(source);
            writer.Finish();
            if (folder is not null)
                File.WriteAllBytes(Path.Combine(folder, $"{one.Name}+{extension}"), stream.ToArray());

            using MediaReader copy = MediaReader.Open(ByteSource.FromMemory(stream.ToArray()));
            int[] kept = [.. again.Tracks.Select(track => track.Index).Except(left.Select(track => track.Index))];
            List<MediaPacket> expected = ReadAll(again),
                found = ReadAll(copy);
            for (int i = 0; i < kept.Length; i++)
            {
                ((string mine, double seconds), (string theirs, double others)) = (
                    Tell(copy, i, found, format),
                    Tell(again, kept[i], expected, format)
                );
                if (mine != theirs || Math.Abs(seconds - others) > 0.0011)
                    wrong.Add($"{one.Name}, track {i}:\n  {mine} {seconds}\n  {theirs} {others}");
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
        Assert.True(count >= 3, $"{count} files can be copied.");
    }

    // How many packets a track has, how long it plays and what is in it.
    private static (string, double) Tell(MediaReader reader, int track, List<MediaPacket> packets, MediaFormat format)
    {
        MediaTrack one = reader.Tracks[track];
        MediaPacket[] own = [.. packets.Where(packet => packet.Track == track)];
        // Uncompressed sound can be cut elsewhere, and transport streams put before a key what a decoder needs.
        string count = one.BitsPerSample > 0 || own.Length == 0
                ? ""
                : $"{own.Length} packets, {own.Count(packet => packet.IsKey)} keys, ",
            hash = format == MediaFormat.MpegTs && one.Kind == MediaKind.Video
                ? ""
                : Convert.ToHexString(SHA256.HashData([.. own.SelectMany(packet => packet.Data.ToArray())]));
        // Nothing is heard of the first packet of Vorbis, so its time does not count.
        long[] times = [.. own.Skip(one.Codec == MediaCodecs.Vorbis ? 1 : 0).Select(packet => packet.Time)];
        double seconds =
            times.Length == 0 || one.BitsPerSample > 0 ? 0 : one.TimeBase.ToTimeSpan(times.Max() - times.Min()).TotalSeconds;
        return ($"{one.Codec} {one.Width}x{one.Height} {one.SampleRate} {one.Channels} {count}{hash}", seconds);
    }

    private static string? Compare(MediaReader reader, JsonElement expected)
    {
        JsonElement tracks = expected.GetProperty("tracks");
        if (tracks.GetArrayLength() != reader.Tracks.Count)
            return $"{reader.Tracks.Count} tracks and not {tracks.GetArrayLength()}";
        if (
            expected.GetProperty("duration") is { ValueKind: JsonValueKind.Number } duration
            && (reader.Duration is not { } own || Math.Abs(own.TotalSeconds - duration.GetDouble()) > 0.1)
        )
            return $"plays {reader.Duration} and not {duration}";
        List<MediaPacket> all = ReadAll(reader);
        for (int i = 0; i < reader.Tracks.Count; i++)
        {
            MediaTrack track = reader.Tracks[i];
            string mine =
                    $"{track.Codec} {track.Width}x{track.Height} {track.SampleRate} {track.Channels} {track.Language ?? "und"}",
                theirs =
                    $"{tracks[i].GetProperty("codec").GetString()} {tracks[i].GetProperty("size")} {tracks[i].GetProperty("sound")} "
                    + tracks[i].GetProperty("language").GetString();
            if (mine != theirs)
                return $"{mine} and not {theirs}";
            MediaPacket[] packets = [.. all.Where(packet => packet.Track == i)];
            JsonElement[] others = [.. tracks[i].GetProperty("packets").EnumerateArray()];
            if (packets.Length != others.Length)
                return $"{packets.Length} packets of {track.Codec} and not {others.Length}";
            for (int j = 0; j < packets.Length; j++)
            {
                MediaPacket packet = packets[j];
                string hash = Convert.ToHexStringLower(SHA256.HashData(packet.Data.Span));
                if (
                    !IsNear(others[j][0], packet.Time)
                    || !IsNear(others[j][1], packet.DecodeTime)
                    || others[j][2].GetBoolean() != packet.IsKey
                    || (others[j][3].ValueKind == JsonValueKind.Number && others[j][3].GetInt32() != packet.Data.Length)
                    || (others[j][4].ValueKind == JsonValueKind.String && others[j][4].GetString() != hash)
                )
                    return $"packet {j} of {track.Codec} is {Micros(packet.Time)} {Micros(packet.DecodeTime)} {packet.IsKey} "
                        + $"{packet.Data.Length} {hash} and not {others[j]}";
            }

            bool IsNear(JsonElement value, long time) =>
                value.ValueKind != JsonValueKind.Number || Math.Abs(value.GetInt64() - Micros(time)) <= MostApart;

            long Micros(long time) => MediaTimeBase.Scale(time, track.TimeBase, MediaTimeBase.PerSecond(1_000_000));
        }

        return null;
    }

    private static List<MediaPacket> ReadAll(MediaReader reader)
    {
        var packets = new List<MediaPacket>();
        while (reader.TryRead(out MediaPacket packet))
            packets.Add(packet);
        return packets;
    }

    private static byte[] Unpack(ZipArchive archive, string name)
    {
        using Stream entry = archive.GetEntry(name)!.Open();
        using var bytes = new MemoryStream();
        entry.CopyTo(bytes);
        return bytes.ToArray();
    }

    private static string PathOf(string relative) => VerificationAssets.Path($"conformance/media/{relative}");
}
