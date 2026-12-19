using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Heif;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using Darkraise.IO.Containers;

namespace Darkraise.AotTests.Modules;

// The shared HEIF layer over a synthetic file (the aot job checks out without LFS): a 2x2 grid of 4:2:0 tiles with an
// alpha item per tile and a clean aperture, composed to RGBA, and a 10-bit auxiliary composed alone. A fake decoder
// gives each item seeded samples, so the bytes depend only on the layer and the conversion, compared with the SHA-256
// the JIT run gave.
internal static class HeifChecks
{
    private const string Module = "Imaging/Codecs/Heif";
    private const string AlphaUrn = "urn:mpeg:mpegB:cicp:systems:auxiliary:alpha";

    internal static void Register(List<Check> checks)
    {
        checks.Add(
            new(
                Module,
                "a grid with per-tile alpha and a clean aperture composes to its pinned RGBA",
                c => GridComposes(c, "db92b6d94bd4532410f58f4490d9f3f059cd630f1771162b55acf7f14ba3730f")
            )
        );
        checks.Add(
            new(
                Module,
                "a 10-bit auxiliary composes alone to its pinned samples",
                c => AuxiliaryComposes(c, "6ee1e61f421e990840c599dfde80f75f0223773bd63816b880e8b313e4738aec")
            )
        );
    }

    private static void GridComposes(CheckContext context, string expected)
    {
        var file = new List<(uint Id, string Type, byte[] Data, byte[][] Properties)>
        {
            (
                1,
                "grid",
                [0, 0, 1, 1, 0, 120, 0, 100],
                [
                    Ispe(120, 100),
                    Box("clap", [.. U32(100), .. U32(1), .. U32(80), .. U32(1), .. U32(0), .. U32(1), .. U32(0), .. U32(1)]),
                ]
            ),
        };
        var references = new List<(string, uint, uint[])> { ("dimg", 1, [2, 3, 4, 5]) };
        for (uint i = 0; i < 4; i++)
        {
            file.Add((2 + i, "av01", Fake(64, 64, 1, (byte)(10 + i)), [Av1C(), Ispe(64, 64)]));
            file.Add(
                (
                    6 + i,
                    "av01",
                    Fake(64, 64, 0, (byte)(40 + i)),
                    [Av1C(), Ispe(64, 64), FullBox("auxC", [.. Encoding.ASCII.GetBytes(AlphaUrn), 0])]
                )
            );
            references.Add(("auxl", 6 + i, [2 + i]));
        }

        (HeifImageDescription description, HeifImageComposer composer) = Open(Build(file, references));
        var sink = new HashSink();
        ImageInfo info = composer.Compose(new DecodeRequest(), sink, CancellationToken.None);
        context.Require(description.Alpha?.Image is HeifGridNode, "the per-tile alpha items make no alpha grid");
        context.Require(
            (info.Width, info.Height, info.PixelFormat) == (100, 80, PixelFormat.Rgba8),
            $"the grid composes as {info.Width}x{info.Height} {info.PixelFormat}, not 100x80 Rgba8"
        );
        string hash = sink.Hash();
        context.Require(hash == expected, $"the grid composes to {hash}, not {expected}");
    }

    private static void AuxiliaryComposes(CheckContext context, string expected)
    {
        var file = new List<(uint Id, string Type, byte[] Data, byte[][] Properties)>
        {
            (1, "av01", Fake(64, 48, 1, 1), [Av1C(), Ispe(64, 48)]),
            (
                2,
                "av01",
                Fake(40, 30, 0, 3, depth: 10),
                [
                    Av1C(),
                    Ispe(40, 30),
                    FullBox("auxC", [.. Encoding.ASCII.GetBytes("urn:example:depth"), 0]),
                    Box("clap", [.. U32(20), .. U32(1), .. U32(10), .. U32(1), .. U32(1), .. U32(1), .. U32(0), .. U32(1)]),
                ]
            ),
        };
        (HeifImageDescription description, HeifImageComposer composer) = Open(Build(file, [("auxl", 2, [1])]));
        var sink = new HashSink();
        AuxiliaryInfo info = composer.ComposeAuxiliary(description.Auxiliaries[0], sink, CancellationToken.None);
        context.Require(
            info.DeliveredSize == new SizeI(20, 10) && info.Format == PixelFormat.Gray16,
            $"the auxiliary composes as {info.DeliveredSize} {info.Format}, not 20x10 Gray16"
        );
        string hash = sink.Hash();
        context.Require(hash == expected, $"the auxiliary composes to {hash}, not {expected}");
    }

