using System.Buffers.Binary;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Heif;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Tests.Codecs.Heif;

// A coded image the fake decoder understands: its item data is these fields, and its samples follow from the seed.
internal sealed record FakeImage(
    int Width,
    int Height,
    YuvLayout Layout = YuvLayout.Y420,
    int LumaDepth = 8,
    int ChromaDepth = 8,
    bool FullRange = true,
    CicpColour? Colour = null,
    byte Seed = 1
)
{
    public byte[] Data()
    {
        var data = new byte[13];
        data[0] = (byte)Layout;
        data[1] = (byte)LumaDepth;
        data[2] = (byte)ChromaDepth;
        data[3] = (byte)(FullRange ? 1 : 0);
        if (Colour is { } c)
        {
            data[4] = 1;
            data[5] = (byte)c.Primaries;
            data[6] = (byte)c.Transfer;
            data[7] = (byte)c.Matrix;
        }

        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(8), (ushort)Width);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(10), (ushort)Height);
        data[12] = Seed;
        return data;
    }

    public static FakeImage Parse(ReadOnlySpan<byte> data) =>
        new(
            BinaryPrimitives.ReadUInt16BigEndian(data[8..]),
            BinaryPrimitives.ReadUInt16BigEndian(data[10..]),
            (YuvLayout)data[0],
            data[1],
            data[2],
            data[3] != 0,
            data[4] != 0 ? new CicpColour(data[5], data[6], data[7], data[3] != 0) : null,
            data[12]
        );

    public YuvHeader Header() => new(Width, Height, Layout, LumaDepth, ChromaDepth, Colour, FullRange);

    // The planes as plain arrays.
    public YuvPlanes Planes() => Planes(n => new ushort[n]);

    public YuvPlanes Planes(Func<long, ushort[]> allocate)
    {
        var shape = new YuvPlanes(Width, Height, Layout, LumaDepth, ChromaDepth, [], null, null, Colour, FullRange);
        ushort[] y = allocate((long)Width * Height);
        Fill(y, Width, Height, 0, LumaDepth);
        if (Layout == YuvLayout.Mono)
        {
            return shape with { Y = y };
        }

        int cw = shape.ChromaWidth;
        int ch = shape.ChromaHeight;
        ushort[] u = allocate((long)cw * ch);
        ushort[] v = allocate((long)cw * ch);
        Fill(u, cw, ch, 1, ChromaDepth);
        Fill(v, cw, ch, 2, ChromaDepth);
        return shape with { Y = y, U = u, V = v };
    }

    private void Fill(ushort[] plane, int width, int height, int index, int depth)
    {
        int mask = (1 << depth) - 1;
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                uint h = unchecked((Seed * 2654435761u) ^ ((uint)index * 40503u) ^ ((uint)x * 7919u) ^ ((uint)y * 104729u));
                h ^= h >> 13;
                h = unchecked(h * 0x5bd1e995u);
                h ^= h >> 15;
                plane[(y * width) + x] = (ushort)(h & mask);
            }
        }
    }
}

// Decodes FakeImage items, allocating through the call's budget, and records what it was given.
internal sealed class FakeCodedImageDecoder : IHeifCodedImageDecoder
{
    public List<uint> Headers { get; } = [];

    public List<uint> Decodes { get; } = [];

    public Dictionary<
        uint,
        (byte[] Data, byte[] Configuration, IReadOnlyList<HeifPropertyAssociation> Properties)
    > Inputs { get; } = [];

    public YuvHeader ReadHeader(
        HeifItem item,
        ReadOnlyMemory<byte> data,
        ReadOnlyMemory<byte> configuration,
        IReadOnlyList<HeifPropertyAssociation> properties,
        HeifDecodeBudget budget,
        CancellationToken cancellationToken
    )
    {
        Headers.Add(item.Id);
        Inputs[item.Id] = (data.ToArray(), configuration.ToArray(), properties);
        return FakeImage.Parse(data.Span).Header();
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
        Decodes.Add(item.Id);
        Inputs[item.Id] = (data.ToArray(), configuration.ToArray(), properties);
        return FakeImage.Parse(data.Span).Planes(n => budget.Allocate<ushort>(n, $"item {item.Id}"));
    }
}
