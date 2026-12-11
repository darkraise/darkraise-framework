using System.Buffers.Binary;
using System.Text;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Gif;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Codecs.WebP;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Metadata;
using Darkraise.Imaging.Metadata.Containers;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;

namespace Darkraise.AotTests.Modules;

// Reads and rewrites of files built in memory: JPEG, PNG, WebP and GIF from the codecs, a TIFF, a HEIF and a bare
// JPEG XL codestream by hand. Each check reads its own output back through the public API.
internal static class MetadataChecks
{
    private const string Dc = "http://purl.org/dc/elements/1.1/";

    internal static void Register(List<Check> checks)
    {
        checks.Add(new("Imaging/Metadata", "typed edits round-trip through JPEG, PNG, WebP and GIF", TypedEdits));
        checks.Add(new("Imaging/Metadata/Exif", "a TIFF's IFD0 and EXIF IFD are rewritten", Exif));
        checks.Add(new("Imaging/Metadata/Xmp", "a packet edits and spans extended XMP", Xmp));
        checks.Add(new("Imaging/Metadata/Iptc", "IPTC datasets are written and read", Iptc));
        checks.Add(new("Imaging/Metadata/Jxl", "a JPEG XL header takes an ICC profile", Jxl));
        checks.Add(new("Imaging/Metadata/Containers", "a HEIF's items are found and rewritten", Containers));
    }

    private static void TypedEdits(CheckContext context)
    {
        (string Format, EncoderOptions Options)[] formats =
        [
            ("jpeg", new JpegEncoderOptions()),
            ("png", new PngEncoderOptions()),
            ("webp", new WebPEncoderOptions()),
            ("gif", new GifEncoderOptions()),
        ];
        foreach (var (format, options) in formats)
        {
            byte[] tagged = Rewrite(Encoded(format, options), new MetadataEdit().SetXmpPacket(Packet("Pier")));
            MetadataSet read = Read(tagged);
            context.Require(read.ContainerId == format, $"{format}: read as {read.ContainerId}");
            context.Require(read.Properties.Title == "Pier", $"{format}: the title is {read.Properties.Title}");

            var edit = new MetadataEdit().SetDescription("Low tide").SetCreators(["A. Writer"]).SetRating(4);
            MetadataProperties edited = Read(Rewrite(tagged, edit)).Properties;
            context.Require(edited.Description == "Low tide", $"{format}: the description is {edited.Description}");
            context.Require(edited.Creators is ["A. Writer"], $"{format}: the creators are {string.Join(", ", edited.Creators)}");
            context.Require(
                edited.Rating == 4 && edited.Title == "Pier",
                $"{format}: rating {edited.Rating}, title {edited.Title}"
            );
            context.Require(read.Warnings.Count == 0, $"{format}: {read.Warnings.Count} warnings");

            ImageMetadata none = MetadataFilter.Apply(read.ToBlocks(), MetadataScope.None);
            context.Require(none.Xmp is null && none.Exif is null, $"{format}: MetadataScope.None kept a block");
        }
    }

    private static void Exif(CheckContext context)
    {
        byte[] tiff = Tiff();
        var edit = new MetadataEdit()
            .SetExifEntry(ExifIfdKind.Ifd0, ExifTags.Artist, 2, 9, "N. Owner\0"u8.ToArray())
            .SetCaptureDate(new MetadataDateTime(new DateTime(2026, 12, 11, 9, 30, 0), TimeSpan.FromHours(1)));
        byte[] output = Rewrite(tiff, edit);

        MetadataSet set = Read(output);
        context.Require(set.ContainerId == "tiff", $"read as {set.ContainerId}");
        ExifData exif = set.Exif ?? throw new CheckFailedException("the rewritten TIFF has no EXIF");
        context.Require(
            exif.Ifd0.Find(ExifTags.Artist) is { } artist && artist.TryGetAscii(out string name) && name == "N. Owner",
            "the artist does not read back"
        );
        context.Require(exif.ExifIfd is not null, "the rewritten TIFF has no EXIF IFD");
        context.Require(
            set.Properties.CaptureDate == new MetadataDateTime(new DateTime(2026, 12, 11, 9, 30, 0), TimeSpan.FromHours(1)),
            $"the capture date is {set.Properties.CaptureDate}"
        );
        context.Require(
            exif.Ifd0.Find(256)?.TryGetUInt16s(out ushort[] width) == true && width is [8],
            "the image width changed"
        );
        context.Require(Strip(output) is null, Strip(output) ?? "");
    }

