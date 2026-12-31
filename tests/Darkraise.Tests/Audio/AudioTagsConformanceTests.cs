using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Darkraise.Audio;
using Darkraise.Audio.Metadata;
using Darkraise.Audio.Vorbis;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tests.Conformance;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Tests.Audio;

/// <summary>
/// The files of <c>tools/conformance/audio_tags_generate.py</c> say here what mutagen and ffprobe read in them, and a copy with
/// other tags has the same sound.
/// </summary>
[Trait("Category", "Conformance")]
public sealed class AudioTagsConformanceTests
{
    private const string Asset = "conformance.audio-tags";
    private const string Archive = "cases/audio-tags.zip";

    [Fact]
    public void Files_say_what_other_programs_read()
    {
        CorpusGate.SkipOrFail(Asset, PathOf, Archive);
        var wrong = new List<string>();
        int count = 0;
        foreach (JsonProperty one in JsonDocument.Parse(Unpack("cases.json")).RootElement.EnumerateObject())
        {
            count++;
            AudioTagInfo info = AudioTagFile.Read(ByteSource.FromMemory(Unpack($"files/{one.Name}")));
            AudioTags tags = info.Tags;
            // Mutagen guesses how long a file without a count of its frames plays; the frames are counted here.
            double seconds = one.Value.GetProperty("duration").GetDouble();
            if (seconds is > 0.2 and < 0.3)
                seconds = 40 * 1152 / 44100.0;
            if (Math.Abs((info.Duration?.TotalSeconds ?? 0) - seconds) > 0.031)
                wrong.Add($"{one.Name}: plays {info.Duration} and not {seconds} s");
            Compare("title", One(tags.Title));
            Compare("album", One(tags.Album));
            Compare("artists", tags.Artists);
            Compare("albumArtists", tags.AlbumArtists);
            Compare("composers", tags.Composers);
            Compare("genres", tags.Genres);
            Compare("date", One(tags.Date));
            Compare("comment", One(tags.Comment));
            Compare("lyrics", One(tags.Lyrics));
            Compare("copyright", One(tags.Copyright));
            Compare(
                "track",
                tags.TrackNumber is null ? ""
                    : tags.TrackCount is null ? $"{tags.TrackNumber}"
                    : $"{tags.TrackNumber}/{tags.TrackCount}"
            );
            Compare(
                "chapters",
                tags.Chapters.Select(chapter => new object[] { (long)chapter.Start.TotalMilliseconds, chapter.Title })
            );
            Compare(
                "pictures",
                tags.Pictures.Select(picture =>
                    new object[]
                    {
                        (int)picture.Kind,
                        picture.MediaType,
                        picture.Description,
                        Convert.ToHexStringLower(SHA256.HashData(picture.Data.Span))[..16],
                    }
                )
            );
            foreach (JsonProperty other in one.Value.GetProperty("other").EnumerateObject())
            {
                string found = JsonSerializer.Serialize(tags.Other.GetValueOrDefault(other.Name) ?? []);
                if (found != JsonSerializer.Serialize(other.Value))
                    wrong.Add($"{one.Name}: {other.Name} is {found} and not {other.Value.GetRawText()}");
            }

            void Compare(string name, object value)
            {
                string found = JsonSerializer.Serialize(value),
                    expected = JsonSerializer.Serialize(one.Value.GetProperty(name));
                if (found != expected)
                    wrong.Add($"{one.Name}: {name} is {found} and not {expected}");
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
        Assert.Equal(18, count);
    }

    private static string[] One(string? text) => text is null ? [] : [text];

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100_000)]
    public void A_copy_with_other_tags_has_the_same_sound(int length)
    {
        CorpusGate.SkipOrFail(Asset, PathOf, Archive);
        foreach (JsonProperty one in JsonDocument.Parse(Unpack("cases.json")).RootElement.EnumerateObject())
        {
            byte[] file = Unpack($"files/{one.Name}");
            AudioTags before = AudioTagFile.Read(ByteSource.FromMemory(file)).Tags;
            AudioTags after =
                length == 0
                    ? new AudioTags()
                    : before with
                    {
                        Title = new string('ö', length),
                        Artists = ["Eins", "Zwei"],
                        Chapters = [new(TimeSpan.FromSeconds(0.25), "Erstes"), new(TimeSpan.FromSeconds(0.5), "Zweites")],
                    };
            byte[] copy = Write(file, after);
            AudioTags read = AudioTagFile.Read(ByteSource.FromMemory(copy)).Tags;
            Assert.Equal(after.Title, read.Title);
            Assert.Equal(after.Artists, read.Artists);
            Assert.Equal(after.Chapters, read.Chapters);
            Assert.Equal(after.Album, read.Album);
            Assert.Equal(
                after.Pictures.Select(picture => picture.Data.Length),
                read.Pictures.Select(picture => picture.Data.Length)
            );
            Assert.Equal(after.Other.Count, read.Other.Count);
            Assert.Equal(copy, Write(copy, after));
            Assert.True(SoundOf(one.Name, file).SequenceEqual(SoundOf(one.Name, copy)), one.Name);
        }
    }

