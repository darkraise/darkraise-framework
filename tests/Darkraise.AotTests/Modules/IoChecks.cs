using System.Buffers;
using System.Buffers.Binary;
using System.Text;
using Darkraise.IO;
using Darkraise.IO.Bits;
using Darkraise.IO.Compression;
using Darkraise.IO.Containers;

namespace Darkraise.AotTests.Modules;

internal static class IoChecks
{
    private static readonly ContainerLimits Limits = new(8, 8, 1 << 20, 1 << 20);

    // ITU-T T.81 Annex K.4: 256 decisions coded with one context, and the coder's output with its stuffing.
    private static readonly byte[] QmCompressed = Convert.FromHexString(
        "655B5144F7969D517855BFFF00FC5184C7CEF93900287D46708ECBC0F6FFD900"
    );

    private static readonly byte[] QmDecisions = Convert.FromHexString(
        "00020051000000C00352872AAAAAAAAA82C02000FCD79EF674EAABF7697EE74C"
    );

    internal static void Register(List<Check> checks)
    {
        checks.Add(new("IO", "Crc32 of 123456789", Crc));
        checks.Add(new("IO", "ByteSource memory and stream reads agree", ByteSources));
        checks.Add(new("IO/Bits", "Lsb writer and reader round-trip", c => Bits(c, lsb: true)));
        checks.Add(new("IO/Bits", "Msb writer and reader round-trip", c => Bits(c, lsb: false)));
        checks.Add(new("IO/Compression", "Bool coder round-trips", BoolCoder));
        checks.Add(new("IO/Compression", "LZW round-trips", Lzw));
        checks.Add(new("IO/Compression", "Huffman codes decode to their symbols", Huffman));
        checks.Add(new("IO/Compression", "QM decoder decodes T.81 K.4", Qm));
        checks.Add(new("IO/Containers", "TIFF IFD reads back", Tiff));
        checks.Add(new("IO/Containers", "RIFF chunks parse", Riff));
        checks.Add(new("IO/Containers", "ISOBMFF boxes and HEIF items parse", IsoBmff));
    }

    private static void Crc(CheckContext context)
    {
        uint crc = Crc32.Compute("123456789"u8);
        context.Require(crc == 0xCBF43926u, $"Crc32 gave 0x{crc:X8}, expected 0xCBF43926");
    }

    private static void ByteSources(CheckContext context)
    {
        byte[] payload = new byte[10_000];
        context.Random(1).NextBytes(payload);
        using IByteSource memory = ByteSource.FromMemory(payload);
        using IByteSource stream = ByteSource.FromStream(new MemoryStream(payload), long.MaxValue);
        context.Require(memory.Length == payload.Length && stream.Length == payload.Length, "a source has the wrong length");

        foreach (long offset in new long[] { 0, 1, 4095, 4096, payload.Length - 1 })
        {
            byte[] a = new byte[64];
            byte[] b = new byte[64];
            int readA = memory.ReadAt(offset, a);
            int readB = stream.ReadAt(offset, b);
            int expected = (int)Math.Min(64, payload.Length - offset);
            context.Require(
                readA == expected && readB == expected,
                $"offset {offset}: read {readA} and {readB}, expected {expected}"
            );
            context.Require(
                a.AsSpan(0, expected).SequenceEqual(payload.AsSpan((int)offset, expected))
                    && b.AsSpan(0, expected).SequenceEqual(payload.AsSpan((int)offset, expected)),
                $"offset {offset}: the bytes differ"
            );
        }
    }