    private static void Xmp(CheckContext context)
    {
        XmpPacket packet = Read(
            Rewrite(Encoded("png", new PngEncoderOptions()), new MetadataEdit().SetXmpPacket(Packet("Pier")))
        ).Xmp!;
        XmpPacket changed = packet.Set(Dc, "subject", XmpProperty.Array(XmpPropertyKind.Bag, [XmpProperty.Simple("sea")]));
        context.Require(changed.Get(Dc, "subject")?.Items is [{ Value: "sea" }], "Set does not add the bag");
        context.Require(packet.Get(Dc, "subject") is null, "Set changed the original packet");
        context.Require(changed.Remove(Dc, "title").Get(Dc, "title") is null, "Remove keeps the title");

        // A description over a JPEG APP1 segment's 64 KB goes to extended XMP and is joined again on reading.
        string description = new('d', 70_000);
        byte[] jpeg = Rewrite(
            Encoded("jpeg", new JpegEncoderOptions()),
            new MetadataEdit().SetXmpProperty(Dc, "description", XmpProperty.LangAlt(description))
        );
        MetadataSet read = Read(jpeg);
        context.Require(read.Xmp is { IsIncomplete: false }, "the extended packet does not join");
        context.Require(read.Properties.Description == description, "the long description does not read back");
        context.Require(jpeg.AsSpan().IndexOf("http://ns.adobe.com/xmp/extension/\0"u8) > 0, "no extended XMP segment");
    }

    private static void Iptc(CheckContext context)
    {
        var edit = new MetadataEdit().SetIptc(2, 25, ["harbour", "boats"]).SetCopyright("(c) Owner");
        MetadataSet set = Read(Rewrite(Encoded("jpeg", new JpegEncoderOptions()), edit));
        IptcData iptc = set.Iptc ?? throw new CheckFailedException("the rewritten JPEG has no IPTC");
        context.Require(iptc.GetStrings(2, 25) is ["harbour", "boats"], "the keywords do not read back");
        context.Require(iptc.GetString(2, 116) == "(c) Owner", $"the IPTC copyright is {iptc.GetString(2, 116)}");
        context.Require(set.Properties.Keywords is ["harbour", "boats"], "the typed keywords do not read back");

        MetadataSet parsed = MetadataReader.Parse(new ImageMetadata(Iptc: iptc.ToBytes()));
        context.Require(parsed.Iptc?.GetStrings(2, 25) is ["harbour", "boats"], "ToBytes does not parse back");
    }

    private static void Jxl(CheckContext context)
    {
        // Signature; SizeHeader small 8x8 at ratio 1:1; ImageMetadata and CustomTransformData all_default; then two
        // bytes standing in for the first frame.
        byte[] codestream = [0xFF, 0x0A, 0x41, 0x06, 0xEE, 0xEE];
        byte[] profile = ColorProfile.DisplayP3.ToIcc().ToArray();
        var edit = new MetadataEdit()
            .SetIccProfile(profile)
            .SetXmpProperty(Dc, "description", XmpProperty.LangAlt("A JPEG XL file"));
        byte[] output = Rewrite(codestream, edit);

        MetadataSet set = Read(output);
        context.Require(set.ContainerId == "jxl", $"read as {set.ContainerId}");
        context.Require(set.Icc?.Bytes.Span.SequenceEqual(profile) == true, "the ICC profile does not read back");
        context.Require(set.Properties.Description == "A JPEG XL file", "the description does not read back");
        context.Require(
            output.AsSpan(output.Length - 2).SequenceEqual((ReadOnlySpan<byte>)[0xEE, 0xEE]),
            "the frame bytes changed"
        );
    }

