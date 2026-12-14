using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.WebP;
using Darkraise.Imaging.Metadata;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using Xunit;
using static Darkraise.Imaging.Tests.Metadata.MetadataWriterTests;

namespace Darkraise.Imaging.Tests.Metadata;

// The PNG, WebP and GIF rewrites (spec §4): new chunks or extensions where the container wants them, the image data
// copied byte for byte.
public sealed class SegmentRewriteTests
{
    private const string Dc = "http://purl.org/dc/elements/1.1/";

    [Fact]
    public void Png_places_chunks()
    {
        byte[] exif = Read(CaseBytes("png-full")).ToBlocks().Exif!;
        byte[] source = PalettePng(("sRGB", [0]), ("tEXt", RawProfile("exif", exif)), ("tEXt", "Comment\0kept"u8.ToArray()));
        byte[] profile = OtherProfile();
        var edit = new MetadataEdit()
            .SetExifEntry(ExifIfdKind.Ifd0, ExifTags.Artist, 2, 7, "Artist\0"u8.ToArray())
            .SetXmpProperty(Dc, "description", XmpProperty.LangAlt("A description"))
            .SetIccProfile(profile);

        (byte[] output, MetadataWriteResult result) = Rewrite(source, edit);

        Assert.Equal(MetadataKinds.Exif | MetadataKinds.Xmp | MetadataKinds.Icc, result.BlocksWritten);
        var chunks = PngChunks(output);
        var types = chunks.Select(c => c.Type).ToList();
        Assert.Equal("IHDR", types[0]);
        Assert.True(types.IndexOf("iCCP") < types.IndexOf("PLTE"), string.Join(",", types));
        Assert.True(types.IndexOf("eXIf") < types.IndexOf("IDAT"), string.Join(",", types));
        Assert.True(types.IndexOf("iTXt") < types.IndexOf("IDAT"), string.Join(",", types));
        Assert.DoesNotContain("sRGB", types);
        Assert.Equal(["Comment\0kept"], chunks.Where(c => c.Type == "tEXt").Select(c => Encoding.Latin1.GetString(c.Data)));
        Assert.All(chunks, c => Assert.Equal(c.Crc, Crc32.Compute(Encoding.ASCII.GetBytes(c.Type), c.Data)));
        Assert.Equal(PngChunks(source).Single(c => c.Type == "IDAT").Data, chunks.Single(c => c.Type == "IDAT").Data);
        AssertSamePixels(source, output);
        MetadataSet set = Read(output);
        Assert.Empty(set.Warnings);
        Assert.True(set.Exif!.Ifd0.Find(ExifTags.Artist)!.TryGetAscii(out string artist));
        Assert.Equal("Artist", artist);
        Assert.Equal(
            Read(source).Exif!.Ifd0.Find(ExifTags.Make)!.Value.ToArray(),
            set.Exif.Ifd0.Find(ExifTags.Make)!.Value.ToArray()
        );
        Assert.Equal("A description", Assert.Single(set.Xmp!.Get(Dc, "description")!.Items).Value);
        Assert.Equal(profile, set.Icc!.Bytes.ToArray());
    }

    [Fact]
    public void Png_untouched_chunks_copied()
    {
        byte[] source = CaseBytes("png-full");

        (byte[] output, _) = Rewrite(source, new MetadataEdit().SetXmpProperty(Dc, "title", XmpProperty.LangAlt("A title")));

        var before = PngChunks(source);
        var after = PngChunks(output);
        Assert.Equal(before.Select(c => c.Type), after.Select(c => c.Type));
        foreach (string type in new[] { "IHDR", "iCCP", "eXIf", "IDAT", "IEND" })
        {
            Assert.Equal(before.Single(c => c.Type == type).Data, after.Single(c => c.Type == type).Data);
        }

        Assert.Equal("A title", Assert.Single(Read(output).Xmp!.Get(Dc, "title")!.Items).Value);
    }