    private static void Bits(CheckContext context, bool lsb)
    {
        Random random = context.Random(lsb ? 2 : 3);
        List<(uint Value, int Width)> fields = [];
        for (int width = 1; width <= 32; width++)
        {
            for (int i = 0; i < 1000; i++)
                fields.Add(((uint)random.NextInt64(0, 1L << width), width));
        }

        ArrayBufferWriter<byte> output = new();
        if (lsb)
        {
            LsbBitWriter writer = new(output);
            foreach ((uint value, int width) in fields)
                writer.Write(value, width);
            writer.PadToByte(false);
            writer.Flush();
            LsbBitReader reader = new(output.WrittenSpan);
            foreach ((uint value, int width) in fields)
                context.Require(reader.Read(width) == value, $"a {width}-bit value did not read back");
            context.Require(reader.OverrunBits == 0, "the reader overran");
        }
        else
        {
            MsbBitWriter writer = new(output);
            foreach ((uint value, int width) in fields)
                writer.Write(value, width);
            writer.PadToByte(false);
            writer.Flush();
            MsbBitReader reader = new(output.WrittenSpan);
            foreach ((uint value, int width) in fields)
                context.Require(reader.Read(width) == value, $"a {width}-bit value did not read back");
            context.Require(reader.OverrunBits == 0, "the reader overran");
        }
    }

    private static void BoolCoder(CheckContext context)
    {
        Random random = context.Random(4);
        byte[] data = new byte[10_000];
        random.NextBytes(data);
        int[] probabilities = new int[data.Length];
        for (int i = 0; i < probabilities.Length; i++)
            probabilities[i] = random.Next(1, 256);

        ArrayBufferWriter<byte> output = new();
        BoolEncoder encoder = new(output);
        for (int i = 0; i < data.Length; i++)
        {
            if (i % 2 == 0)
            {
                encoder.WriteLiteral(data[i], 8);
            }
            else
            {
                for (int bit = 7; bit >= 0; bit--)
                    encoder.WriteBool(((data[i] >> bit) & 1) == 1, probabilities[i]);
            }
        }

        encoder.Flush();

        BoolDecoder decoder = new(output.WrittenSpan);
        for (int i = 0; i < data.Length; i++)
        {
            int value;
            if (i % 2 == 0)
            {
                value = (int)decoder.ReadLiteral(8);
            }
            else
            {
                value = 0;
                for (int bit = 7; bit >= 0; bit--)
                    value |= (decoder.ReadBool(probabilities[i]) ? 1 : 0) << bit;
            }

            context.Require(value == data[i], $"byte {i} decoded as {value}, expected {data[i]}");
        }

        context.Require(!decoder.Overrun, "the decoder overran");
    }

    private static void Lzw(CheckContext context)
    {
        Random random = context.Random(5);
        byte[] repetitive = new byte[10_000];
        for (int i = 0; i < repetitive.Length; i++)
            repetitive[i] = (byte)random.Next(0, 4);
        byte[] noisy = new byte[10_000];
        random.NextBytes(noisy);

        foreach ((string name, LzwOptions options) in new[] { ("GIF", LzwOptions.Gif(8)), ("TIFF", LzwOptions.Tiff) })
        {
            foreach (byte[] input in new[] { repetitive, noisy })
            {
                ArrayBufferWriter<byte> stream = new();
                LzwEncoder encoder = new(options, stream);
                encoder.Encode(input);
                encoder.Finish();
                byte[] output = new byte[input.Length + 16];
                LzwResult result = new LzwDecoder(options).Decode(stream.WrittenSpan, output);
                context.Require(result == new LzwResult(input.Length, LzwStatus.End), $"{name}: decode gave {result}");
                context.Require(output.AsSpan(0, input.Length).SequenceEqual(input), $"{name}: the bytes differ");
            }
        }
    }

