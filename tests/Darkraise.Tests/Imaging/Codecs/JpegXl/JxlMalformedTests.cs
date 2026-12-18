using System.Buffers.Binary;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.JpegXl;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.JpegXl;

// A7 and D10: each named damage of a commit case fails with its expected type when the file is identified and when every
// frame is decoded. Identify reads every frame header and table of contents, so a codestream cut anywhere is refused
// there already: its last frame's sections end past the file.
public sealed class JxlMalformedTests
{
    private const string Malformed = nameof(MalformedFileException);

    // The damage, the type Identify ends with (null: it succeeds), and the type a decode ends with.
    private static readonly Dictionary<string, (Func<byte[]> Build, string? Identify, string Decode)> Damages = new()
    {
        ["bare-signature-only"] = (() => File("synth-mc-rgb8")[..2], Malformed, Malformed),
        ["bare-header-cut"] = (() => File("synth-mc-rgb8")[..6], Malformed, Malformed),
        ["bare-half"] = (() => Half(File("synth-mc-rgb8")), Malformed, Malformed),
        ["bare-last-byte-cut"] = (() => File("synth-vardct-d1")[..^1], Malformed, Malformed),
        ["container-signature-damaged"] = (() => Patched(File("synth-jxlp"), 4, (byte)'K'), Malformed, Malformed),
        ["container-truncated"] = (() => Half(File("synth-jxlp")), Malformed, Malformed),
        ["box-size-past-end"] = (() => WithSize(File("synth-jxlp"), 1680, 0x7FFF_FFFF), Malformed, Malformed),
        ["box-size-under-8"] = (() => WithSize(File("synth-jxlp"), 1680, 4), Malformed, Malformed),
        ["box-large-size-past-end"] = (() => LargeSize(File("synth-jxlp"), 1680), Malformed, Malformed),
        ["jxlp-out-of-order"] = (() => Reordered(File("synth-jxlp"), [0, 1, 3, 2, 4]), Malformed, Malformed),
        ["jxlp-after-last"] = (() => Reordered(File("synth-jxlp"), [0, 1, 2, 4, 3]), Malformed, Malformed),
        ["jxlp-without-index"] = (() => Inserted(File("synth-jxlp"), 3, Box("jxlp", [0, 0])), Malformed, Malformed),
        ["second-jxlc"] = (
            () => Container(Box("jxlc", File("synth-mc-rgb8")), Box("jxlc", File("synth-mc-rgb8"))),
            Malformed,
            Malformed
        ),
        ["no-codestream-box"] = (() => Renamed(File("synth-jxlp"), "jxlp", "skip"), Malformed, Malformed),
        ["brob-damaged"] = (() => BrobDamaged(File("synth-brob")), Malformed, Malformed),
        ["brob-cut"] = (() => WithSize(File("synth-brob"), 49, 14), Malformed, Malformed),
    };

    public static TheoryData<string> Names() => [.. Damages.Keys];

    [Theory]
    [MemberData(nameof(Names))]
    public void A_damaged_file_fails_with_its_type(string name)
    {
        var (build, identify, decode) = Damages[name];
        byte[] file = build();
        var codec = new JpegXlCodec();

        Exception? identified = Record.Exception(() =>
            codec.Identify(ByteSource.FromMemory(file), DecodeLimits.Default, CancellationToken.None)
        );
        Assert.True(
            identified?.GetType().Name == identify,
            $"{name}: Identify ended with {identified?.GetType().Name ?? "no exception"}: {identified?.Message}"
        );

        Exception? decoded = Record.Exception(() =>
            codec.DecodeFrames(ByteSource.FromMemory(file), new DecodeRequest(), new Frames(), CancellationToken.None)
        );
        Assert.True(
            decoded?.GetType().Name == decode,
            $"{name}: DecodeFrames ended with {decoded?.GetType().Name ?? "no exception"}: {decoded?.Message}"
        );
    }