    [Fact]
    public void Png_remove_drops_raw_profiles()
    {
        byte[] exif = Read(CaseBytes("png-full")).ToBlocks().Exif!;
        byte[] source = PalettePng(("tEXt", RawProfile("exif", exif)), ("zTXt", Compressed("Raw profile type iptc", "x")));

        (byte[] output, MetadataWriteResult result) = Rewrite(source, new MetadataEdit().Remove(MetadataKinds.Exif));

        Assert.Equal(MetadataKinds.None, result.BlocksWritten);
        Assert.Equal(["IHDR", "zTXt", "PLTE", "IDAT", "IEND"], PngChunks(output).Select(c => c.Type));
        Assert.Null(Read(output).Exif);
    }

    [Theory]
    [InlineData(MetadataKinds.Iptc)]
    [InlineData(MetadataKinds.Exif | MetadataKinds.Xmp | MetadataKinds.Iptc | MetadataKinds.Icc)]
    public void Png_remove_iptc_drops_a_raw_iptc_profile(MetadataKinds kinds)
    {
        byte[] iim = [0x1C, 0x02, 0x78, 0x00, 0x05, .. "Paris"u8];
        byte[] source = PalettePng(("tEXt", RawProfile("iptc", iim)));
        Assert.NotNull(Read(source).Iptc);

        (byte[] output, _) = Rewrite(source, new MetadataEdit().Remove(kinds));

        Assert.Equal(["IHDR", "PLTE", "IDAT", "IEND"], PngChunks(output).Select(c => c.Type));
        Assert.Null(Read(output).Iptc);
    }

    // A zlib header with the preset-dictionary flag (78 7D) makes zlib raise ZLibException, not InvalidDataException;
    // the raw profile is still only a damaged EXIF block (a metadata-read fuzz finding).
    [Fact]
    public void Png_raw_profile_needing_a_zlib_dictionary_is_a_damaged_block()
    {
        byte[] ztxt = [.. "Raw profile type exif\0\0"u8, 0x78, 0x7D, 0, 0, 0, 1, 0x4B, 0x04, 0x00];
        byte[] source = PalettePng(("zTXt", ztxt));

        MetadataSet set = Read(source);

        Assert.Null(set.Exif);
        MetadataWarning warning = Assert.Single(set.Warnings);
        Assert.Equal(MetadataWarningKind.Exif, warning.Kind);
        Assert.Equal(nameof(MalformedFileException), warning.ExceptionType);
    }

