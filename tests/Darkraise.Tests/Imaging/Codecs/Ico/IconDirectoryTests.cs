using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Ico;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;
using PixelFormat = Darkraise.Imaging.Pixels.PixelFormat;

namespace Darkraise.Imaging.Tests.Codecs.Ico;

// The directory walk of icon and cursor files: sniffing, the entries in file order, the frames best first, the
// entries the recovery rule drops, and the limits. List I is the record in tools/conformance/simple_lists.json.
public sealed class IconDirectoryTests
{
    private const string Truncated = "ico.truncated";
    private const string CorruptEntry = "ico.corrupt-entry";

    private static readonly IcoCodec Ico = new();
    private static readonly CurCodec Cur = new();

    private static IconDirectory Read(byte[] file, DecodeLimits? limits = null)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        return IconDirectory.Read(source, limits ?? DecodeLimits.Default, default);
    }

    private static ImageInfo Identify(IImageCodec codec, byte[] file, DecodeLimits? limits = null)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        return codec.Identify(source, limits ?? DecodeLimits.Default, default);
    }

    private static byte[] SniffHeader(string kind)
    {
        // One 16x16 entry of 32 bits whose 100 bytes start right after the directory.
        byte[] icon = [0, 0, 1, 0, 1, 0, 16, 16, 0, 0, 1, 0, 32, 0, 100, 0, 0, 0, 22, 0, 0, 0];
        switch (kind)
        {
            case "icon":
                break;
            case "cursor":
                icon[2] = 2;
                break;
            case "reserved-word":
                icon[0] = 1;
                break;
            case "type-3":
                icon[2] = 3;
                break;
            case "no-images":
                icon[4] = 0;
                break;
            case "entry-reserved":
                icon[9] = 1;
                break;
            case "offset-21":
                icon[18] = 21;
                break;
            case "two-images-offset-37":
                icon[4] = 2;
                icon[18] = 37;
                break;
            case "short":
                return icon[..21];
            case "tga":
                // A 4x3 true-colour TGA of 24 bits: no image id, no colour map, type 2.
                return [0, 0, 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 4, 0, 3, 0, 24, 0];
            case "tga-with-pixels":
                return [0, 0, 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 4, 0, 3, 0, 24, 0, 9, 9, 9, 9];
            default:
                throw new ArgumentOutOfRangeException(nameof(kind));
        }
        return icon;
    }

    [Theory]
    [InlineData("icon", true, false)]
    [InlineData("cursor", false, true)]
    [InlineData("reserved-word", false, false)]
    [InlineData("type-3", false, false)]
    [InlineData("no-images", false, false)]
    [InlineData("entry-reserved", false, false)]
    [InlineData("offset-21", false, false)]
    [InlineData("two-images-offset-37", false, false)]
    [InlineData("short", false, false)]
    [InlineData("tga", false, false)]
    [InlineData("tga-with-pixels", false, false)]
    public void Sniff_needs_22_bytes_of_a_plausible_directory(string kind, bool icon, bool cursor)
    {
        byte[] header = SniffHeader(kind);

        Assert.Equal(22, Ico.SniffLength);
        Assert.Equal(22, Cur.SniffLength);
        Assert.Equal(icon, Ico.Sniff(header));
        Assert.Equal(cursor, Cur.Sniff(header));
    }

    [Fact]
    public void Entries_are_listed_in_file_order_with_best_first_frames()
    {
        byte[] file = IcoFiles.Icon(
            IcoFiles.Bitmap(16, 16, 32),
            IcoFiles.Bitmap(32, 32, 8),
            IcoFiles.Bitmap(32, 32, 32),
            IcoFiles.Png(256, 256)
        );

        IconDirectory directory = Read(file);
        ImageInfo info = Identify(Ico, file);

        Assert.False(directory.IsCursor);
        Assert.Equal(
            [
                new IconEntry(16, 16, 32, false, default, 3),
                new IconEntry(32, 32, 8, false, default, 2),
                new IconEntry(32, 32, 32, false, default, 1),
                new IconEntry(256, 256, 32, true, default, 0),
            ],
            directory.Entries
        );
        Assert.Equal(
            ("ico", 256, 256, PixelFormat.Bgra8, 8),
            (info.FormatId, info.Width, info.Height, info.PixelFormat, info.BitsPerSample)
        );
        Assert.Equal(4, info.FrameCount);
        Assert.Null(info.Animation);
        Assert.Empty(info.Warnings);
    }

    [Fact]
    public void Equal_entries_keep_directory_order()
    {
        byte[] file = IcoFiles.Icon(
            IcoFiles.Bitmap(8, 8, 4),
            IcoFiles.Bitmap(16, 16, 8),
            IcoFiles.Bitmap(16, 16, 8),
            IcoFiles.Bitmap(4, 64, 8)
        );

        IconDirectory directory = Read(file);
        ImageInfo info = Identify(Ico, file);

        // 256 pixels at 8 bits three times, in directory order, then the 64 pixels.
        Assert.Equal([3, 0, 1, 2], directory.Entries.Select(entry => entry.Frame));
        Assert.Equal((16, 16, 8), (info.Width, info.Height, info.BitsPerSample));
    }

    [Theory]
    [InlineData("bitmap-16x16-over-24x48", 24, 24)]
    [InlineData("bitmap-0x0-over-256x512", 256, 256)]
    [InlineData("png-16x16-over-20x20", 20, 20)]
    public void Sizes_come_from_the_payload(string kind, int width, int height)
    {
        IcoFiles.Image image = kind switch
        {
            "bitmap-16x16-over-24x48" => IcoFiles.Bitmap(24, 24, 32).Listed(16, 16),
            "bitmap-0x0-over-256x512" => IcoFiles.Bitmap(256, 256, 1),
            _ => IcoFiles.Png(20, 20).Listed(16, 16),
        };
        byte[] file = IcoFiles.Icon(image);

        IconEntry entry = Assert.Single(Read(file).Entries);
        ImageInfo info = Identify(Ico, file);

        Assert.Equal(kind == "bitmap-0x0-over-256x512" ? 0 : 16, file[IcoFiles.HeaderBytes]);
        Assert.Equal((width, height, 0), (entry.Width, entry.Height, entry.Frame));
        Assert.Equal((width, height), (info.Width, info.Height));
        Assert.Empty(info.Warnings);
    }

    [Fact]
    public void Cursor_entries_report_their_hotspots()
    {
        byte[] file = IcoFiles.Cursor(IcoFiles.Bitmap(32, 32, 24).At(3, 4), IcoFiles.Bitmap(32, 32, 24).At(40, 50));

        IconDirectory directory = Read(file);
        ImageInfo info = Identify(Cur, file);

        Assert.True(directory.IsCursor);
        Assert.Equal(
            [new IconEntry(32, 32, 24, false, new PointI(3, 4), 0), new IconEntry(32, 32, 24, false, new PointI(40, 50), 1)],
            directory.Entries
        );
        Assert.Equal(("cur", 32, 32, 2, 8), (info.FormatId, info.Width, info.Height, info.FrameCount, info.BitsPerSample));
    }

    [Fact]
    public void Png_entries_report_their_stored_depth()
    {
        // 16-bit gray with alpha is 32 bits per pixel; a 2-bit palette is 2.
        byte[] file = IcoFiles.Icon(
            new IcoFiles.Image(IcoFiles.PngHead(10, 10, bitDepth: 16, colourType: 4), 10, 10, 1, 0),
            new IcoFiles.Image(IcoFiles.PngHead(10, 10, bitDepth: 2, colourType: 3), 10, 10, 1, 0)
        );

        IconDirectory directory = Read(file);

        Assert.Equal([(32, 0), (2, 1)], directory.Entries.Select(entry => (entry.BitsPerPixel, entry.Frame)));
        Assert.Equal(16, Identify(Ico, file).BitsPerSample);
    }

    public static TheoryData<string, string> DroppedEntries =>
        new()
        {
            { "header-outside", Truncated },
            { "nothing-held", Truncated },
            { "header-cut", Truncated },
            { "palette-cut", Truncated },
            { "png-cut", Truncated },
            { "png-signature-cut", Truncated },
            { "junk", CorruptEntry },
            { "png-short-ihdr", CorruptEntry },
            { "png-no-ihdr", CorruptEntry },
            { "png-zero-size", CorruptEntry },
            { "png-colour-type-5", CorruptEntry },
            { "bitmap-two-planes", CorruptEntry },
            { "bitmap-rle", CorruptEntry },
            { "bitmap-3-bits", CorruptEntry },
            { "bitmap-zero-width", CorruptEntry },
            { "bitmap-no-rows", CorruptEntry },
            { "bitmap-top-down", CorruptEntry },
        };

    private static IcoFiles.Image Dropped(string kind)
    {
        byte[] bitmap = IcoFiles.BitmapPayload(4, 4, 8);
        byte[] png = IcoFiles.Png(4, 4).Payload;
        byte[] noIhdr = IcoFiles.PngHead(4, 4);
        noIhdr[12] = (byte)'i';
        IcoFiles.Image image = kind switch
        {
            "header-outside" => new(bitmap, 4, 4, 1, 8) { Offset = 100_000 },
            "nothing-held" => new([], 4, 4, 1, 8) { Length = 300 },
            "header-cut" => new IcoFiles.Image(bitmap, 4, 4, 1, 8).CutTo(20),
            // The header and 25 of the 256 palette entries.
            "palette-cut" => new IcoFiles.Image(bitmap, 4, 4, 1, 8).CutTo(140),
            "png-cut" => new IcoFiles.Image(png, 4, 4, 1, 8).CutTo(png.Length - 30),
            "png-signature-cut" => new IcoFiles.Image(png, 4, 4, 1, 8).CutTo(5),
            "junk" => new([.. Enumerable.Range(1, 96).Select(value => (byte)value)], 4, 4, 1, 8),
            "png-short-ihdr" => new(png[..20], 4, 4, 1, 8),
            "png-no-ihdr" => new(noIhdr, 4, 4, 1, 8),
            "png-zero-size" => new(IcoFiles.PngHead(0, 4), 4, 4, 1, 8),
            "png-colour-type-5" => new(IcoFiles.PngHead(4, 4, colourType: 5), 4, 4, 1, 8),
            "bitmap-two-planes" => new([.. IcoFiles.BitmapHeader(4, 8, 24, planes: 2), .. new byte[64]], 4, 4, 1, 8),
            "bitmap-rle" => new([.. IcoFiles.BitmapHeader(4, 8, 8, compression: 1), .. new byte[1100]], 4, 4, 1, 8),
            "bitmap-3-bits" => new([.. IcoFiles.BitmapHeader(4, 8, 3), .. new byte[64]], 4, 4, 1, 8),
            "bitmap-zero-width" => new([.. IcoFiles.BitmapHeader(0, 8, 24), .. new byte[64]], 4, 4, 1, 8),
            "bitmap-no-rows" => new([.. IcoFiles.BitmapHeader(4, 1, 24), .. new byte[64]], 4, 4, 1, 8),
            "bitmap-top-down" => new([.. IcoFiles.BitmapHeader(4, -8, 24), .. new byte[64]], 4, 4, 1, 8),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
        return image;
    }

    [Theory]
    [MemberData(nameof(DroppedEntries))]
    public void Entries_are_dropped_by_the_recovery_rule(string kind, string code)
    {
        // The dropped entry comes last, so a cut payload ends the file.
        byte[] file = IcoFiles.Icon(IcoFiles.Bitmap(8, 8, 8), Dropped(kind));

        IconDirectory directory = Read(file);
        ImageInfo info = Identify(Ico, file);

        Assert.Equal((8, 8, 0), (directory.Entries[0].Width, directory.Entries[0].Height, directory.Entries[0].Frame));
        Assert.Equal((4, 4, -1), (directory.Entries[1].Width, directory.Entries[1].Height, directory.Entries[1].Frame));
        DecodeWarning warning = Assert.Single(info.Warnings);
        Assert.Equal(code, warning.Code);
        Assert.Contains("entry 1", warning.Message, StringComparison.Ordinal);
        Assert.Contains("at byte ", warning.Message, StringComparison.Ordinal);
        Assert.Equal((8, 8, 1), (info.Width, info.Height, info.FrameCount));
    }

    [Fact]
    public void A_dropped_entry_names_where_its_bytes_stop()
    {
        byte[] bitmap = IcoFiles.BitmapPayload(4, 4, 8);
        byte[] file = IcoFiles.Icon(IcoFiles.Bitmap(8, 8, 8), new IcoFiles.Image(bitmap, 4, 4, 1, 8).CutTo(140));
        byte[] outside = IcoFiles.Icon(IcoFiles.Bitmap(8, 8, 8), new IcoFiles.Image(bitmap, 4, 4, 1, 8) { Offset = 100_000 });
        byte[] junk = IcoFiles.Icon(IcoFiles.Bitmap(8, 8, 8), new IcoFiles.Image(new byte[96], 4, 4, 1, 8));

        Assert.EndsWith($"at byte {file.Length}", Assert.Single(Identify(Ico, file).Warnings).Message, StringComparison.Ordinal);
        Assert.EndsWith(
            $"at byte {outside.Length}",
            Assert.Single(Identify(Ico, outside).Warnings).Message,
            StringComparison.Ordinal
        );
        Assert.EndsWith(
            $"at byte {junk.Length - 96}",
            Assert.Single(Identify(Ico, junk).Warnings).Message,
            StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData("no-usable-entry")]
    [InlineData("only-a-cut-png")]
    [InlineData("cut-directory")]
    [InlineData("cut-header")]
    [InlineData("type-3")]
    [InlineData("reserved-word")]
    [InlineData("no-images")]
    public void An_icon_with_no_entry_left_or_a_cut_directory_is_refused(string kind)
    {
        byte[] good = IcoFiles.Icon(IcoFiles.Bitmap(8, 8, 8));
        byte[] png = IcoFiles.Png(8, 8).Payload;
        byte[] file = kind switch
        {
            "no-usable-entry" => IcoFiles.Icon(Dropped("junk"), Dropped("header-cut")),
            "only-a-cut-png" => IcoFiles.Icon(new IcoFiles.Image(png, 8, 8, 1, 32).CutTo(png.Length - 30)),
            // The header declares two images; the file holds one entry and half of the next.
            "cut-directory" => IcoFiles.Build(cursor: false, count: 2, IcoFiles.Bitmap(8, 8, 8))[..30],
            "cut-header" => good[..4],
            "type-3" => [0, 0, 3, .. good[3..]],
            "reserved-word" => [1, .. good[1..]],
            _ => IcoFiles.Build(cursor: false, count: 0),
        };

        Assert.Throws<MalformedFileException>(() => Read(file));
        Assert.Throws<MalformedFileException>(() => Identify(Ico, file));
    }

    [Theory]
    [InlineData("two-of-four-rows", true)]
    [InlineData("no-mask", true)]
    [InlineData("three-of-four-mask-rows", true)]
    [InlineData("last-mask-row-without-padding", false)]
    [InlineData("whole", false)]
    [InlineData("trailing-bytes", false)]
    public void A_bitmap_entry_cut_in_its_rows_is_kept_with_a_warning(string kind, bool warns)
    {
        // 40 header bytes, four colour rows of 12 bytes and four mask rows of 4 bytes, one of them mask bits.
        byte[] whole = IcoFiles.BitmapPayload(4, 4, 24);
        int held = kind switch
        {
            "two-of-four-rows" => 40 + 24,
            "no-mask" => 40 + 48,
            "three-of-four-mask-rows" => 40 + 48 + 12,
            "last-mask-row-without-padding" => 40 + 48 + 13,
            _ => whole.Length,
        };
        byte[] payload = kind == "trailing-bytes" ? [.. whole, 1, 2, 3] : whole[..held];
        byte[] file = IcoFiles.Icon(new IcoFiles.Image(payload, 4, 4, 1, 24) { Length = (uint)whole.Length + 3 });

        IconEntry entry = Assert.Single(Read(file).Entries);
        ImageInfo info = Identify(Ico, file);

        Assert.Equal(104, whole.Length);
        Assert.Equal((4, 4, 24, 0), (entry.Width, entry.Height, entry.BitsPerPixel, entry.Frame));
        Assert.Equal(1, info.FrameCount);
        if (!warns)
        {
            Assert.Empty(info.Warnings);
            return;
        }
        DecodeWarning warning = Assert.Single(info.Warnings);
        Assert.Equal(Truncated, warning.Code);
        Assert.Contains("entry 0", warning.Message, StringComparison.Ordinal);
        Assert.EndsWith($"at byte {file.Length}", warning.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_declared_length_ends_an_entry_before_the_file_does()
    {
        // The first entry declares its header and two of its four colour rows; the bytes after them are the next
        // entry's and are never read as its own.
        byte[] first = IcoFiles.BitmapPayload(4, 4, 24);
        byte[] file = IcoFiles.Icon(new IcoFiles.Image(first, 4, 4, 1, 24) { Length = 64 }, IcoFiles.Bitmap(2, 2, 32));

        DecodeWarning warning = Assert.Single(Identify(Ico, file).Warnings);

        Assert.Equal(Truncated, warning.Code);
        Assert.EndsWith($"entry 0 ends inside its pixel data at byte {6 + 32 + 64}", warning.Message, StringComparison.Ordinal);
        Assert.Equal([0, 1], Read(file).Entries.Select(entry => entry.Frame));
    }

    [Fact]
    public void Overlapping_entries_are_capped_by_the_file_length()
    {
        const int Count = 1000;
        const int PayloadAt = IcoFiles.HeaderBytes + (IcoFiles.EntryBytes * Count);
        byte[] payload = [.. IcoFiles.PngHead(1, 1), .. new byte[67]];
        var shared = new IcoFiles.Image(payload, 1, 1, 1, 32) { Offset = PayloadAt };
        byte[] file = [.. IcoFiles.Icon([.. Enumerable.Repeat(shared, Count)]), .. payload];
        using var source = new RecordingByteSource(ByteSource.FromMemory(file));

        using var identified = new RecordingByteSource(ByteSource.FromMemory(file));

        IconDirectory directory = IconDirectory.Read(source, DecodeLimits.Default, default);
        ImageInfo info = Ico.Identify(identified, DecodeLimits.Default, default);

        // 161 lengths of 100 bytes fit in the file's 16,106; the 162nd would pass it.
        Assert.Equal(16_106, file.Length);
        Assert.Equal(Enumerable.Range(0, 161), directory.Entries.Take(161).Select(entry => entry.Frame));
        Assert.All(directory.Entries.Skip(161), entry => Assert.Equal(-1, entry.Frame));
        Assert.Equal(161, info.FrameCount);
        Assert.Equal(839, info.Warnings.Count);
        Assert.All(info.Warnings, warning => Assert.Equal(CorruptEntry, warning.Code));
        Assert.Contains("entry 161", info.Warnings[0].Message, StringComparison.Ordinal);
        // Every entry points at the one payload, so the bound per entry is one on the reads and one on their sum.
        foreach (var reads in new[] { source.Reads, identified.Reads })
        {
            var inside = reads.Where(read => read.Offset >= PayloadAt).ToList();
            Assert.NotEmpty(inside);
            Assert.All(inside, read => Assert.True(read.Count <= 33, $"a read of {read.Count} bytes at {read.Offset}"));
            Assert.True(inside.Sum(read => (long)read.Count) <= 33L * Count, "more than 33 bytes an entry were read");
        }
    }

    [Fact]
    public void Limits_are_checked_before_allocation()
    {
        byte[] crowded = IcoFiles.Build(cursor: false, count: 60_000, IcoFiles.Bitmap(8, 8, 8));
        byte[] huge = IcoFiles.Icon(new IcoFiles.Image(IcoFiles.BitmapHeader(70_000, 140_000, 32), 0, 0, 1, 32));
        var limits = new DecodeLimits { MaxFrames = 16 };
        var requests = new List<long>();

        AllocationHook.Requested = requests.Add;
        try
        {
            Assert.Throws<ImageLimitExceededException>(() => Identify(Ico, crowded, limits));
            Assert.Throws<ImageLimitExceededException>(() => Read(crowded, limits));
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        Assert.All(requests, bytes => Assert.True(bytes <= 1024, $"a request of {bytes} bytes"));
        // The hook does see the walk of a file that is read: its directory buffer and its entry list.
        AllocationHook.Requested = requests.Add;
        try
        {
            Identify(Ico, IcoFiles.Icon(IcoFiles.Bitmap(8, 8, 8)));
        }
        finally
        {
            AllocationHook.Requested = null;
        }
        Assert.Contains(16L, requests);
        Assert.Throws<ImageLimitExceededException>(() => Identify(Ico, huge));
        Assert.Throws<ImageLimitExceededException>(() => Read(huge));
        Assert.Equal(16, Identify(Ico, IcoFiles.Icon([.. Enumerable.Repeat(IcoFiles.Bitmap(2, 2, 32), 16)]), limits).FrameCount);
        Assert.Throws<ImageLimitExceededException>(() =>
            Identify(Ico, IcoFiles.Icon([.. Enumerable.Repeat(IcoFiles.Bitmap(2, 2, 32), 17)]), limits)
        );
    }

    [Fact]
    public void A_dropped_entry_is_not_held_to_the_size_limits()
    {
        // The second entry's header declares a size past the limits, but its palette is cut, so it is dropped.
        byte[] wide = [.. IcoFiles.BitmapHeader(70_000, 140_000, 8), .. new byte[16]];
        byte[] file = IcoFiles.Icon(IcoFiles.Bitmap(8, 8, 8), new IcoFiles.Image(wide, 0, 0, 1, 8));

        ImageInfo info = Identify(Ico, file);

        Assert.Equal(Truncated, Assert.Single(info.Warnings).Code);
        Assert.Equal((256, 256, -1), (Read(file).Entries[1].Width, Read(file).Entries[1].Height, Read(file).Entries[1].Frame));
    }

    [Fact]
    public void Each_codec_refuses_the_other_type()
    {
        byte[] icon = IcoFiles.Icon(IcoFiles.Bitmap(8, 8, 8));
        byte[] cursor = IcoFiles.Cursor(IcoFiles.Bitmap(8, 8, 8));
        // A cursor whose only entry passes the size limits: the type is refused first.
        byte[] huge = IcoFiles.Cursor(new IcoFiles.Image(IcoFiles.BitmapHeader(70_000, 140_000, 32), 0, 0, 0, 0));

        Assert.Throws<MalformedFileException>(() => Identify(Ico, cursor));
        Assert.Throws<MalformedFileException>(() => Identify(Cur, icon));
        Assert.Throws<MalformedFileException>(() => Identify(Ico, huge));
        Assert.Equal("ico", Identify(Ico, icon).FormatId);
        Assert.Equal("cur", Identify(Cur, cursor).FormatId);
    }

    [Fact]
    public void The_walk_checks_cancellation_per_entry()
    {
        byte[] file = IcoFiles.Icon(IcoFiles.Bitmap(8, 8, 8), IcoFiles.Bitmap(4, 4, 8), IcoFiles.Bitmap(2, 2, 8));
        var seen = new List<long>();
        using var cts = new CancellationTokenSource();
        using IByteSource source = ByteSource.FromMemory(file);

        CodecCheckpoints.Hook = (checkpoint, position) =>
        {
            if (checkpoint != CodecCheckpoints.IcoEntry)
                return;
            seen.Add(position);
            cts.Cancel();
        };
        try
        {
            Assert.Throws<OperationCanceledException>(() => Ico.Identify(source, DecodeLimits.Default, cts.Token));
        }
        finally
        {
            CodecCheckpoints.Hook = null;
        }

        Assert.Equal([0], seen);
    }

    [Fact]
    public void The_walk_reports_one_checkpoint_per_entry()
    {
        byte[] file = IcoFiles.Icon(IcoFiles.Bitmap(8, 8, 8), IcoFiles.Bitmap(4, 4, 8), IcoFiles.Bitmap(2, 2, 8));
        var seen = new List<long>();

        CodecCheckpoints.Hook = (checkpoint, position) =>
        {
            if (checkpoint == CodecCheckpoints.IcoEntry)
                seen.Add(position);
        };
        try
        {
            Identify(Ico, file);
        }
        finally
        {
            CodecCheckpoints.Hook = null;
        }

        Assert.Equal([0, 1, 2], seen);
    }

    [Fact]
    public void The_codecs_describe_their_formats()
    {
        Assert.Equal("ico", Ico.Format.Id);
        Assert.Equal([".ico"], Ico.Format.Extensions);
        Assert.Equal(["image/vnd.microsoft.icon", "image/x-icon"], Ico.Format.MimeTypes);
        Assert.Equal("cur", Cur.Format.Id);
        Assert.Equal([".cur"], Cur.Format.Extensions);
        Assert.Equal(["image/x-win-bitmap"], Cur.Format.MimeTypes);
    }
}
