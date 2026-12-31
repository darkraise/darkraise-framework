using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Darkraise.Audio;
using Darkraise.Audio.Metadata;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Tests.Audio.Metadata;

public sealed class AudioTagFileTests
{
    // Frames of 417 bytes: MPEG 1, layer III, 128 kbit/s, 44,100 Hz.
    private const int FrameLength = 417;

    private static readonly byte[] s_png = [0x89, .. "PNG\r\n"u8, 0x1A, (byte)'\n', 1, 2, 3];

    private static AudioTags All =>
        new()
        {
            Title = "Т",
            Album = "Album",
            Artists = ["One", "Two"],
            AlbumArtists = ["Both"],
            Composers = ["Somebody"],
            Genres = ["Jazz", "Own"],
            TrackNumber = 3,
            TrackCount = 12,
            DiscNumber = 1,
            DiscCount = 2,
            Date = "2024-05-06",
            Comment = "Two\nlines",
            Lyrics = "La",
            Copyright = "Me",
            Publisher = "Us",
            Pictures = [AudioPicture.FrontCover(s_png)],
            Chapters = [new(TimeSpan.Zero, "First"), new(TimeSpan.FromSeconds(1.5), "Zweites ö")],
            Other = new Dictionary<string, IReadOnlyList<string>> { ["Narrator"] = ["N"], ["MOOD"] = ["calm", "sad"] },
        };

    [Theory]
    [InlineData("mp3")]
    [InlineData("mp4")]
    [InlineData("flac")]
    [InlineData("opus")]
    public void All_tags_are_written_and_read(string kind)
    {
        byte[] file = Make(kind);
        AudioTags expected = All;

        AudioTags read = Read(Write(file, expected)).Tags;

        Assert.Equal(expected.Title, read.Title);
        Assert.Equal(expected.Album, read.Album);
        Assert.Equal(expected.Artists, read.Artists);
        Assert.Equal(expected.AlbumArtists, read.AlbumArtists);
        Assert.Equal(expected.Composers, read.Composers);
        Assert.Equal(expected.Genres, read.Genres);
        Assert.Equal((3, 12, 1, 2), (read.TrackNumber, read.TrackCount, read.DiscNumber, read.DiscCount));
        Assert.Equal(expected.Date, read.Date);
        Assert.Equal(2024, read.Year);
        Assert.Equal(expected.Comment, read.Comment);
        Assert.Equal(expected.Lyrics, read.Lyrics);
        Assert.Equal(expected.Copyright, read.Copyright);
        Assert.Equal(expected.Publisher, read.Publisher);
        Assert.Equal(expected.Chapters, read.Chapters);
        Assert.Equal(s_png, read.Cover!.Data.ToArray());
        Assert.Equal("image/png", read.Cover.MediaType);
        Assert.Equal(["N"], read.Other["narrator"]);
        Assert.Equal(["calm", "sad"], read.Other["mood"]);
        Assert.Equal(2, read.Other.Count);
    }

    [Theory]
    [InlineData("mp3")]
    [InlineData("mp4")]
    [InlineData("flac")]
    [InlineData("opus")]
    public void The_same_tags_give_the_same_file_and_none_give_none(string kind)
    {
        byte[] file = Write(Make(kind), All);

        Assert.Equal(file, Write(file, Read(file).Tags));

        AudioTags none = Read(Write(file, new AudioTags())).Tags;
        Assert.Null(none.Title);
        Assert.Null(none.TrackNumber);
        Assert.Empty(none.Artists);
        Assert.Empty(none.Pictures);
        Assert.Empty(none.Chapters);
        Assert.Empty(none.Other);
    }