    [Fact]
    public void Png_cicp_refuses_icc()
    {
        using IByteSource source = ByteSource.FromMemory(CaseBytes("png-cicp"));
        using var output = new MemoryStream();

        Assert.Throws<NotSupportedException>(() =>
            MetadataWriter.Rewrite(
                source,
                output,
                new MetadataEdit().SetIccProfile(OtherProfile()),
                cancellationToken: TestContext.Current.CancellationToken
            )
        );

        Assert.Equal(0, output.Length);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WebP_simple_gains_vp8x(bool lossless)
    {
        byte[] source = SimpleWebP(lossless);
        Assert.Equal(lossless ? "VP8L" : "VP8 ", Assert.Single(RiffChunks(source)).Type);
        var edit = new MetadataEdit().SetExifEntry(ExifIfdKind.Ifd0, ExifTags.Artist, 2, 7, "Artist\0"u8.ToArray());

        (byte[] output, MetadataWriteResult result) = Rewrite(source, edit);

        Assert.Equal(MetadataKinds.Exif, result.BlocksWritten);
        var chunks = RiffChunks(output);
        Assert.Equal(["VP8X", lossless ? "VP8L" : "VP8 ", "EXIF"], chunks.Select(c => c.Type));
        byte[] vp8x = chunks[0].Data;
        Assert.Equal(lossless ? 0x18 : 0x08, vp8x[0]);
        Assert.Equal(Width - 1, vp8x[4] | (vp8x[5] << 8) | (vp8x[6] << 16));
        Assert.Equal(Height - 1, vp8x[7] | (vp8x[8] << 8) | (vp8x[9] << 16));
        Assert.Equal(RiffChunks(source)[0].Data, chunks[1].Data);
        Assert.Equal(output.Length - 8, (int)BinaryPrimitives.ReadUInt32LittleEndian(output.AsSpan(4)));
        AssertSamePixels(source, output);
        Assert.True(Read(output).Exif!.Ifd0.Find(ExifTags.Artist)!.TryGetAscii(out string artist));
        Assert.Equal("Artist", artist);
    }

    [Fact]
    public void WebP_bytes_after_the_riff_data_are_dropped_with_a_warning()
    {
        byte[] riff = CaseBytes("webp-full");
        byte[] source = [.. riff, 1, 2, 3, 4];

        (byte[] output, MetadataWriteResult result) = Rewrite(source, new MetadataEdit().Remove(MetadataKinds.Exif));

        Assert.Equal(output.Length - 8, (int)BinaryPrimitives.ReadUInt32LittleEndian(output.AsSpan(4)));
        var warning = Assert.Single(result.Warnings, w => w.Kind == MetadataWarningKind.Container);
        Assert.Equal(riff.Length, warning.Offset);
    }

    [Fact]
    public void WebP_extended_orders_chunks()
    {
        byte[] source = CaseBytes("webp-full");
        var edit = new MetadataEdit()
            .SetIccProfile(OtherProfile())
            .SetXmpProperty(Dc, "title", XmpProperty.LangAlt("A title"))
            .Remove(MetadataKinds.Exif);

        (byte[] output, _) = Rewrite(source, edit);

        var chunks = RiffChunks(output);
        Assert.Equal(["VP8X", "ICCP", "VP8L", "XMP "], chunks.Select(c => c.Type));
        Assert.Equal(RiffChunks(source)[0].Data[0] & ~0x08, chunks[0].Data[0]);
        Assert.Equal(RiffChunks(source)[0].Data.AsSpan(1).ToArray(), chunks[0].Data.AsSpan(1).ToArray());
        Assert.All(chunks.Where(c => c.Data.Length % 2 == 1), c => Assert.Equal(0, output[c.End]));
        Assert.Equal(output.Length - 8, (int)BinaryPrimitives.ReadUInt32LittleEndian(output.AsSpan(4)));
        AssertSamePixels(source, output);
        MetadataSet set = Read(output);
        Assert.Null(set.Exif);
        Assert.Equal(OtherProfile(), set.Icc!.Bytes.ToArray());
        Assert.Equal("A title", Assert.Single(set.Xmp!.Get(Dc, "title")!.Items).Value);
    }

    [Fact]
    public void Gif_extensions()
    {
        byte[] source = CaseBytes("gif-xmp");
        (byte[] bare, _) = Rewrite(source, new MetadataEdit().Remove(MetadataKinds.Xmp | MetadataKinds.Icc));
        Assert.DoesNotContain(GifBlocks(bare), b => b.Label == 0xFF);
        var edit = new MetadataEdit().SetXmpProperty(Dc, "title", XmpProperty.LangAlt("A title")).SetIccProfile(OtherProfile());

        foreach (byte[] file in new[] { source, bare })
        {
            (byte[] output, MetadataWriteResult result) = Rewrite(file, edit);

            Assert.Equal(MetadataKinds.Xmp | MetadataKinds.Icc, result.BlocksWritten);
            var blocks = GifBlocks(output);
            int image = blocks.FindIndex(b => b.Introducer == 0x2C);
            var applications = blocks.Where(b => b.Label == 0xFF).Select(b => b.Id).ToList();
            Assert.Equal(2, applications.Count);
            Assert.Contains("XMP DataXMP", applications);
            Assert.Contains("ICCRGBG1012", applications);
            Assert.All(blocks.Where(b => b.Label == 0xFF), b => Assert.True(blocks.IndexOf(b) < image));
            Assert.Equal(GifHeaderEnd(source), blocks[0].Offset);
            Assert.True(
                output
                    .AsSpan(blocks[image].Offset)
                    .SequenceEqual(source.AsSpan(GifBlocks(source).First(b => b.Introducer == 0x2C).Offset))
            );
            AssertSamePixels(source, output);
            MetadataSet set = Read(output);
            Assert.Empty(set.Warnings);
            Assert.Equal("A title", Assert.Single(set.Xmp!.Get(Dc, "title")!.Items).Value);
            Assert.Equal(OtherProfile(), set.Icc!.Bytes.ToArray());
        }

        using IByteSource gif = ByteSource.FromMemory(source);
        using var refused = new MemoryStream();
        Assert.Throws<NotSupportedException>(() =>
            MetadataWriter.Rewrite(
                gif,
                refused,
                new MetadataEdit().SetExifEntry(ExifIfdKind.Ifd0, ExifTags.Artist, 2, 2, "A\0"u8.ToArray()),
                cancellationToken: TestContext.Current.CancellationToken
            )
        );
        Assert.Equal(0, refused.Length);
    }

    private const int Width = 13;
    private const int Height = 7;

    // png-full's profile with its creation year changed: a valid profile that differs from every corpus file's.
    private static byte[] OtherProfile()
    {
        byte[] profile = Read(CaseBytes("png-full")).Icc!.Bytes.ToArray();
        profile[25] ^= 0x01;
        return profile;
    }

    // A 13×7 WebP with no VP8X: lossy and opaque, or lossless with varying alpha.
    private static byte[] SimpleWebP(bool lossless)
    {
        using var buffer = PixelBuffer.Allocate(Width, Height, PixelFormat.Rgba8);
        var pixels = buffer.GetPlane(0).Span;
        for (int y = 0; y < Height; y++)
        {
            for (int x = 0; x < Width; x++)
            {
                int at = (y * buffer.GetStride(0)) + (x * 4);
                pixels[at] = (byte)(x * 19);
                pixels[at + 1] = (byte)(y * 37);
                pixels[at + 2] = (byte)((x + y) * 11);
                pixels[at + 3] = lossless ? (byte)(255 - (x * 9)) : (byte)255;
            }
        }

        using var output = new MemoryStream();
        new WebPCodec().Encode(
            [new EncodeFrame(buffer)],
            output,
            new WebPEncoderOptions { Lossless = lossless },
            TestContext.Current.CancellationToken
        );
        return output.ToArray();
    }

    // A 4×2 palette PNG with extra chunks after IHDR.
    private static byte[] PalettePng(params (string Type, byte[] Data)[] extra)
    {
        byte[] header = new byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(header, 4);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(4), 2);
        header[8] = 8;
        header[9] = 3;
        using var rows = new MemoryStream();
        using (var zlib = new ZLibStream(rows, CompressionLevel.Optimal, leaveOpen: true))
        {
            zlib.Write([0, 0, 1, 2, 1, 0, 2, 2, 0, 1]);
        }

        using var png = new MemoryStream();
        png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        WriteChunk(png, "IHDR", header);
        foreach (var (type, data) in extra)
        {
            WriteChunk(png, type, data);
        }

        WriteChunk(png, "PLTE", [255, 0, 0, 0, 255, 0, 0, 0, 255]);
        WriteChunk(png, "IDAT", rows.ToArray());
        WriteChunk(png, "IEND", []);
        return png.ToArray();
    }