    private static void Containers(CheckContext context)
    {
        byte[] heif = Heif();
        context.Require(
            ContainerSniffer.Identify(heif.AsSpan(0, ContainerSniffer.HeaderLength)) == "heif",
            "the HEIF is not identified"
        );
        MetadataSet set = Read(heif);
        context.Require(set.ContainerId == "heif", $"read as {set.ContainerId}");
        context.Require(set.Properties.Title == "Pier", $"the HEIF's title is {set.Properties.Title}");
        context.Require(set.Exif?.Ifd0.Find(ExifTags.Artist) is not null, "the HEIF's Exif item does not read");

        MetadataSet edited = Read(Rewrite(heif, new MetadataEdit().SetDescription("Grown meta")));
        context.Require(edited.Properties.Description == "Grown meta", "the description does not read back");
        context.Require(edited.Properties.Title == "Pier", "the title was lost");
        context.Require(
            edited.Exif?.Ifd0.Find(ExifTags.Artist) is { } artist && artist.TryGetAscii(out string name) && name == "Source",
            "the Exif item was lost"
        );
    }

    private static MetadataSet Read(byte[] file)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        return MetadataReader.Read(source);
    }

    private static byte[] Rewrite(byte[] file, MetadataEdit edit)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        using var output = new MemoryStream();
        MetadataWriter.Rewrite(source, output, edit);
        return output.ToArray();
    }

    private static byte[] Encoded(string format, EncoderOptions options)
    {
        using PixelBuffer image = PixelBuffer.Allocate(8, 8, PixelFormat.Rgba8);
        for (int y = 0; y < 8; y++)
        {
            Span<byte> row = image.GetRow(0, y);
            for (int x = 0; x < 8; x++)
            {
                row[(x * 4) + 0] = (byte)(x * 32);
                row[(x * 4) + 1] = (byte)(y * 32);
                row[(x * 4) + 2] = 0x80;
                row[(x * 4) + 3] = 255;
            }
        }

        using var stream = new MemoryStream();
        CodecRegistry.CreateDefault().Encode(format, [new EncodeFrame(image)], stream, options);
        return stream.ToArray();
    }

    private static byte[] Packet(string title) =>
        Encoding.UTF8.GetBytes(
            "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\">"
                + "<rdf:Description rdf:about=\"\" xmlns:dc=\"http://purl.org/dc/elements/1.1/\"><dc:title><rdf:Alt>"
                + $"<rdf:li xml:lang=\"x-default\">{title}</rdf:li></rdf:Alt></dc:title></rdf:Description></rdf:RDF></x:xmpmeta>"
        );

    // A little-endian 8x8 8-bit grey TIFF: IFD0 at 8, its one strip of 0x5A bytes at the end.
    private static byte[] Tiff()
    {
        (ushort Tag, ushort Type, uint Value)[] entries =
        [
            (256, 3, 8),
            (257, 3, 8),
            (258, 3, 8),
            (259, 3, 1),
            (262, 3, 1),
            (273, 4, 0),
            (277, 3, 1),
            (278, 3, 8),
            (279, 4, 64),
        ];
        int stripAt = 8 + 2 + (12 * entries.Length) + 4;
        var file = new byte[stripAt + 64];
        "II*\0"u8.CopyTo(file);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(4), 8);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(8), (ushort)entries.Length);
        for (int i = 0; i < entries.Length; i++)
        {
            Span<byte> entry = file.AsSpan(10 + (12 * i), 12);
            BinaryPrimitives.WriteUInt16LittleEndian(entry, entries[i].Tag);
            BinaryPrimitives.WriteUInt16LittleEndian(entry[2..], entries[i].Type);
            BinaryPrimitives.WriteUInt32LittleEndian(entry[4..], 1);
            uint value = entries[i].Tag == 273 ? (uint)stripAt : entries[i].Value;
            if (entries[i].Type == 3)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(entry[8..], (ushort)value);
            }
            else
            {
                BinaryPrimitives.WriteUInt32LittleEndian(entry[8..], value);
            }
        }

        file.AsSpan(stripAt).Fill(0x5A);
        return file;
    }

    // Null when the strip the rewritten TIFF's StripOffsets points at holds the source's 64 bytes of 0x5A, else what
    // it found. Image-structure values stay deferred in the source.
    private static string? Strip(byte[] tiff)
    {
        using IByteSource source = ByteSource.FromMemory(tiff);
        ExifEntry? entry = MetadataReader.Read(source).Exif!.Ifd0.Find(273);
        if (entry is not { Type: 4, Count: 1 })
        {
            return $"StripOffsets is type {entry?.Type} count {entry?.Count}";
        }

        uint offset = BinaryPrimitives.ReadUInt32LittleEndian(entry.ReadValue(source));
        return offset + 64 <= tiff.Length && tiff.AsSpan((int)offset, 64).IndexOfAnyExcept((byte)0x5A) < 0
            ? null
            : $"the strip at {offset} of {tiff.Length} bytes changed";
    }

    // ftyp, meta (hdlr, pitm, iloc v1, iinf with an hvc1 image, an Exif item and an XMP item, iref cdsc, iprp with
    // ispe), then an mdat holding the three items.
    private static byte[] Heif()
    {
        byte[] image = [.. Enumerable.Repeat((byte)0x40, 64)];
        byte[] tiff =
        [
            .. "MM"u8,
            .. U16(42),
            .. U32(8),
            .. U16(1),
            .. U16(ExifTags.Artist),
            .. U16(2),
            .. U32(7),
            .. U32(26),
            .. U32(0),
            .. "Source\0"u8,
        ];
        byte[] exif = [.. U32(0), .. tiff];
        byte[] xmp = Packet("Pier");
        byte[] ftyp = Box("ftyp", Ascii("heic"), U32(0), Ascii("mif1"), Ascii("heic"));

        byte[] Meta(long payload) =>
            FullBox(
                "meta",
                0,
                0,
                FullBox("hdlr", 0, 0, U32(0), Ascii("pict"), U32(0), U32(0), U32(0), [0]),
                FullBox("pitm", 0, 0, U16(1)),
                FullBox(
                    "iloc",
                    1,
                    0,
                    [0x44, 0x00],
                    U16(3),
                    Location(1, payload, image.Length),
                    Location(2, payload + image.Length, exif.Length),
                    Location(3, payload + image.Length + exif.Length, xmp.Length)
                ),
                FullBox("iinf", 0, 0, U16(3), Info(1, "hvc1", 0), Info(2, "Exif", 1), Info(3, "mime", 1, "application/rdf+xml")),
                FullBox("iref", 0, 0, Box("cdsc", U16(2), U16(1), U16(1)), Box("cdsc", U16(3), U16(1), U16(1))),
                Box("iprp", Box("ipco", FullBox("ispe", 0, 0, U32(8), U32(8))), FullBox("ipma", 0, 0, U32(1), U16(1), [1, 0x81]))
            );

        long payloadAt = ftyp.Length + Meta(0).Length + 8;
        return [.. ftyp, .. Meta(payloadAt), .. Box("mdat", image, exif, xmp)];
    }

    private static byte[] Location(ushort id, long offset, int length) =>
        [.. U16(id), .. U16(0), .. U16(0), .. U16(1), .. U32((uint)offset), .. U32((uint)length)];

    private static byte[] Info(ushort id, string type, uint flags, string? contentType = null) =>
        FullBox(
            "infe",
            2,
            flags,
            U16(id),
            U16(0),
            Ascii(type),
            [0],
            contentType is null ? [] : [.. Encoding.ASCII.GetBytes(contentType), 0]
        );

    private static byte[] Box(string type, params byte[][] parts)
    {
        byte[] body = [.. parts.SelectMany(p => p)];
        return [.. U32((uint)(8 + body.Length)), .. Ascii(type), .. body];
    }

    private static byte[] FullBox(string type, byte version, uint flags, params byte[][] parts) =>
        Box(
            type,
            [
                [version, (byte)(flags >> 16), (byte)(flags >> 8), (byte)flags],
                .. parts,
            ]
        );

    private static byte[] Ascii(string text) => Encoding.ASCII.GetBytes(text);

    private static byte[] U16(ushort value)
    {
        byte[] bytes = new byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(bytes, value);
        return bytes;
    }

    private static byte[] U32(uint value)
    {
        byte[] bytes = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        return bytes;
    }
}