    // Each damage starts from a file that decodes, so the refusal is the damage's.
    [Fact]
    public void The_undamaged_files_decode()
    {
        var codec = new JpegXlCodec();
        foreach (string id in new[] { "synth-mc-rgb8", "synth-vardct-d1", "synth-jxlp", "synth-brob" })
            codec.DecodeFrames(ByteSource.FromMemory(File(id)), new DecodeRequest(), new Frames(), CancellationToken.None);
        codec.DecodeFrames(
            ByteSource.FromMemory(Container(Box("jxlc", File("synth-mc-rgb8")))),
            new DecodeRequest(),
            new Frames(),
            CancellationToken.None
        );
    }

    private static byte[] File(string id)
    {
        var (corpus, row) = JxlCorpus.Find(id);
        return corpus.Read(row, "input.jxl").Data!;
    }

    private static byte[] Half(byte[] file) => file[..(file.Length / 2)];

    private static byte[] Patched(byte[] file, int offset, byte value)
    {
        byte[] copy = (byte[])file.Clone();
        copy[offset] = value;
        return copy;
    }

    private static byte[] WithSize(byte[] file, int box, uint size)
    {
        byte[] copy = (byte[])file.Clone();
        BinaryPrimitives.WriteUInt32BigEndian(copy.AsSpan(box), size);
        return copy;
    }

    // The box's 32-bit size made 1, with a 64-bit size past the file's end in place of its first 8 payload bytes.
    private static byte[] LargeSize(byte[] file, int box)
    {
        byte[] copy = WithSize(file, box, 1);
        BinaryPrimitives.WriteUInt64BigEndian(copy.AsSpan(box + 8), (ulong)file.Length * 2);
        return copy;
    }

    // The top-level boxes, the signature box first.
    private static List<byte[]> Boxes(byte[] file)
    {
        var boxes = new List<byte[]>();
        int position = 0;
        while (position < file.Length)
        {
            int size = (int)BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(position));
            boxes.Add(file[position..(position + size)]);
            position += size;
        }
        return boxes;
    }

    private static byte[] Reordered(byte[] file, int[] order)
    {
        List<byte[]> boxes = Boxes(file);
        Assert.Equal(boxes.Count, order.Length);
        return [.. order.SelectMany(i => boxes[i])];
    }

    private static byte[] Inserted(byte[] file, int at, byte[] box)
    {
        List<byte[]> boxes = Boxes(file);
        boxes.Insert(at, box);
        return [.. boxes.SelectMany(b => b)];
    }

    private static byte[] Renamed(byte[] file, string from, string to)
    {
        List<byte[]> boxes = Boxes(file);
        foreach (byte[] box in boxes.Where(b => b.AsSpan(4, 4).SequenceEqual(System.Text.Encoding.ASCII.GetBytes(from))))
            System.Text.Encoding.ASCII.GetBytes(to).CopyTo(box, 4);
        return [.. boxes.SelectMany(b => b)];
    }

    // The Exif brob box's compressed bytes, after its inner type, inverted.
    private static byte[] BrobDamaged(byte[] file)
    {
        List<byte[]> boxes = Boxes(file);
        byte[] brob = boxes.First(b => b.AsSpan(4, 4).SequenceEqual("brob"u8) && b.AsSpan(8, 4).SequenceEqual("Exif"u8));
        for (int i = 12; i < brob.Length; i++)
            brob[i] ^= 0xFF;
        return [.. boxes.SelectMany(b => b)];
    }

    private static byte[] Box(string type, byte[] payload)
    {
        byte[] box = new byte[8 + payload.Length];
        BinaryPrimitives.WriteUInt32BigEndian(box, (uint)box.Length);
        System.Text.Encoding.ASCII.GetBytes(type).CopyTo(box, 4);
        payload.CopyTo(box, 8);
        return box;
    }

    private static byte[] Container(params byte[][] boxes)
    {
        byte[] signature = [0, 0, 0, 12, (byte)'J', (byte)'X', (byte)'L', (byte)' ', 0x0D, 0x0A, 0x87, 0x0A];
        byte[] ftyp = Box("ftyp", [.. "jxl "u8, 0, 0, 0, 0, .. "jxl "u8]);
        return [.. signature, .. ftyp, .. boxes.SelectMany(b => b)];
    }

    private sealed class Frames : IFrameSink
    {
        public IPixelSink? BeginFrame(int index, TimeSpan delay) => new BufferSink();
    }
}
