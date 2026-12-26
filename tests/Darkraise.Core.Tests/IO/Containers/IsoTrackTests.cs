using System.Buffers.Binary;
using System.Text;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.IO.Containers;

namespace Darkraise.Tests.IO.Containers;

public sealed class IsoTrackTests
{
    private static readonly ContainerLimits Limits = new(8, 8, 1 << 20, 1 << 20);

    private static readonly (uint Count, uint Delta)[] Stts = [(4, 10), (0, 99), (1, 3), (8, 7)];
    private static readonly (uint First, uint PerChunk)[] Stsc = [(1, 3), (3, 2), (5, 3)];

    [Theory]
    [InlineData("stsz", 32, false, 0, true)]
    [InlineData("stsz", 0, false, 0, false)]
    [InlineData("stz2", 4, true, 1, false)]
    [InlineData("stz2", 8, false, 1, true)]
    [InlineData("stz2", 16, true, 0, true)]
    public void Samples_from_compact_tables(string sizeBox, int fieldBits, bool co64, int version, bool withStss)
    {
        const int N = 13;
        uint[] sizes = [.. Enumerable.Range(0, N).Select(i => fieldBits == 0 ? 5u : (uint)((i * 7 % 13) + 1))];
        long[] chunks = [.. Enumerable.Range(0, 5).Select(c => (co64 ? 8_589_934_592L : 0) + (1000L * (c + 1)))];
        (uint Count, int Offset)[] ctts = [(5, 2), (3, version == 1 ? -1 : 4), (5, 0)];
        uint[] sync = [1, 5, 9];

        byte[] sizeTable =
            sizeBox == "stsz"
                ? FullBox(
                    "stsz",
                    0,
                    0,
                    U32(fieldBits == 0 ? 5 : 0),
                    U32(N),
                    fieldBits == 0 ? [] : [.. sizes.SelectMany(s => U32(s))]
                )
                : FullBox("stz2", 0, 0, [0, 0, 0, (byte)fieldBits], U32(N), Packed(sizes, fieldBits));
        List<byte[]> tables =
        [
            FullBox("stsd", 0, 0, U32(1), Box("avc1", new byte[10])),
            FullBox("stts", 0, 0, U32(Stts.Length), [.. Stts.SelectMany(r => (byte[])[.. U32(r.Count), .. U32(r.Delta)])]),
            FullBox("ctts", version, 0, U32(ctts.Length), [.. ctts.SelectMany(r => (byte[])[.. U32(r.Count), .. U32(r.Offset)])]),
            FullBox(
                "stsc",
                0,
                0,
                U32(Stsc.Length),
                [.. Stsc.SelectMany(r => (byte[])[.. U32(r.First), .. U32(r.PerChunk), .. U32(1)])]
            ),
            sizeTable,
            co64
                ? FullBox("co64", 0, 0, U32(chunks.Length), [.. chunks.SelectMany(U64)])
                : FullBox("stco", 0, 0, U32(chunks.Length), [.. chunks.SelectMany(c => U32(c))]),
        ];
        if (withStss)
            tables.Add(FullBox("stss", 0, 0, U32(sync.Length), [.. sync.SelectMany(s => U32(s))]));
        IsoTrack track = Read(Trak(version, [.. tables]));

        Assert.Equal(7u, track.TrackId);
        Assert.Equal(90_000u, track.Timescale);
        Assert.Equal(version == 1 ? 8_589_934_597UL : 123_456UL, track.Duration);
        Assert.Equal("vide", track.Handler);
        Assert.Equal("avc1", Assert.Single(track.SampleEntries).TypeName);
        Assert.Equal(N, track.SampleCount);

        var expected = new List<IsoSample>();
        long time = 0;
        int sample = 0;
        foreach ((uint count, uint delta) in Stts)
        {
            for (int k = 0; k < count; k++, sample++, time += delta)
            {
                int left = sample;
                int composition = 0;
                foreach ((uint c, int offset) in ctts)
                {
                    if (left < c)
                    {
                        composition = offset;
                        break;
                    }
                    left -= (int)c;
                }
                expected.Add(
                    new IsoSample(
                        sample,
                        0,
                        sizes[sample],
                        time,
                        delta,
                        composition,
                        !withStss || sync.Contains((uint)sample + 1)
                    )
                );
            }
        }

        int at = 0;
        for (int run = 0; run < Stsc.Length; run++)
        {
            uint last = run + 1 < Stsc.Length ? Stsc[run + 1].First : (uint)chunks.Length + 1;
            for (uint chunk = Stsc[run].First; chunk < last; chunk++)
            {
                long offset = chunks[chunk - 1];
                for (int k = 0; k < Stsc[run].PerChunk && at < N; k++, at++)
                {
                    expected[at] = expected[at] with { Offset = offset };
                    offset += sizes[at];
                }
            }
        }

        Assert.Equal(expected, Enumerable.Range(0, N).Select(i => track.Sample(i)));
        Assert.Equal(expected, track.Samples());
        Assert.Equal(expected.All(s => s.IsSync), track.AllSync());
        Assert.Throws<ArgumentOutOfRangeException>(() => track.Sample(N));
    }