    private static (HeifImageDescription, HeifImageComposer) Open(byte[] file)
    {
        var budget = new HeifDecodeBudget(DecodeLimits.Default);
        HeifImageDescription description = HeifImageReader.Read(
            ByteSource.FromMemory(file),
            budget,
            new HashSet<string>(StringComparer.Ordinal) { "av1C" },
            CancellationToken.None
        );
        return (description, new HeifImageComposer("heif", description, new FakeDecoder(), budget));
    }

    // Item data: width, height, layout (0 mono, 1 4:2:0), depth and seed; samples follow from the seed.
    private static byte[] Fake(int width, int height, byte layout, byte seed, byte depth = 8) =>
        [.. U16((ushort)width), .. U16((ushort)height), layout, depth, seed];

    private sealed class FakeDecoder : IHeifCodedImageDecoder
    {
        public YuvHeader ReadHeader(
            HeifItem item,
            ReadOnlyMemory<byte> data,
            ReadOnlyMemory<byte> configuration,
            IReadOnlyList<HeifPropertyAssociation> properties,
            HeifDecodeBudget budget,
            CancellationToken cancellationToken
        )
        {
            ReadOnlySpan<byte> d = data.Span;
            int depth = d[5];
            return new YuvHeader(
                BinaryPrimitives.ReadUInt16BigEndian(d),
                BinaryPrimitives.ReadUInt16BigEndian(d[2..]),
                d[4] == 0 ? YuvLayout.Mono : YuvLayout.Y420,
                depth,
                depth,
                new CicpColour(1, 1, 1, true),
                true
            );
        }

        public YuvPlanes Decode(
            HeifItem item,
            ReadOnlyMemory<byte> data,
            ReadOnlyMemory<byte> configuration,
            IReadOnlyList<HeifPropertyAssociation> properties,
            HeifDecodeBudget budget,
            CancellationToken cancellationToken
        )
        {
            YuvHeader header = ReadHeader(item, data, configuration, properties, budget, cancellationToken);
            byte seed = data.Span[6];
            var shape = new YuvPlanes(
                header.Width,
                header.Height,
                header.Layout,
                header.LumaDepth,
                header.ChromaDepth,
                [],
                null,
                null,
                header.BitstreamColour,
                true
            );
            ushort[] Plane(int width, int height, int index)
            {
                ushort[] plane = budget.Allocate<ushort>((long)width * height, $"item {item.Id}");
                int mask = (1 << header.LumaDepth) - 1;
                for (int i = 0; i < plane.Length; i++)
                {
                    uint h = unchecked(((uint)seed * 2654435761u) ^ ((uint)index * 40503u) ^ ((uint)i * 7919u));
                    h ^= h >> 13;
                    h = unchecked(h * 0x5bd1e995u);
                    plane[i] = (ushort)((h ^ (h >> 15)) & mask);
                }

                return plane;
            }

            ushort[] y = Plane(header.Width, header.Height, 0);
            return header.Layout == YuvLayout.Mono
                ? shape with
                {
                    Y = y,
                }
                : shape with
                {
                    Y = y,
                    U = Plane(shape.ChromaWidth, shape.ChromaHeight, 1),
                    V = Plane(shape.ChromaWidth, shape.ChromaHeight, 2),
                };
        }
    }

    private sealed class HashSink : IPixelSink
    {
        private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        private int _rowBytes;