    private static void Huffman(CheckContext context)
    {
        Random random = context.Random(6);
        long[] frequencies = new long[40];
        for (int i = 0; i < frequencies.Length; i++)
            frequencies[i] = random.Next(1, 1000);
        int[] message = new int[2000];
        for (int i = 0; i < message.Length; i++)
            message[i] = random.Next(0, frequencies.Length);
        const int maxLength = 15;
        byte[] lengths = HuffmanCodeBuilder.BuildLengths(frequencies, maxLength);

        foreach (BitOrder order in new[] { BitOrder.Lsb, BitOrder.Msb })
        {
            uint[] codes = HuffmanCodeBuilder.CanonicalCodes(lengths, order);
            HuffmanDecodeTable table = HuffmanDecodeTable.FromLengths(lengths, order, maxLength, allowIncomplete: false);
            ArrayBufferWriter<byte> output = new();
            if (order == BitOrder.Lsb)
            {
                LsbBitWriter writer = new(output);
                foreach (int symbol in message)
                    writer.Write(codes[symbol], lengths[symbol]);
                writer.PadToByte(false);
                writer.Flush();
                LsbBitReader reader = new(output.WrittenSpan);
                foreach (int symbol in message)
                    context.Require(table.Decode(ref reader) == symbol, $"{order}: a symbol decoded wrongly");
                context.Require(reader.OverrunBits == 0, $"{order}: the reader overran");
            }
            else
            {
                MsbBitWriter writer = new(output);
                foreach (int symbol in message)
                    writer.Write(codes[symbol], lengths[symbol]);
                writer.PadToByte(false);
                writer.Flush();
                MsbBitReader reader = new(output.WrittenSpan);
                foreach (int symbol in message)
                    context.Require(table.Decode(ref reader) == symbol, $"{order}: a symbol decoded wrongly");
                context.Require(reader.OverrunBits == 0, $"{order}: the reader overran");
            }
        }
    }

    private static void Qm(CheckContext context)
    {
        QmDecoder decoder = new(QmCompressed);
        byte state = 0;
        byte[] decoded = new byte[32];
        for (int i = 0; i < 256; i++)
            decoded[i >> 3] |= (byte)(decoder.Decode(ref state) << (7 - (i & 7)));

        context.Require(decoded.AsSpan().SequenceEqual(QmDecisions), "the decisions differ from T.81 K.4");
        context.Require(!decoder.Overrun, "the decoder overran");
    }

    private static void Tiff(CheckContext context)
    {
        foreach (bool little in new[] { true, false })
        {
            TiffIfdWriter writer = new(little);
            TiffIfdBuilder ifd = writer.AddIfd();
            ifd.Add(0x0115, 3, [3]);
            ifd.Add(0x0100, 4, [640]);
            ifd.AddRationals(0x011A, 5, [(72, 1)]);
            ifd.AddAscii(0x010F, "Darkraise");
            TiffLayout layout = writer.Layout(8);
            byte[] bytes = new byte[layout.TotalSize];
            writer.WriteTo(bytes, withHeader: true);

            using IByteSource source = ByteSource.FromMemory(bytes);
            TiffReader reader = TiffReader.Open(source, 0, Limits, TiffHeaderRules.Tiff);
            TiffIfd read = reader.ReadChain()[0];
            string order = little ? "little-endian" : "big-endian";
            context.Require(read.Entries.Count == 4, $"{order}: {read.Entries.Count} entries, expected 4");
            context.Require(reader.ReadUInt64s(read.Find(0x0115)!.Value).SequenceEqual([3UL]), $"{order}: tag 0x0115 differs");
            context.Require(reader.ReadUInt64s(read.Find(0x0100)!.Value).SequenceEqual([640UL]), $"{order}: tag 0x0100 differs");
            context.Require(
                reader.ReadRationals(read.Find(0x011A)!.Value).SequenceEqual([(72L, 1L)]),
                $"{order}: tag 0x011A differs"
            );
            context.Require(reader.ReadAscii(read.Find(0x010F)!.Value) == "Darkraise", $"{order}: tag 0x010F differs");
        }
    }

    private static void Riff(CheckContext context)
    {
        byte[] vp8 = Seeded(context, 7, 11);
        byte[] exif = Seeded(context, 8, 4);
        byte[] body = [.. Ascii("WEBP"), .. Chunk("VP8 ", vp8), .. Chunk("EXIF", exif)];
        byte[] file = [.. Ascii("RIFF"), .. U32Le((uint)body.Length), .. body];

        using IByteSource source = ByteSource.FromMemory(file);
        RiffReader reader = RiffReader.Open(source, Limits);
        context.Require(reader.FormType == 0x50424557u, "the form type is not WEBP");
        context.Require(reader.DeclaredSize == file.Length - 8 && !reader.IsTruncated, "the declared size is wrong");
        RiffChunk[] chunks = [.. reader.Chunks()];
        context.Require(chunks.Length == 2, $"{chunks.Length} chunks, expected 2");
        context.Require(chunks[0].FourCc == "VP8 " && chunks[0].Size == 11, "the first chunk is wrong");
        context.Require(chunks[1].FourCc == "EXIF" && chunks[1].Size == 4, "the second chunk is wrong");
        context.Require(reader.ReadData(chunks[0]).AsSpan().SequenceEqual(vp8), "the first chunk's data differs");
        context.Require(reader.ReadData(chunks[1]).AsSpan().SequenceEqual(exif), "the second chunk's data differs");
    }