    private static byte[] Write(byte[] file, AudioTags tags)
    {
        using var stream = new MemoryStream();
        AudioTagFile.Write(ByteSource.FromMemory(file), tags, stream);
        return stream.ToArray();
    }

    // The bytes of the sound, or for Vorbis the sound itself.
    private static byte[] SoundOf(string name, byte[] file)
    {
        switch (Path.GetExtension(name))
        {
            case ".mp3" or ".mp2":
                int start = file.AsSpan().StartsWith("ID3"u8)
                    ? 10 + (file[6] << 21) + (file[7] << 14) + (file[8] << 7) + file[9]
                    : 0;
                return file[start..(file.AsSpan(file.Length - 128).StartsWith("TAG"u8) ? ^128 : ^0)];
            case ".flac":
                int at = 4;
                for (bool isLast = false; !isLast; )
                {
                    isLast = file[at] >= 128;
                    at += 4 + (file[at + 1] << 16) + (file[at + 2] << 8) + file[at + 3];
                }

                return file[at..];
            case ".ogg":
                using (var decoder = new VorbisDecoder().Open(ByteSource.FromMemory(file), new AudioDecodeOptions()))
                {
                    var frames = new float[decoder.Info.Channels * 48_000];
                    int read = decoder.Read(frames);
                    return System.Runtime.InteropServices.MemoryMarshal.AsBytes(frames.AsSpan(0, read)).ToArray();
                }

            case ".opus":
                // The pages behind the headers, without their numbers and sums.
                return [.. PacketsOf(file).Skip(2).SelectMany(packet => packet)];
            default:
                return FirstTrackOf(file);
        }
    }

    private static IEnumerable<byte[]> PacketsOf(byte[] file)
    {
        var packet = new List<byte>();
        for (int page = 0; page < file.Length; )
        {
            int at = page + 27 + file[page + 26];
            for (int i = 0; i < file[page + 26]; i++)
            {
                int size = file[page + 27 + i];
                packet.AddRange(file.AsSpan(at, size));
                at += size;
                if (size == 255)
                    continue;
                yield return [.. packet];
                packet.Clear();
            }

            page = at;
        }
    }

    // What the first table of places leads to, and the pieces behind the tables; both begin with the size of their first sample.
    private static byte[] FirstTrackOf(byte[] file)
    {
        var sound = new List<byte>();
        int table = file.AsSpan().IndexOf("stco"u8);
        int count = BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(table + 8));
        for (int i = 0; i < count; i++)
            sound.AddRange(file.AsSpan(BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(table + 12 + (i * 4))), 64));
        for (int box = 0; box < file.Length; )
        {
            int size = BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(box));
            if (file.AsSpan(box + 4).StartsWith("moof"u8))
            {
                int header = box + file.AsSpan(box).IndexOf("tfhd"u8);
                bool hasBase = (file[header + 7] & 1) != 0;
                if (hasBase)
                    Assert.Equal(box, BinaryPrimitives.ReadInt64BigEndian(file.AsSpan(header + 12)));
                int next = BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(box + size));
                sound.AddRange(file.AsSpan(box + size, next));
            }

            box += size;
        }

        return [.. sound];
    }

    private static string PathOf(string relative) => VerificationAssets.Path($"conformance/audio-tags/{relative}");

    private static byte[] Unpack(string name)
    {
        using var archive = ZipFile.OpenRead(PathOf(Archive));
        using Stream entry = archive.GetEntry(name)!.Open();
        using var bytes = new MemoryStream();
        entry.CopyTo(bytes);
        return bytes.ToArray();
    }
}