        public void Begin(ImageHeader header) => _rowBytes = header.Format.MinStride(0, header.Extent.Width);

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride)
        {
            for (int row = 0; row < rowCount; row++)
            {
                _hash.AppendData(rows.Slice(row * stride, _rowBytes));
            }
        }

        public string Hash() => Convert.ToHexStringLower(_hash.GetHashAndReset());
    }

    private static byte[] Build(
        List<(uint Id, string Type, byte[] Data, byte[][] Properties)> items,
        List<(string Type, uint From, uint[] To)> references
    )
    {
        byte[] Meta(long dataStart)
        {
            byte[] iinf = FullBox(
                "iinf",
                [
                    .. U16((ushort)items.Count),
                    .. items.SelectMany(i =>
                        FullBox("infe", [.. U16((ushort)i.Id), .. U16(0), .. Encoding.ASCII.GetBytes(i.Type), 0], version: 2)
                    ),
                ]
            );
            var iloc = new List<byte> { 0x44, 0x00 };
            iloc.AddRange(U16((ushort)items.Count));
            long offset = dataStart;
            foreach ((uint id, _, byte[] data, _) in items)
            {
                iloc.AddRange([
                    .. U16((ushort)id),
                    .. U16(0),
                    .. U16(0),
                    .. U16(1),
                    .. U32((uint)offset),
                    .. U32((uint)data.Length),
                ]);
                offset += data.Length;
            }

            byte[] iref = FullBox(
                "iref",
                [
                    .. references.SelectMany(r =>
                        Box(
                            r.Type,
                            [.. U16((ushort)r.From), .. U16((ushort)r.To.Length), .. r.To.SelectMany(t => U16((ushort)t))]
                        )
                    ),
                ]
            );
            var ipco = new List<byte>();
            var ipma = new List<byte>(U32((uint)items.Count));
            int index = 0;
            foreach ((uint id, _, _, byte[][] properties) in items)
            {
                ipma.AddRange([.. U16((ushort)id), (byte)properties.Length]);
                foreach (byte[] property in properties)
                {
                    ipco.AddRange(property);
                    ipma.AddRange(U16((ushort)(++index | (Encoding.ASCII.GetString(property, 4, 4) == "clap" ? 0x8000 : 0))));
                }
            }

            byte[] iprp = Box("iprp", [.. Box("ipco", [.. ipco]), .. FullBox("ipma", [.. ipma], flags: 1)]);
            byte[] hdlr = FullBox("hdlr", [.. U32(0), .. Encoding.ASCII.GetBytes("pict"), .. U32(0), .. U32(0), .. U32(0), 0]);
            return FullBox(
                "meta",
                [.. hdlr, .. FullBox("pitm", U16(1)), .. iinf, .. FullBox("iloc", [.. iloc], version: 1), .. iref, .. iprp]
            );
        }

        byte[] ftyp = Box("ftyp", [.. Encoding.ASCII.GetBytes("avif"), .. U32(0), .. Encoding.ASCII.GetBytes("mif1miafavif")]);
        long start = ftyp.Length + Meta(0).Length + 8;
        return [.. ftyp, .. Meta(start), .. Box("mdat", [.. items.SelectMany(i => i.Data)])];
    }

    private static byte[] Av1C() => Box("av1C", [0x81, 0, 0x0C, 0]);

    private static byte[] Ispe(int width, int height) => FullBox("ispe", [.. U32((uint)width), .. U32((uint)height)]);

    private static byte[] Box(string type, byte[] payload) =>
        [.. U32((uint)(8 + payload.Length)), .. Encoding.ASCII.GetBytes(type), .. payload];

    private static byte[] FullBox(string type, byte[] payload, int version = 0, int flags = 0) =>
        Box(type, [(byte)version, (byte)(flags >> 16), (byte)(flags >> 8), (byte)flags, .. payload]);

    private static byte[] U16(ushort value)
    {
        var bytes = new byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(bytes, value);
        return bytes;
    }

    private static byte[] U32(uint value)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        return bytes;
    }
}