    private static void WriteChunk(Stream png, string type, byte[] data)
    {
        Span<byte> number = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(number, (uint)data.Length);
        png.Write(number);
        byte[] name = Encoding.ASCII.GetBytes(type);
        png.Write(name);
        png.Write(data);
        BinaryPrimitives.WriteUInt32BigEndian(number, Crc32.Compute(name, data));
        png.Write(number);
    }

    // ImageMagick's tEXt raw profile: keyword, NUL, "\n<name>\n<length>\n", then the bytes as hex lines.
    private static byte[] RawProfile(string name, byte[] profile)
    {
        var text = new StringBuilder($"Raw profile type {name}\0\n{name}\n{profile.Length, 8}\n");
        for (int i = 0; i < profile.Length; i++)
        {
            text.Append(profile[i].ToString("x2", System.Globalization.CultureInfo.InvariantCulture));
            if (i % 36 == 35)
            {
                text.Append('\n');
            }
        }

        return Encoding.Latin1.GetBytes(text.Append('\n').ToString());
    }

    private static byte[] Compressed(string keyword, string text)
    {
        using var data = new MemoryStream();
        data.Write(Encoding.Latin1.GetBytes(keyword + "\0\0"));
        using (var zlib = new ZLibStream(data, CompressionLevel.Optimal, leaveOpen: true))
        {
            zlib.Write(Encoding.Latin1.GetBytes(text));
        }

        return data.ToArray();
    }