    [Fact]
    public void A_file_is_replaced_and_a_failure_leaves_it()
    {
        string folder = Directory.CreateTempSubdirectory("darkraise-tags").FullName;
        try
        {
            string path = Path.Combine(folder, "a.mp3");
            File.WriteAllBytes(path, Make("mp3"));
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead);

            AudioTagFile.Save(path, All);

            Assert.Equal("Т", AudioTagFile.Read(path).Tags.Title);
            if (!OperatingSystem.IsWindows())
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead, File.GetUnixFileMode(path));
            byte[] saved = File.ReadAllBytes(path);
            Assert.Throws<ArgumentException>(() => AudioTagFile.Save(path, All with { Title = "a\0b" }));
            Assert.Equal(saved, File.ReadAllBytes(path));
            Assert.Single(Directory.GetFiles(folder));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Tags_that_no_file_can_hold_are_refused()
    {
        byte[] file = Make("mp3");

        Assert.Throws<ArgumentException>(() => Write(file, new() { TrackNumber = 70_000 }));
        Assert.Throws<ArgumentException>(() =>
            Write(file, new() { Chapters = [new(TimeSpan.FromSeconds(2), "b"), new(TimeSpan.Zero, "a")] })
        );
        Assert.Throws<ArgumentException>(() => Write(file, Named("", "x")));
        Assert.Throws<ArgumentException>(() => Write(file, Named("TIT2", "x")));
        Assert.Throws<ArgumentException>(() => Write(Make("mp4"), Named("tmpo", "fast")));
        Assert.Throws<ArgumentException>(() => Write(Make("mp4"), Named("tmpo", "70000")));
        Assert.Throws<ArgumentException>(() => AudioPicture.FrontCover("text"u8.ToArray()));
    }

    [Fact]
    public void Other_files_are_refused()
    {
        Assert.Throws<UnsupportedFormatException>(() => Read([]));
        Assert.Throws<UnsupportedFormatException>(() => Read("RIFF....WAVEfmt "u8.ToArray()));
        Assert.Throws<UnsupportedFormatException>(() => Read(Tag(4, 0, Frame24("TIT2", Latin("x")))));
        Assert.Throws<UnsupportedFormatException>(() => Read([0, 0, 0, 8, .. "ftyp"u8]));
    }

    [Fact]
    public void The_limits_hold()
    {
        byte[] file = Write(Make("mp4"), new() { Lyrics = new string('l', 100_000) });

        Assert.Throws<AudioLimitExceededException>(() =>
            AudioTagFile.Read(ByteSource.FromMemory(file), new AudioTagOptions { MaxTagBytes = 50_000 })
        );
        Assert.Throws<AudioLimitExceededException>(() =>
            AudioTagFile.Read(ByteSource.FromMemory(file), new AudioTagOptions { MaxItems = 5 })
        );
        // 1 MiB of zeros in a frame of a few bytes.
        byte[] packed = Tag(4, 0, Frame24("TIT2", [0, 0, 0, 0, .. Pack(new byte[1 << 20])], 0x09), Sound(3));
        Assert.Throws<AudioLimitExceededException>(() =>
            AudioTagFile.Read(ByteSource.FromMemory(packed), new AudioTagOptions { MaxTagBytes = 100_000 })
        );
    }