    private static void IsoBmff(CheckContext context)
    {
        byte[] item = Seeded(context, 9, 23);
        byte[] ftyp = Box("ftyp", [.. Ascii("heic"), 0, 0, 0, 0, .. Ascii("mif1"), .. Ascii("heic")]);
        byte[] hdlr = Box("hdlr", [0, 0, 0, 0, 0, 0, 0, 0, .. Ascii("pict"), .. new byte[12], 0]);
        byte[] pitm = Box("pitm", [0, 0, 0, 0, 0, 1]);
        byte[] infe = Box("infe", [2, 0, 0, 0, 0, 1, 0, 0, .. Ascii("hvc1"), 0]);
        byte[] iinf = Box("iinf", [0, 0, 0, 0, 0, 1, .. infe]);
        int ilocSize = 8 + 4 + 2 + 2 + 2 + 2 + 2 + 4 + 4;
        int metaSize = 8 + 4 + hdlr.Length + pitm.Length + iinf.Length + ilocSize;
        uint itemOffset = (uint)(ftyp.Length + metaSize + 8);
        byte[] iloc = Box(
            "iloc",
            [0, 0, 0, 0, 0x44, 0x00, 0, 1, 0, 1, 0, 0, 0, 1, .. U32Be(itemOffset), .. U32Be((uint)item.Length)]
        );
        byte[] meta = Box("meta", [0, 0, 0, 0, .. hdlr, .. pitm, .. iinf, .. iloc]);
        byte[] mdat = Box("mdat", item);
        byte[] file = [.. ftyp, .. meta, .. mdat];
        context.Require(meta.Length == metaSize, "the check built a wrong meta box");

        using IByteSource source = ByteSource.FromMemory(file);
        IsoBmffReader reader = IsoBmffReader.Open(source, Limits);
        IReadOnlyList<IsoBox> top = reader.TopLevel();
        context.Require(
            top.Count == 3 && top[0].TypeName == "ftyp" && top[1].TypeName == "meta" && top[2].TypeName == "mdat",
            "the top-level boxes are wrong"
        );
        IReadOnlyList<IsoBox> children = reader.Children(top[1], skipPayloadBytes: 4);
        context.Require(
            children.Select(b => b.TypeName).SequenceEqual(["hdlr", "pitm", "iinf", "iloc"]),
            "the meta box's children are wrong"
        );

        HeifMeta heif = HeifMeta.Read(reader, top[1]);
        context.Require(heif.PrimaryItemId == 1, $"the primary item is {heif.PrimaryItemId}, expected 1");
        context.Require(heif.Items.Count == 1 && heif.Items[0].Type == "hvc1", "the item list is wrong");
        context.Require(heif.ReadItemData(heif.Items[0]).AsSpan().SequenceEqual(item), "the item's data differs");
    }

    private static byte[] Seeded(CheckContext context, int seed, int length)
    {
        byte[] bytes = new byte[length];
        context.Random(seed).NextBytes(bytes);
        return bytes;
    }

    private static byte[] Ascii(string text) => Encoding.ASCII.GetBytes(text);

    private static byte[] U32Le(uint value)
    {
        byte[] bytes = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
        return bytes;
    }

    private static byte[] U32Be(uint value)
    {
        byte[] bytes = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        return bytes;
    }

    private static byte[] Chunk(string id, byte[] data) =>
        [.. Ascii(id), .. U32Le((uint)data.Length), .. data, .. (data.Length % 2 == 1 ? new byte[1] : [])];

    private static byte[] Box(string type, byte[] payload) => [.. U32Be((uint)(8 + payload.Length)), .. Ascii(type), .. payload];
}