    [Fact]
    public void Huge_declared_tracks_stay_small()
    {
        const uint N = uint.MaxValue;
        byte[] stts = FullBox("stts", 0, 0, U32(1), U32(N), U32(1));
        byte[] stsz = FullBox("stsz", 0, 0, U32(2), U32(N));
        byte[] stsc = FullBox("stsc", 0, 0, U32(1), U32(1), U32(1u << 31), U32(1));
        byte[] stco = FullBox("stco", 0, 0, U32(2), U32(100), U32(200));
        byte[] stsd = FullBox("stsd", 0, 0, U32(0));
        byte[] file = Trak(0, stsd, stts, stsc, stsz, stco);
        Assert.True(file.Length < 400, $"{file.Length} bytes");

        long allocated = 0;
        AllocationHook.Requested = bytes => allocated += bytes;
        try
        {
            IsoTrack track = Read(file);
            Assert.Equal(4_294_967_295L, track.SampleCount);
            Assert.Equal(new IsoSample(0, 100, 2, 0, 1, 0, true), track.Sample(0));
            Assert.Equal(new IsoSample(1L << 31, 200, 2, 1L << 31, 1, 0, true), track.Sample(1L << 31));
            Assert.True(track.AllSync());
            long lastIndex = (1L << 32) - 2;
            Assert.Equal(
                new IsoSample(lastIndex, 200 + (((1L << 31) - 2) * 2), 2, lastIndex, 1, 0, true),
                track.Sample(lastIndex)
            );
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        Assert.True(allocated < 65_536, $"{allocated} bytes allocated");

        byte[] fewSync = FullBox("stss", 0, 0, U32(2), U32(1), U32(5));
        Assert.False(Read(Trak(0, stsd, stts, stsc, stsz, stco, fewSync)).AllSync());

        var counts = Assert.Throws<MalformedFileException>(() =>
            Read(Trak(0, stsd, stts, stsc, FullBox("stsz", 0, 0, U32(2), U32(N - 1)), stco))
        );
        Assert.Contains("box 'stsz'", counts.Message, StringComparison.Ordinal);
        byte[] pastChunks = FullBox("stsc", 0, 0, U32(2), U32(1), U32(1u << 31), U32(1), U32(3), U32(1), U32(1));
        var chunk = Assert.Throws<MalformedFileException>(() => Read(Trak(0, stsd, stts, pastChunks, stsz, stco)));
        Assert.Contains("box 'stsc'", chunk.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Malformed_tables_are_refused()
    {
        byte[] stsd = FullBox("stsd", 0, 0, U32(0));
        byte[] stts = FullBox("stts", 0, 0, U32(1), U32(3), U32(1));
        byte[] stsz = FullBox("stsz", 0, 0, U32(0), U32(3), U32(1), U32(1), U32(1));
        byte[] stsc = FullBox("stsc", 0, 0, U32(1), U32(1), U32(3), U32(1));
        byte[] stco = FullBox("stco", 0, 0, U32(1), U32(100));
        byte[] ctts = FullBox("ctts", 0, 0, U32(1), U32(3), U32(5));
        Assert.Equal(5, Read(Trak(0, stsd, stts, stsc, stsz, stco, ctts)).Sample(2).CompositionOffset);

        void Refused(string box, string detail, params byte[][] tables)
        {
            var thrown = Assert.Throws<MalformedFileException>(() => Read(Trak(0, tables)));
            Assert.Contains($"box '{box}'", thrown.Message, StringComparison.Ordinal);
            Assert.Contains(detail, thrown.Message, StringComparison.Ordinal);
        }

        byte[] stz2 = FullBox("stz2", 0, 0, [0, 0, 0, 12], U32(3), [1, 1, 1, 1, 1]);
        Refused("stz2", "declares 12-bit sizes", stsd, stts, stsc, stz2, stco);
        Refused("stsz", "declares 12 bytes of sizes, 0 available", stsd, stts, stsc, FullBox("stsz", 0, 0, U32(0), U32(3)), stco);
        Refused("stco", "declares 5 entries, 1 fit", stsd, stts, stsc, stsz, FullBox("stco", 0, 0, U32(5), U32(100)));
        Refused(
            "ctts",
            "gives offsets for 2 samples",
            stsd,
            stts,
            stsc,
            stsz,
            stco,
            FullBox("ctts", 0, 0, U32(1), U32(2), U32(5))
        );

        var stbl = Assert.Throws<MalformedFileException>(() => Read(Box("trak", Box("mdia", Box("minf")))));
        Assert.Contains("box 'minf' at 16 holds no 'stbl' box", stbl.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_stts_stsc_and_ctts_loops_check_cancellation()
    {
        const int Count = 3 * ContainerCheckpoints.Stride;
        byte[] stsd = FullBox("stsd", 0, 0, U32(1), Box("av01", new byte[10]));
        byte[] stsz = FullBox("stsz", 0, 0, U32(1), U32(Count));
        byte[] oneRunStts = FullBox("stts", 0, 0, U32(1), U32(Count), U32(1));
        byte[] oneRunStsc = FullBox("stsc", 0, 0, U32(1), U32(1), U32(Count), U32(1));
        byte[] oneChunk = FullBox("stco", 0, 0, U32(1), U32(100));
        List<byte> runs = [];
        List<byte> chunkRuns = [];
        List<byte> chunks = [];
        List<byte> offsets = [];
        for (int i = 0; i < Count; i++)
        {
            runs.AddRange([.. U32(1), .. U32(1)]);
            chunkRuns.AddRange([.. U32(i + 1), .. U32(1), .. U32(1)]);
            chunks.AddRange(U32(100 + i));
            offsets.AddRange([.. U32(1), .. U32(0)]);
        }

        byte[] stts = Trak(0, stsd, FullBox("stts", 0, 0, U32(Count), [.. runs]), oneRunStsc, stsz, oneChunk);
        byte[] stsc = Trak(
            0,
            stsd,
            oneRunStts,
            FullBox("stsc", 0, 0, U32(Count), [.. chunkRuns]),
            stsz,
            FullBox("stco", 0, 0, U32(Count), [.. chunks])
        );
        byte[] ctts = Trak(0, stsd, oneRunStts, FullBox("ctts", 0, 0, U32(Count), [.. offsets]), oneRunStsc, stsz, oneChunk);
        long[] strides = [0, ContainerCheckpoints.Stride, 2 * ContainerCheckpoints.Stride];
        foreach (
            (string id, byte[] file) in new[]
            {
                (ContainerCheckpoints.IsoStts, stts),
                (ContainerCheckpoints.IsoStsc, stsc),
                (ContainerCheckpoints.IsoCtts, ctts),
            }
        )
        {
            Assert.Equal(strides, HeifMetaTests.Firings(id, token => Read(file, token)));
            Assert.Equal(strides[..2], HeifMetaTests.FiringsUntilCancelled(id, token => Read(file, token)));
        }
    }

    [Theory]
    [InlineData("1,2,3,4", true)]
    [InlineData("1,2,4,5", false)]
    [InlineData("1,2,3,4,5", true)]
    [InlineData("1,3", false)]
    public void All_sync_agrees_with_every_sample(string numbers, bool expected)
    {
        uint[] sync = [.. numbers.Split(',').Select(uint.Parse)];
        byte[] stts = FullBox("stts", 0, 0, U32(1), U32(4), U32(1));
        byte[] stsz = FullBox("stsz", 0, 0, U32(2), U32(4));
        byte[] stsc = FullBox("stsc", 0, 0, U32(1), U32(1), U32(4), U32(1));
        byte[] stco = FullBox("stco", 0, 0, U32(1), U32(100));
        byte[] stss = FullBox("stss", 0, 0, U32(sync.Length), [.. sync.SelectMany(s => U32(s))]);
        IsoTrack track = Read(Trak(0, FullBox("stsd", 0, 0, U32(0)), stts, stsc, stsz, stco, stss));

        Assert.Equal(expected, track.Samples().All(s => s.IsSync));
        Assert.Equal(expected, track.AllSync());
    }

    private static IsoTrack Read(byte[] file, CancellationToken cancellationToken)
    {
        IsoBmffReader reader = IsoBmffReader.Open(ByteSource.FromMemory(file), Limits, cancellationToken);
        return IsoTrack.Read(reader, reader.TopLevel()[0]);
    }

    private static IsoTrack Read(byte[] file)
    {
        IsoBmffReader reader = IsoBmffReader.Open(ByteSource.FromMemory(file), Limits);
        return IsoTrack.Read(reader, reader.TopLevel()[0]);
    }

    private static byte[] Trak(int version, params byte[][] tables)
    {
        byte[] tkhd =
            version == 1
                ? FullBox("tkhd", 1, 3, U64(1), U64(2), U32(7), U32(0), U64(5))
                : FullBox("tkhd", 0, 3, U32(1), U32(2), U32(7), U32(0), U32(5));
        byte[] mdhd =
            version == 1
                ? FullBox("mdhd", 1, 0, U64(1), U64(2), U32(90_000), U64(8_589_934_597), U32(0))
                : FullBox("mdhd", 0, 0, U32(1), U32(2), U32(90_000), U32(123_456), U32(0));
        byte[] hdlr = FullBox("hdlr", 0, 0, U32(0), Encoding.ASCII.GetBytes("vide"), U32(0), U32(0), U32(0), [0]);
        return Box("trak", tkhd, Box("mdia", mdhd, hdlr, Box("minf", Box("stbl", tables))));
    }

    private static byte[] Packed(uint[] values, int bits)
    {
        var packed = new byte[((values.Length * bits) + 7) / 8];
        for (int i = 0; i < values.Length; i++)
        {
            if (bits == 4)
                packed[i / 2] |= (byte)(i % 2 == 0 ? values[i] << 4 : values[i]);
            else if (bits == 8)
                packed[i] = (byte)values[i];
            else
                BinaryPrimitives.WriteUInt16BigEndian(packed.AsSpan(i * 2), (ushort)values[i]);
        }
        return packed;
    }

    private static byte[] Box(string type, params byte[][] parts)
    {
        byte[] payload = [.. parts.SelectMany(p => p)];
        var box = new byte[8 + payload.Length];
        BinaryPrimitives.WriteUInt32BigEndian(box, (uint)box.Length);
        Encoding.ASCII.GetBytes(type).CopyTo(box, 4);
        payload.CopyTo(box, 8);
        return box;
    }

    private static byte[] FullBox(string type, int version, uint flags, params byte[][] parts) =>
        Box(
            type,
            [
                [(byte)version, (byte)(flags >> 16), (byte)(flags >> 8), (byte)flags],
                .. parts,
            ]
        );

    private static byte[] U32(long value)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, (uint)value);
        return bytes;
    }

    private static byte[] U64(long value)
    {
        var bytes = new byte[8];
        BinaryPrimitives.WriteUInt64BigEndian(bytes, (ulong)value);
        return bytes;
    }
}