    [Fact]
    public void Every_text_and_genre_of_a_frame_counts()
    {
        var options = new AudioTagOptions { MaxItems = 1000 };
        byte[] texts = Tag(4, 0, Frame24("TPE1", [3, .. Encoding.UTF8.GetBytes(string.Join('\0', new string[5000]))]), Sound(3));
        byte[] genres = Tag(
            4,
            0,
            Frame24("TCON", [3, .. Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("(1)", 5000)))]),
            Sound(3)
        );

        Assert.Throws<AudioLimitExceededException>(() => AudioTagFile.Read(ByteSource.FromMemory(texts), options));
        Assert.Throws<AudioLimitExceededException>(() => AudioTagFile.Read(ByteSource.FromMemory(genres), options));
        Assert.Equal(5000, Read(genres).Tags.Genres.Count);
    }

    [Fact]
    public void Damaged_pages_are_copied_up_to_a_number()
    {
        // The start of a page of 65,025 bytes that has another checksum.
        byte[] damaged = [.. "OggS"u8, .. new byte[22], 255, .. Enumerable.Repeat((byte)255, 255)];
        var longer = new AudioTags { Lyrics = new string('l', 100_000) };
        byte[] With(int count) =>
            [.. Make("opus"), .. Enumerable.Repeat(damaged, count).SelectMany(page => page), .. new byte[70_000]];

        byte[] written = Write(With(3), longer);

        Assert.Equal(3 * damaged.Length + 70_000, written.AsSpan().Length - written.AsSpan().IndexOf(damaged));
        Assert.Throws<MalformedFileException>(() => Write(With(2000), longer));
    }

    [Fact]
    public void Frames_of_version_2_2_get_their_new_names()
    {
        byte[] picture = [0, .. "PNG"u8, 3, .. "Cover\0"u8, .. s_png];
        byte[] file = Tag(
            2,
            0,
            [
                .. Frame22("TT2", Latin("Old")),
                .. Frame22("TYE", Latin("1998")),
                .. Frame22("PIC", picture),
                .. Frame22("TBP", Latin("120")),
                .. Frame22("TCO", Latin("(17)(CR)")),
            ],
            Sound(3)
        );

        AudioTags tags = Read(file).Tags;

        Assert.Equal("Old", tags.Title);
        Assert.Equal("1998", tags.Date);
        Assert.Equal(["Rock", "Cover"], tags.Genres);
        Assert.Equal(["120"], tags.Other["TBPM"]);
        Assert.Equal(("image/png", "Cover"), (tags.Pictures[0].MediaType, tags.Pictures[0].Description));
        Assert.Equal(s_png, tags.Pictures[0].Data.ToArray());
        // What does not change is in the new tag too.
        AudioTags changed = Read(Write(file, tags with { Title = "New" })).Tags;
        Assert.Equal(s_png, changed.Pictures[0].Data.ToArray());
        Assert.Equal(["Rock", "Cover"], changed.Genres);
        Assert.Equal("1998", changed.Date);
    }

    [Fact]
    public void The_date_of_version_2_3_is_put_together()
    {
        byte[] file = Tag(
            3,
            0,
            [.. Frame23("TDAT", Latin("0506")), .. Frame23("TYER", Latin("2001")), .. Frame23("TIME", Latin("0730"))],
            Sound(3)
        );

        Assert.Equal("2001-06-05T07:30", Read(file).Tags.Date);
    }

    [Fact]
    public void Zeros_that_hide_sound_are_taken_out()
    {
        byte[] text = [1, 0xFF, 0xFE, 0xE4, 0, 0xFF, 0];
        byte[] hidden = [1, 0xFF, 0, 0xFE, 0xE4, 0, 0xFF, 0, 0];

        // In 2.3 the size counts what is left, and the whole tag is hidden; in 2.4 every frame is.
        byte[] older = Tag(3, 0x80, [.. "TIT2"u8, 0, 0, 0, (byte)text.Length, 0, 0, .. hidden], Sound(3));
        byte[] newer = Tag(4, 0x80, Frame24("TIT2", hidden, 0x02), Sound(3));

        Assert.Equal("ä\u00FF", Read(older).Tags.Title);
        Assert.Equal("ä\u00FF", Read(newer).Tags.Title);
    }

    [Fact]
    public void Packed_frames_and_plain_sizes_are_read_and_secret_ones_left_out()
    {
        byte[] packed = Frame24("TIT2", [0, 0, 0, 5, .. Pack(Latin("Pack"))], 0x09);
        byte[] secret = Frame24("TALB", [1, .. Latin("x")], 0x04);
        // iTunes once wrote 200 as such, which reads as 72 there.
        byte[] plain = [.. "TPE1"u8, 0, 0, 0, 200, 0, 0, .. Latin(new string('a', 199))];

        AudioTags tags = Read(Tag(4, 0, [.. packed, .. secret, .. plain, .. Frame24("TCOM", Latin("After"))], Sound(3))).Tags;

        Assert.Equal("Pack", tags.Title);
        Assert.Null(tags.Album);
        Assert.Equal([new string('a', 199)], tags.Artists);
        Assert.Equal(["After"], tags.Composers);
    }

    [Fact]
    public void The_old_tag_at_the_end_is_read_and_kept_up_to_date()
    {
        byte[] old = new byte[128];
        "TAG"u8.CopyTo(old);
        "Old title"u8.CopyTo(old.AsSpan(3));
        "Old album"u8.CopyTo(old.AsSpan(63));
        "1987"u8.CopyTo(old.AsSpan(93));
        old[126] = 5;
        old[127] = 8;
        byte[] file = [.. Sound(3), .. old];

        AudioTags tags = Read(file).Tags;
        Assert.Equal(("Old title", "Old album", "1987", 5), (tags.Title, tags.Album, tags.Date, tags.TrackNumber));
        Assert.Equal(["Jazz"], tags.Genres);

        byte[] copy = Write(file, tags with { Title = "A new title that is longer than thirty letters" });
        Assert.Equal("A new title that is longer tha", Encoding.Latin1.GetString(copy, copy.Length - 125, 30));
        Assert.Equal("A new title that is longer than thirty letters", Read(copy).Tags.Title);
        Assert.Equal("Old album", Read(copy).Tags.Album);

        // The new tag comes first, and the old one fills its gaps.
        AudioTags both = Read([.. Tag(4, 0, Frame24("TIT2", Latin("New"))), .. file]).Tags;
        Assert.Equal(("New", "Old album"), (both.Title, both.Album));
    }

    [Fact]
    public void Unknown_frames_and_other_comments_stay()
    {
        byte[] comments =
        [
            .. Frame24("COMM", [0, .. "engiTunNORM\0 0001"u8]),
            .. Frame24("COMM", [0, .. "eng\0Mine"u8]),
            .. Frame24("PRIV", "owner\0data"u8.ToArray()),
        ];
        byte[] file = Tag(4, 0, comments, Sound(3));

        AudioTags tags = Read(file).Tags;
        Assert.Equal("Mine", tags.Comment);
        byte[] copy = Write(file, tags with { Comment = null });

        Assert.Null(Read(copy).Tags.Comment);
        Assert.True(copy.AsSpan().IndexOf("iTunNORM"u8) > 0);
        Assert.True(copy.AsSpan().IndexOf("owner\0data"u8) > 0);
    }

    [Fact]
    public void A_tag_that_fits_moves_nothing()
    {
        byte[] file = Write(Make("mp3"), All);

        Assert.Equal(file.Length, Write(file, All with { Title = "Another" }).Length);

        byte[] movie = Write(Make("mp4"), All);
        Assert.Equal(movie.Length, Write(movie, All with { Title = "Another" }).Length);
    }

    [Fact]
    public void An_old_tag_behind_the_sound_is_no_sound()
    {
        // The bytes before the sound would be a frame of 480 bytes if the title of the tag were the next one.
        byte[] frame = [0xFF, 0xFE, 0xA8, 0],
            sound = Sound(1),
            file = [.. frame, .. sound],
            tag = new byte[128];
        "TAG"u8.CopyTo(tag);
        frame.CopyTo(tag, 480 - file.Length);

        Assert.Equal(Read(sound).Duration, Read([.. file, .. tag]).Duration);
    }

    [Fact]
    public void Many_chapters_are_listed_in_parts()
    {
        AudioChapter[] chapters =
        [
            .. Enumerable.Range(0, 600).Select(i => new AudioChapter(TimeSpan.FromSeconds(i), $"Chapter {i}")),
        ];
        foreach (string kind in new[] { "mp3", "mp4", "flac", "opus" })
            Assert.Equal(chapters, Read(Write(Make(kind), new() { Chapters = chapters })).Tags.Chapters);
    }

    [Theory]
    [InlineData(3, 0, 3)]
    [InlineData(200, 0, 200)]
    [InlineData(3, 1000, 1000)]
    public void The_length_of_the_sound_is_measured(int frames, int counted, int expected)
    {
        byte[] sound = Sound(frames);
        if (counted > 0)
        {
            "Xing"u8.CopyTo(sound.AsSpan(36));
            sound[43] = 1;
            BinaryPrimitives.WriteInt32BigEndian(sound.AsSpan(44), counted);
        }

        // Some bytes that are no sound may stand before it.
        TimeSpan duration = Read([0xFF, 0xE0, 0, .. sound]).Duration!.Value;

        Assert.Equal(expected * 1152 / 44100.0, duration.TotalSeconds, 0.02);
    }

    [Fact]
    public void Places_that_no_longer_fit_four_bytes_get_eight()
    {
        byte[] file = Movie(uint.MaxValue - 10);

        byte[] copy = Write(file, All);

        int table = copy.AsSpan().IndexOf("co64"u8);
        Assert.True(table > 0 && copy.AsSpan().IndexOf("stco"u8) > table);
        Assert.Equal(
            uint.MaxValue - 10L + copy.Length - file.Length,
            BinaryPrimitives.ReadInt64BigEndian(copy.AsSpan(table + 12))
        );
    }

    [Fact]
    public void Numbers_of_an_MP4_file_are_texts_here()
    {
        AudioTags tags = new()
        {
            Other = new Dictionary<string, IReadOnlyList<string>>
            {
                ["tmpo"] = ["128"],
                ["stik"] = ["2"],
                ["org.example:Key"] = ["a", "b"],
                ["desc"] = ["Words"],
            },
        };

        byte[] file = Write(Make("mp4"), tags);

        AudioTags read = Read(file).Tags;
        Assert.Equal(["128"], read.Other["tmpo"]);
        Assert.Equal(["2"], read.Other["stik"]);
        Assert.Equal(["a", "b"], read.Other["org.example:Key"]);
        Assert.Equal(["Words"], read.Other["desc"]);
        int tempo = file.AsSpan().IndexOf("tmpo"u8);
        Assert.Equal([0, 0, 0, 18, .. "data"u8, 0, 0, 0, 21, 0, 0, 0, 0, 0, 128], file[(tempo + 4)..(tempo + 22)]);
    }

    [Fact]
    public void Texts_with_a_zero_in_the_file_do_not_stop_a_change()
    {
        byte[] file = Write(Make("flac"), new() { Album = "Al_bum" });
        file[file.AsSpan().IndexOf("Al_bum"u8) + 2] = 0;

        AudioTags tags = Read(file).Tags;

        Assert.Equal("Album", tags.Album);
        Assert.Equal("New", Read(Write(file, tags with { Title = "New" })).Tags.Title);
    }

    [Fact]
    public void Of_two_names_for_one_thing_only_the_one_that_counts_changes()
    {
        byte[] file = Flac("COMMENT=a", "DESCRIPTION=b", "YEAR=1999", "LABEL=c");

        AudioTags read = Read(file).Tags;
        AudioTags changed = Read(Write(file, read with { Comment = "new", Date = "2001" })).Tags;
        AudioTags cleared = Read(
            Write(file, read with { Comment = null, Other = new Dictionary<string, IReadOnlyList<string>>() })
        ).Tags;

        Assert.Equal(("a", "1999", "c"), (read.Comment, read.Date, read.Publisher));
        Assert.Equal(["b"], read.Other["DESCRIPTION"]);
        Assert.Equal(("new", "2001"), (changed.Comment, changed.Date));
        Assert.Equal(["b"], changed.Other["DESCRIPTION"]);
        Assert.Null(cleared.Comment);
        Assert.Contains(
            "YEAR=2001",
            Encoding.Latin1.GetString(Write(file, read with { Date = "2001" })),
            StringComparison.Ordinal
        );
        Assert.Throws<ArgumentException>(() => Write(Flac("LABEL=c"), Named("PUBLISHER", "x") with { Publisher = "c" }));
    }

    [Fact]
    public void What_stands_beside_a_change_is_kept()
    {
        // A picture of 7 x 9 pixels, 24 bits, and a block that is no picture.
        byte[] picture =
        [
            .. Big(3),
            .. Big(9),
            .. "image/png"u8,
            .. Big(0),
            .. Big(7),
            .. Big(9),
            .. Big(24),
            .. Big(0),
            .. Big((uint)s_png.Length),
            .. s_png,
        ];
        byte[] flac = Flac((6, picture), (6, [1, 2]));
        byte[] frames =
        [
            .. Frame24("COMM", [3, .. "engName\0Old"u8]),
            .. Frame24(
                "CHAP",
                [
                    .. "a\0"u8,
                    .. Big(0),
                    .. Big(9),
                    .. Big(0),
                    .. Big(0),
                    .. Frame24("TIT2", [3, .. "One"u8]),
                    .. Frame24("WXXX", [3, 0, .. "http://a"u8]),
                ]
            ),
        ];
        byte[] mp3 = Tag(4, 0, frames, Sound(3));
        AudioTags tags = Read(mp3).Tags;

        byte[] flac2 = Write(
            flac,
            Read(flac).Tags with
            {
                Pictures = [.. Read(flac).Tags.Pictures, AudioPicture.FrontCover((byte[])[.. s_png, 1])],
            }
        );
        byte[] mp32 = Write(mp3, tags with { Comment = "New", Chapters = [tags.Chapters[0] with { Title = "Two" }] });
        byte[] links = Flac("CHAPTER001=00:00:01.5", "CHAPTER001NAME=One", "CHAPTER001URL=http://a");
        byte[] links2 = Write(
            links,
            Read(links).Tags with
            {
                Chapters = [new(TimeSpan.Zero, "New"), new(TimeSpan.FromSeconds(1.5), "Two")],
            }
        );

        Assert.Equal(2, Read(flac2).Tags.Pictures.Count);
        Assert.True(flac2.AsSpan().IndexOf(picture) > 0 && flac2.AsSpan().IndexOf((ReadOnlySpan<byte>)[6, 0, 0, 2, 1, 2]) > 0);
        Assert.True(mp32.AsSpan().IndexOf("engName\0New"u8) > 0);
        Assert.True(mp32.AsSpan().IndexOf("http://a"u8) > 0);
        Assert.Equal("Two", Read(mp32).Tags.Chapters[0].Title);
        Assert.True(links2.AsSpan().IndexOf("CHAPTER002URL=http://a"u8) > 0);
    }

    [Fact]
    public void Numbers_past_every_time_and_place_end_in_the_known_ways()
    {
        byte[] opus = [.. Make("opus")[..^31], .. Page(4, long.MaxValue, 2, [1, 2, 3])];
        byte[] damaged = Tag(4, 0, Frame24("TIT2", [0, 0, 0, 9, 0x78, 0x20, 0, 0, 0, 0], 0x09), Sound(3));

        Assert.Null(Read(opus).Duration);
        Assert.Null(Read(damaged).Tags.Title);
    }

    [Fact]
    public void Sound_in_a_file_of_another_kind_is_not_taken_for_MP3()
    {
        byte[] wave = [.. "RIFF"u8, 0, 0, 0, 0, .. "WAVEfmt "u8, .. Sound(3)];

        Assert.Throws<UnsupportedFormatException>(() => Read(wave));
        Assert.Throws<UnsupportedFormatException>(() => Read(Tag(4, 0, Frame24("TIT2", [3, (byte)'a']), wave)));
    }

    [Fact]
    public void A_tag_of_another_kind_behind_the_sound_plays_no_time()
    {
        byte[] ape = [.. new byte[100_000], .. "APETAGEX"u8, 0xD0, 7, 0, 0, .. Little(100_032), .. new byte[16]];

        TimeSpan? plain = Read(Sound(100)).Duration;

        Assert.Equal(plain, Read([.. Sound(100), .. ape]).Duration);
    }

    [Fact]
    public void A_field_with_a_damaged_name_is_not_shown_and_stays()
    {
        byte[] file = Write(
            Movie(0),
            new AudioTags
            {
                Title = "a",
                Other = new Dictionary<string, IReadOnlyList<string>> { ["catg"] = ["b"] },
            }
        );
        int name = file.AsSpan().IndexOf("catg"u8);
        Assert.True(name > 0);
        file[name + 1] = 0;

        AudioTags tags = Read(file).Tags;
        byte[] copy = Write(file, tags with { Title = "c" });

        Assert.Empty(tags.Other);
        Assert.Equal("c", Read(copy).Tags.Title);
        Assert.True(copy.AsSpan().IndexOf("c\0tg"u8) > 0);
    }

    [Fact]
    public void Tags_in_a_row_go_together()
    {
        byte[] file = Tag(4, 0, Frame24("TIT2", [3, (byte)'a']), Tag(4, 0, Frame24("TIT2", [3, (byte)'b']), Sound(3)));

        byte[] cleared = Write(file, new AudioTags());

        Assert.Equal("a", Read(file).Tags.Title);
        Assert.Equal(Sound(3), cleared);
    }

    [Theory]
    [InlineData(100_000)]
    [InlineData(200_000)]
    public void A_large_tag_behind_another_does_not_hide_the_sound(int size)
    {
        byte[] first = Tag(4, 0, Frame24("TIT2", [3, (byte)'a']), []);
        byte[] second =
        [
            .. "ID3"u8,
            4,
            0,
            0,
            (byte)(size >> 21),
            (byte)(size >> 14 & 127),
            (byte)(size >> 7 & 127),
            (byte)(size & 127),
            .. new byte[size],
        ];
        byte[] file = [.. first, .. second, .. Sound(3)];

        byte[] changed = Write(file, new AudioTags { Title = "b" });

        Assert.Equal(("a", Read(Sound(3)).Duration), (Read(file).Tags.Title, Read(file).Duration));
        Assert.Equal("b", Read(changed).Tags.Title);
        Assert.Equal((byte[])[.. second, .. Sound(3)], changed[^(second.Length + 3 * FrameLength)..]);
    }

    [Fact]
    public void A_second_tag_that_tells_of_more_than_the_file_has_does_not_hide_the_sound()
    {
        byte[] first = Tag(4, 0, Frame24("TIT2", [3, (byte)'a']), []);

        Assert.Equal(Read(Sound(3)).Duration, Read([.. first, .. "ID3"u8, 4, 0, 0, 127, 127, 127, 127, .. Sound(3)]).Duration);
    }

    [Fact]
    public void Sound_that_was_recorded_from_a_running_stream_is_as_long_as_it_plays()
    {
        const long Before = 36_000L * 48_000;
        byte[] packet = [0xF8, 1, 2, 3];
        byte[] file = [.. Make("opus")[..^31], .. Page(0, Before + 960, 2, packet), .. Page(4, Before + 1920, 3, packet)];

        Assert.Equal(TimeSpan.FromMilliseconds(40), Read(file).Duration);
    }

    [Fact]
    public void Tags_in_a_row_do_not_hide_what_the_file_is()
    {
        byte[] tag = Tag(4, 0, Frame24("TIT2", Latin("Before")), []);
        byte[] flac = Flac("TITLE=Inside");

        Assert.Equal("Inside", AudioTagFile.Read(ByteSource.FromMemory((byte[])[.. tag, .. tag, .. flac])).Tags.Title);
        Assert.Throws<UnsupportedFormatException>(() =>
            AudioTagFile.Read(ByteSource.FromMemory((byte[])[.. tag, .. tag, .. "OggS"u8, .. new byte[40]]))
        );
    }

    [Fact]
    public void The_space_of_a_free_field_and_a_first_chapter_without_a_title_stay()
    {
        byte[] file = Write(Make("mp4"), Named("org.example:Key", "a"));
        file.AsSpan(file.AsSpan().IndexOf("org.example"u8) + 3, 1)[0] = (byte)'_';
        AudioTags tags = Read(file).Tags;

        byte[] changed = Write(file, Named("org_example:Key", "b"));
        AudioChapter[] chapters = [new(TimeSpan.Zero, ""), new(TimeSpan.FromSeconds(1), "One")];

        Assert.Equal(["a"], tags.Other["org_example:Key"]);
        Assert.Equal(["b"], Read(changed).Tags.Other["org_example:Key"]);
        Assert.True(changed.AsSpan().IndexOf("com.apple.iTunes"u8) < 0);
        Assert.Equal(chapters, Read(Write(Make("mp4"), new() { Chapters = chapters })).Tags.Chapters);
        Assert.Equal(chapters[1..], Read(Write(Make("mp4"), new() { Chapters = chapters[1..] })).Tags.Chapters);
    }

    private static byte[] Little(uint number) => [(byte)number, (byte)(number >> 8), (byte)(number >> 16), (byte)(number >> 24)];

    private static byte[] Flac(params string[] comments) =>
        Flac(
            (
                4,
                [
                    .. Little(0),
                    .. Little((uint)comments.Length),
                    .. comments.SelectMany(one => (byte[])[.. Little((uint)one.Length), .. Encoding.Latin1.GetBytes(one)]),
                ]
            )
        );

    private static byte[] Flac(params (byte Type, byte[] Data)[] blocks)
    {
        byte[] file = Make("flac");
        file[4] = 0;
        byte[] all =
        [
            .. blocks.SelectMany(
                (one, i) =>
                    (byte[])
                        [
                            (byte)(one.Type | (i == blocks.Length - 1 ? 0x80 : 0)),
                            0,
                            (byte)(one.Data.Length >> 8),
                            (byte)one.Data.Length,
                            .. one.Data,
                        ]
            ),
        ];
        return [.. file[..42], .. all, .. file[42..]];
    }

    private static AudioTags Named(string name, string text) =>
        new() { Other = new Dictionary<string, IReadOnlyList<string>> { [name] = [text] } };

    private static AudioTagInfo Read(byte[] file) => AudioTagFile.Read(ByteSource.FromMemory(file));

    private static byte[] Write(byte[] file, AudioTags tags)
    {
        using var stream = new MemoryStream();
        AudioTagFile.Write(ByteSource.FromMemory(file), tags, stream);
        return stream.ToArray();
    }

    private static byte[] Make(string kind) =>
        kind switch
        {
            "mp3" => Sound(3),
            "mp4" => Movie(1000),
            "flac" =>
            [
                .. "fLaC"u8,
                0x80,
                0,
                0,
                34,
                16,
                0,
                16,
                0,
                0,
                0,
                0,
                0,
                0,
                0,
                0x0A,
                0xC4,
                0x42,
                0xF0,
                0,
                0,
                0xAC,
                0x44,
                .. new byte[16],
                0xFF,
                0xF8,
                1,
                2,
            ],
            _ =>
            [
                .. Page(2, 0, 0, [.. "OpusHead"u8, 1, 1, 0, 0, 0x80, 0xBB, 0, 0, 0, 0, 0]),
                .. Page(0, 0, 1, [.. "OpusTags"u8, 1, 0, 0, 0, (byte)'x', 0, 0, 0, 0]),
                .. Page(4, 48_000, 2, [1, 2, 3]),
            ],
        };

    private static byte[] Sound(int frames)
    {
        var sound = new byte[frames * FrameLength];
        for (int i = 0; i < sound.Length; i += FrameLength)
            ((ReadOnlySpan<byte>)[0xFF, 0xFB, 0x90, 0x00]).CopyTo(sound.AsSpan(i));
        return sound;
    }

    // One track of sound whose only piece is at a place.
    private static byte[] Movie(uint place)
    {
        var header = new byte[100];
        header[14] = 3;
        header[15] = 232;
        header[18] = 7;
        header[19] = 208;
        header[99] = 2;
        var track = new byte[84];
        track[15] = 1;
        return
        [
            .. Box("ftyp", "M4A "u8.ToArray()),
            .. Box(
                "moov",
                Box("mvhd", header),
                Box(
                    "trak",
                    Box("tkhd", track),
                    Box(
                        "mdia",
                        Box("hdlr", new byte[8], "soun"u8.ToArray(), new byte[13]),
                        Box("minf", Box("stbl", Box("stco", [0, 0, 0, 0, 0, 0, 0, 1, .. Big(place)])))
                    )
                )
            ),
            .. Box("mdat", new byte[2000]),
        ];
    }

    private static byte[] Box(string type, params byte[][] parts)
    {
        byte[] content = [.. parts.SelectMany(part => part)];
        return [.. Big((uint)content.Length + 8), .. Encoding.ASCII.GetBytes(type), .. content];
    }

    private static byte[] Big(uint number) => [(byte)(number >> 24), (byte)(number >> 16), (byte)(number >> 8), (byte)number];

    private static byte[] Page(byte flags, long frame, byte number, byte[] packet)
    {
        byte[] page =
        [
            .. "OggS"u8,
            0,
            flags,
            .. new byte[8],
            9,
            0,
            0,
            0,
            number,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            1,
            (byte)packet.Length,
            .. packet,
        ];
        BinaryPrimitives.WriteInt64LittleEndian(page.AsSpan(6), frame);
        uint sum = 0;
        foreach (byte one in page)
        {
            sum ^= (uint)one << 24;
            for (int bit = 0; bit < 8; bit++)
                sum = (sum << 1) ^ ((sum >> 31) * 0x04C11DB7);
        }

        BinaryPrimitives.WriteUInt32LittleEndian(page.AsSpan(22), sum);
        return page;
    }

    private static byte[] Latin(string text) => [0, .. Encoding.Latin1.GetBytes(text)];

    private static byte[] Tag(byte version, byte flags, byte[] frames, byte[]? sound = null)
    {
        int size = frames.Length + 20;
        return
        [
            .. "ID3"u8,
            version,
            0,
            flags,
            0,
            0,
            (byte)(size >> 7),
            (byte)(size & 127),
            .. frames,
            .. new byte[20],
            .. sound ?? [],
        ];
    }

    private static byte[] Frame22(string id, byte[] data) => [.. Encoding.ASCII.GetBytes(id), 0, 0, (byte)data.Length, .. data];

    private static byte[] Frame23(string id, byte[] data) =>
        [.. Encoding.ASCII.GetBytes(id), .. Big((uint)data.Length), 0, 0, .. data];

    private static byte[] Frame24(string id, byte[] data, byte flags = 0) =>
        [.. Encoding.ASCII.GetBytes(id), 0, 0, (byte)(data.Length >> 7), (byte)(data.Length & 127), 0, flags, .. data];

    private static byte[] Pack(byte[] data)
    {
        using var stream = new MemoryStream();
        using (var packer = new ZLibStream(stream, CompressionLevel.SmallestSize))
            packer.Write(data);
        return stream.ToArray();
    }
}
