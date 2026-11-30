using System.Buffers.Binary;
using System.Text;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.IO.Containers;
using Xunit;

namespace Darkraise.Tests.IO.Containers;

public sealed class RiffReaderTests
{
    private static readonly ContainerLimits Limits = new(4, 8, 1 << 20, 1 << 20);

    [Fact]
    public void Chunks_of_webp_shaped_files()
    {
        var lossy = new RiffFile();
        lossy.Add("VP8 ", Bytes(11));
        lossy.Add("EXIF", Bytes(4));
        AssertChunks(lossy, lossy.ToArray("WEBP"));

        var lossless = new RiffFile();
        lossless.Add("VP8L", Bytes(6));
        AssertChunks(lossless, lossless.ToArray("WEBP"));

        var frame1 = new RiffFile(origin: 0);
        frame1.Add("VP8 ", Bytes(3));
        var frame2 = new RiffFile(origin: 0);
        frame2.Add("ALPH", Bytes(2));
        frame2.Add("VP8L", Bytes(4));
        var animated = new RiffFile();
        animated.Add("VP8X", Bytes(10));
        animated.Add("ALPH", Bytes(5));
        animated.Add("ANIM", Bytes(6));
        animated.Add("ANMF", [.. Bytes(16), .. frame1.Body]);
        animated.Add("ANMF", [.. Bytes(16), .. frame2.Body]);
        byte[] file = animated.ToArray("WEBP");
        RiffReader reader = AssertChunks(animated, file);
        RiffChunk[] frames = [.. reader.Chunks().Where(c => c.FourCc == "ANMF")];
        Assert.Equal(2, frames.Length);
        foreach ((RiffChunk anmf, RiffFile frame) in frames.Zip(new[] { frame1, frame2 }))
        {
            long payload = anmf.DataOffset + 16;
            RiffChunk[] inner = [.. reader.ChunksIn(payload, anmf.Size - 16)];
            Assert.Equal(frame.Expected.Select(e => (e.FourCc, payload + e.DataOffset, e.Size)), Shapes(inner));
            Assert.Equal(file.AsSpan((int)inner[0].DataOffset, (int)inner[0].Size).ToArray(), reader.ReadData(inner[0]));
        }

        byte[] noPad = lossy.ToArray("WEBP");
        var tail = new RiffFile();
        tail.Add("VP8 ", Bytes(11));
        tail.Add("ICCP", Bytes(5));
        byte[] padded = tail.ToArray("WEBP");
        byte[] unpadded = padded[..^1];
        BinaryPrimitives.WriteUInt32LittleEndian(unpadded.AsSpan(4), (uint)(unpadded.Length - 8));
        RiffReader cutPad = Open(unpadded);
        Assert.False(cutPad.IsTruncated);
        Assert.Equal(tail.Expected, Shapes(cutPad.Chunks()));

        byte[] trailing = [.. noPad, .. Encoding.ASCII.GetBytes("JUNK"), 4, 0, 0, 0, 1, 2, 3, 4];
        RiffReader ignoring = Open(trailing);
        Assert.False(ignoring.IsTruncated);
        Assert.Equal(noPad.Length - 8, ignoring.DeclaredSize);
        Assert.Equal(lossy.Expected, Shapes(ignoring.Chunks()));

        var three = new RiffFile();
        three.Add("VP8X", Bytes(10));
        three.Add("ALPH", Bytes(5));
        three.Add("ICCP", Bytes(40));
        byte[] whole = three.ToArray("WEBP");
        (string FourCc, long DataOffset, long Size) cut = three.Expected[2];
        RiffReader truncated = Open(whole[..(int)(cut.DataOffset + 10)]);
        Assert.True(truncated.IsTruncated);
        var seen = new List<(string, long, long)>();
        var thrown = Assert.Throws<MalformedFileException>(() =>
        {
            foreach (RiffChunk chunk in truncated.Chunks())
                seen.Add((chunk.FourCc, chunk.DataOffset, chunk.Size));
        });
        Assert.Equal(three.Expected.Take(2), seen);
        Assert.Contains("chunk 'ICCP'", thrown.Message, StringComparison.Ordinal);
        Assert.Contains($"at {cut.DataOffset - 8}", thrown.Message, StringComparison.Ordinal);
        Assert.Contains("declares 40 bytes, 10 available", thrown.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Riff_failures()
    {
        var plain = new RiffFile();
        plain.Add("VP8 ", Bytes(11));
        byte[] file = plain.ToArray("WEBP");
        foreach (string magic in new[] { "RIFX", "RF64" })
        {
            byte[] other = [.. file];
            Encoding.ASCII.GetBytes(magic).CopyTo(other, 0);
            Assert.Throws<UnsupportedFormatException>(() => Open(other));
        }

        var inner = new RiffFile(origin: 0);
        inner.Add("VP8 ", Bytes(4));
        byte[] overlong = [.. Bytes(16), .. inner.Body];
        BinaryPrimitives.WriteUInt32LittleEndian(overlong.AsSpan(16 + 4), 100);
        var parent = new RiffFile();
        parent.Add("ANMF", overlong);
        parent.Add("EXIF", Bytes(200));
        RiffReader overrun = Open(parent.ToArray("WEBP"));
        RiffChunk anmf = overrun.Chunks().First();
        var past = Assert.Throws<MalformedFileException>(() => overrun.ChunksIn(anmf.DataOffset + 16, anmf.Size - 16).ToList());
        Assert.Contains("chunk 'VP8 '", past.Message, StringComparison.Ordinal);
        Assert.Contains("declares 100 bytes, 4 available", past.Message, StringComparison.Ordinal);

        RiffReader small = Open(file, Limits with { MaxValueBytes = 8 });
        RiffChunk vp8 = small.Chunks().Single();
        var capped = Assert.Throws<ImageLimitExceededException>(() => small.ReadData(vp8));
        Assert.Contains("chunk 'VP8 '", capped.Message, StringComparison.Ordinal);
        Assert.Contains("over the MaxValueBytes cap of 8", capped.Message, StringComparison.Ordinal);
        var span = new byte[11];
        Assert.Equal(11, small.ReadData(vp8, span));
        Assert.Equal(file[20..31], span);

        byte[] nested = Bytes(4);
        for (int level = 0; level < 3; level++)
        {
            var wrap = new RiffFile(origin: 0);
            wrap.Add("NEST", nested);
            nested = wrap.Body;
        }
        var outer = new RiffFile();
        outer.Add("NEST", nested);
        RiffReader deep = Open(outer.ToArray("WEBP"), Limits with { MaxNestingDepth = 2 });
        RiffChunk level0 = deep.Chunks().Single();
        RiffChunk level1 = deep.ChunksIn(level0.DataOffset, level0.Size).Single();
        RiffChunk level2 = deep.ChunksIn(level1.DataOffset, level1.Size).Single();
        var nesting = Assert.Throws<ImageLimitExceededException>(() => deep.ChunksIn(level2.DataOffset, level2.Size).ToList());
        Assert.Contains("over the MaxNestingDepth cap of 2", nesting.Message, StringComparison.Ordinal);

        var many = new RiffFile();
        for (int i = 0; i < 3; i++)
            many.Add("JUNK", Bytes(2));
        byte[] manyFile = many.ToArray("WEBP");
        RiffReader atCap = Open(manyFile, Limits with { MaxEntries = 3 });
        Assert.Equal(3, atCap.Chunks().Count());
        Assert.Equal(3, atCap.Chunks().Count());
        RiffReader counted = Open(manyFile, Limits with { MaxEntries = 2 });
        var entries = Assert.Throws<ImageLimitExceededException>(() => counted.Chunks().ToList());
        Assert.Contains($"chunk 'JUNK' at {many.Expected[2].DataOffset - 8}", entries.Message, StringComparison.Ordinal);
        Assert.Contains("over the MaxEntries cap of 2", entries.Message, StringComparison.Ordinal);

        using var cancellation = new CancellationTokenSource();
        RiffReader cancellable = RiffReader.Open(ByteSource.FromMemory(file), Limits, cancellation.Token);
        cancellation.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => cancellable.Chunks().ToList());
    }

    private static RiffReader AssertChunks(RiffFile built, byte[] file)
    {
        RiffReader reader = Open(file);
        Assert.Equal(0x50424557u, reader.FormType);
        Assert.Equal(file.Length - 8, reader.DeclaredSize);
        Assert.False(reader.IsTruncated);
        Assert.Equal(built.Expected, Shapes(reader.Chunks()));
        return reader;
    }

    private static RiffReader Open(byte[] file, ContainerLimits? limits = null) =>
        RiffReader.Open(ByteSource.FromMemory(file), limits ?? Limits);

    private static List<(string FourCc, long DataOffset, long Size)> Shapes(IEnumerable<RiffChunk> chunks) =>
        [.. chunks.Select(c => (c.FourCc, c.DataOffset, c.Size))];

    private static byte[] Bytes(int count) => [.. Enumerable.Range(0, count).Select(i => (byte)(i + 1))];

    // Chunks with their pad bytes; offsets are recorded relative to the file, or to the body when origin is 0.
    private sealed class RiffFile(long origin = 12)
    {
        private readonly List<byte> _body = [];

        public List<(string FourCc, long DataOffset, long Size)> Expected { get; } = [];

        public byte[] Body => [.. _body];

        public void Add(string fourCc, byte[] data)
        {
            Expected.Add((fourCc, origin + _body.Count + 8, data.Length));
            _body.AddRange(Encoding.ASCII.GetBytes(fourCc));
            var size = new byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(size, (uint)data.Length);
            _body.AddRange(size);
            _body.AddRange(data);
            if (data.Length % 2 == 1)
                _body.Add(0);
        }

        public byte[] ToArray(string form)
        {
            var file = new byte[12 + _body.Count];
            Encoding.ASCII.GetBytes("RIFF").CopyTo(file, 0);
            BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(4), (uint)(4 + _body.Count));
            Encoding.ASCII.GetBytes(form).CopyTo(file, 8);
            _body.CopyTo(file, 12);
            return file;
        }
    }
}