    private static List<(string Type, byte[] Data, uint Crc)> PngChunks(byte[] png)
    {
        var chunks = new List<(string, byte[], uint)>();
        for (int at = 8; at < png.Length; )
        {
            int length = (int)BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(at));
            string type = Encoding.ASCII.GetString(png, at + 4, 4);
            chunks.Add(
                (type, png.AsSpan(at + 8, length).ToArray(), BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(at + 8 + length)))
            );
            at += 12 + length;
        }

        return chunks;
    }

    private static List<(string Type, byte[] Data, int End)> RiffChunks(byte[] webp)
    {
        var chunks = new List<(string, byte[], int)>();
        for (int at = 12; at + 8 <= webp.Length; )
        {
            int size = (int)BinaryPrimitives.ReadUInt32LittleEndian(webp.AsSpan(at + 4));
            chunks.Add((Encoding.ASCII.GetString(webp, at, 4), webp.AsSpan(at + 8, size).ToArray(), at + 8 + size));
            at += 8 + size + (size & 1);
        }

        return chunks;
    }

    private static int GifHeaderEnd(byte[] gif) => 13 + ((gif[10] & 0x80) != 0 ? 3 << (1 + (gif[10] & 7)) : 0);

    // Every block between the logical screen and the trailer: introducer, label, application id and offset.
    private static List<(byte Introducer, byte Label, string Id, int Offset)> GifBlocks(byte[] gif)
    {
        var blocks = new List<(byte, byte, string, int)>();
        int at = GifHeaderEnd(gif);
        while (gif[at] != 0x3B)
        {
            int start = at;
            byte label = 0;
            string id = "";
            if (gif[at] == 0x21)
            {
                label = gif[at + 1];
                id = label == 0xFF ? Encoding.ASCII.GetString(gif, at + 3, 11) : "";
                at += 2;
            }
            else
            {
                at += 10 + ((gif[at + 9] & 0x80) != 0 ? 3 << (1 + (gif[at + 9] & 7)) : 0) + 1;
            }

            while (gif[at] != 0)
            {
                at += 1 + gif[at];
            }

            blocks.Add((gif[start], label, id, start));
            at++;
        }

        return blocks;
    }

    private static (byte[] Output, MetadataWriteResult Result) Rewrite(byte[] file, MetadataEdit edit)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        using var output = new MemoryStream();
        var result = MetadataWriter.Rewrite(source, output, edit, cancellationToken: TestContext.Current.CancellationToken);
        return (output.ToArray(), result);
    }

    private static MetadataSet Read(byte[] file)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        return MetadataReader.Read(source, cancellationToken: TestContext.Current.CancellationToken);
    }

    private static void AssertSamePixels(byte[] expected, byte[] actual)
    {
        var registry = CodecRegistry.CreateDefault();
        using IByteSource expectedSource = ByteSource.FromMemory(expected);
        using IByteSource actualSource = ByteSource.FromMemory(actual);
        using var a = registry.DecodeToBuffer(expectedSource, cancellationToken: TestContext.Current.CancellationToken);
        using var b = registry.DecodeToBuffer(actualSource, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal((a.Width, a.Height, a.Format), (b.Width, b.Height, b.Format));
        for (int plane = 0; plane < a.Format.PlaneCount; plane++)
        {
            Assert.True(a.GetPlane(plane).Span.SequenceEqual(b.GetPlane(plane).Span), $"plane {plane} differs");
        }
    }
}
