// Origin: https://github.com/uclouvain/openjpeg/blob/v2.5.4/src/lib/openjp2/j2k.c
// Version: OpenJPEG 2.5.4, ported to C#.
// Licence: BSD 2-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Codecs.Jpeg2000;

// What SPcod and SPcoc say of a component's blocks and precincts.
internal sealed record CodestreamBlockCoding(
    int Levels,
    int WidthLog2,
    int HeightLog2,
    BlockStyle Style,
    bool Reversible,
    IReadOnlyList<(int Width, int Height)> Precincts,
    bool WritesPrecincts
);

// What Sqcd and SPqcd, or their COC twins, say. Steps: as many as the segment holds.
internal sealed record CodestreamQuantization(QuantizationStyle Style, int GuardBits, IReadOnlyList<QuantizationStep> Steps);

// The COD segment. Blocks holds for every component without a COC.
internal sealed record CodestreamDefaults(
    bool StartMarkers,
    bool EndMarkers,
    Jpeg2000Progression Progression,
    int Layers,
    bool MultiComponentTransform,
    CodestreamBlockCoding Blocks
);

// Reads the contents of marker segments, the bytes after the length. Every method throws MalformedFileException for a
// value or a length ITU-T T.800 does not allow, UnsupportedFormatException for what the codec leaves out.
internal static class CodestreamSegments
{
    private const int MaxComponents = 16384;
    private const int MaxTiles = 65535;
    private const int MaxLevels = 32;
    private const int MaxPrecision = 31;

    // By decomposition levels, the precincts of a segment that names none.
    private static readonly IReadOnlyList<(int Width, int Height)>[] WholePrecincts =
    [
        .. Enumerable.Range(1, MaxLevels + 1).Select(count => Enumerable.Repeat((15, 15), count).ToArray()),
    ];

    // Holds the finest component, which is at least as large as the delivered picture, to the limits of a picture.
    internal static CodestreamHeader ReadSize(ReadOnlySpan<byte> data, DecodeLimits limits)
    {
        if (data.Length < 36)
            throw Malformed("SIZ segment is too short");
        uint right = U32(data, 2);
        uint bottom = U32(data, 6);
        uint left = U32(data, 10);
        uint top = U32(data, 14);
        uint tileWidth = U32(data, 18);
        uint tileHeight = U32(data, 22);
        uint tileLeft = U32(data, 26);
        uint tileTop = U32(data, 30);
        int count = U16(data, 34);

        if (left >= right || top >= bottom)
            throw Malformed($"SIZ segment places the picture from {left}, {top} to {right}, {bottom}");
        if (right > int.MaxValue || bottom > int.MaxValue)
            throw new UnsupportedFormatException("The JPEG 2000 picture lies past coordinate 2147483647.");
        if (tileWidth == 0 || tileHeight == 0)
            throw Malformed($"SIZ segment declares tiles of {tileWidth}x{tileHeight}");
        if (tileLeft > left || tileTop > top || (ulong)tileLeft + tileWidth <= left || (ulong)tileTop + tileHeight <= top)
            throw Malformed("SIZ segment places the first tile outside the picture");
        if (count is 0 or > MaxComponents || data.Length != 36 + 3 * count)
            throw Malformed($"SIZ segment of {data.Length} bytes declares {count} components");

        // A tile size past int.MaxValue covers any picture, as int.MaxValue does.
        var tile = new RectI(
            (int)tileLeft,
            (int)tileTop,
            (int)Math.Min(tileWidth, int.MaxValue),
            (int)Math.Min(tileHeight, int.MaxValue)
        );
        long wide = ((long)right - tile.X + tile.Width - 1) / tile.Width;
        long high = ((long)bottom - tile.Y + tile.Height - 1) / tile.Height;
        if (wide * high > MaxTiles)
            throw Malformed($"SIZ segment cuts the picture into {wide}x{high} tiles, more than {MaxTiles}");

        int finestX = byte.MaxValue,
            finestY = byte.MaxValue;
        for (int i = 0; i < count; i++)
        {
            ReadOnlySpan<byte> entry = data.Slice(36 + 3 * i, 3);
            int precision = (entry[0] & 0x7F) + 1;
            if (precision > MaxPrecision)
                throw new UnsupportedFormatException(
                    $"JPEG 2000 component {i} has {precision} bits a sample; at most {MaxPrecision} are supported."
                );
            if (entry[1] == 0 || entry[2] == 0)
                throw Malformed($"SIZ segment gives component {i} a sampling of {entry[1]}x{entry[2]}");
            finestX = Math.Min(finestX, entry[1]);
            finestY = Math.Min(finestY, entry[2]);
        }

        // The limits are for pixels, which the reference grid counts only where a component has a sample at every step.
        limits.CheckImage(Samples(left, right, finestX), Samples(top, bottom, finestY));
        var components = new CodestreamComponent[count];
        for (int i = 0; i < count; i++)
        {
            ReadOnlySpan<byte> entry = data.Slice(36 + 3 * i, 3);
            components[i] = new CodestreamComponent(entry[1], entry[2], (entry[0] & 0x7F) + 1, entry[0] >= 0x80);
        }
        var image = new RectI((int)left, (int)top, (int)(right - left), (int)(bottom - top));
        return new CodestreamHeader(image, tile, components);

        // from, to: grid coordinates up to int.MaxValue.
        static int Samples(uint from, uint to, int step) =>
            (int)((to + (uint)step - 1) / (uint)step - (from + (uint)step - 1) / (uint)step);
    }

    internal static CodestreamDefaults ReadDefaults(ReadOnlySpan<byte> data)
    {
        if (data.Length < 5)
            throw Malformed("COD segment is too short");
        int style = data[0];
        int progression = data[1];
        int layers = U16(data, 2);
        int transform = data[4];
        if (style > 7 || layers == 0 || transform > 1)
            throw Malformed($"COD segment holds style {style}, {layers} layers and component transform {transform}");
        return new CodestreamDefaults(
            (style & 2) != 0,
            (style & 4) != 0,
            Progression(progression, "COD"),
            layers,
            transform == 1,
            ReadBlockCoding(data[5..], (style & 1) != 0, "COD")
        );
    }

    // data: the segment after its component number.
    internal static CodestreamBlockCoding ReadComponentBlocks(ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty)
            throw Malformed("COC segment is too short");
        return ReadBlockCoding(data[1..], (data[0] & 1) != 0, "COC");
    }

    // data: the segment, for a QCC after its component number. name: QCD or QCC.
    internal static CodestreamQuantization ReadQuantization(ReadOnlySpan<byte> data, string name)
    {
        if (data.IsEmpty)
            throw Malformed($"{name} segment is empty");
        int style = data[0] & 0x1F;
        int guardBits = data[0] >> 5;
        data = data[1..];
        if (style > (int)QuantizationStyle.ScalarExpounded)
            throw Malformed($"{name} segment has quantization style {style}");

        int size = style == (int)QuantizationStyle.None ? 1 : 2;
        if (data.Length % size != 0 || style == (int)QuantizationStyle.ScalarDerived && data.Length != size)
            throw Malformed($"{name} segment holds {data.Length} bytes of steps of style {style}");
        // More steps than the most levels need are allowed and never read.
        var steps = new QuantizationStep[Math.Min(data.Length / size, 3 * MaxLevels + 1)];
        for (int i = 0; i < steps.Length; i++)
        {
            int value = size == 1 ? data[i] << 8 : U16(data, 2 * i);
            steps[i] = new QuantizationStep(value >> 11, size == 1 ? 0 : value & 0x7FF);
        }
        return new CodestreamQuantization((QuantizationStyle)style, guardBits, steps);
    }

    // The shift of an RGN segment, after its component number. The style before it can only be 0 and is not looked at.
    internal static int ReadRegionShift(ReadOnlySpan<byte> data) =>
        data.Length == 2 ? data[1] : throw Malformed("RGN segment has the wrong length");

    internal static IEnumerable<ProgressionChange> ReadProgressionChanges(ReadOnlySpan<byte> data, int componentCount)
    {
        int room = ComponentRoom(componentCount);
        int size = 5 + 2 * room;
        if (data.IsEmpty || data.Length % size != 0)
            throw Malformed($"POC segment has the wrong length of {data.Length} bytes");
        var changes = new ProgressionChange[data.Length / size];
        for (int i = 0; i < changes.Length; i++)
        {
            ReadOnlySpan<byte> entry = data.Slice(i * size, size);
            int componentEnd = Component(entry[(4 + room)..], room);
            changes[i] = new ProgressionChange(
                entry[0],
                Component(entry[1..], room),
                U16(entry, 1 + room),
                entry[3 + room],
                // The end past the last component does not fit its field and is written as 0.
                componentEnd == 0
                    ? MaxComponents
                    : componentEnd,
                Progression(entry[4 + 2 * room], "POC")
            );
        }
        return changes;
    }

    // Takes the component number off the start of a COC, QCC or RGN segment.
    internal static int ReadComponent(ref ReadOnlySpan<byte> data, int componentCount)
    {
        int room = ComponentRoom(componentCount);
        if (data.Length < room)
            throw Malformed("segment is too short for a component number");
        int component = Component(data, room);
        if (component >= componentCount)
            throw Malformed($"segment names component {component} of {componentCount}");
        data = data[room..];
        return component;
    }

    // The bytes a component number takes in every segment but SIZ.
    internal static int ComponentRoom(int componentCount) => componentCount <= 256 ? 1 : 2;

    // what: the rest of a sentence that begins "The JPEG 2000".
    internal static MalformedFileException Malformed(string what) => new($"The JPEG 2000 {what}.");

    private static CodestreamBlockCoding ReadBlockCoding(ReadOnlySpan<byte> data, bool hasPrecincts, string name)
    {
        if (data.Length < 5)
            throw Malformed($"{name} segment is too short");
        int levels = data[0];
        int width = data[1] + 2;
        int height = data[2] + 2;
        var style = (BlockStyle)data[3];
        int transform = data[4];
        if (levels > MaxLevels)
            throw Malformed($"{name} segment declares {levels} decomposition levels, more than {MaxLevels}");
        if (width > 10 || height > 10 || width + height > 12)
            throw Malformed($"{name} segment declares code-blocks of 2^{width} by 2^{height} samples");
        if (style.HasFlag(BlockStyle.HighThroughputMixed))
            throw new UnsupportedFormatException(
                "The JPEG 2000 codestream mixes high throughput code-blocks with others, which is not supported."
            );
        if (transform > 1)
            throw Malformed($"{name} segment has wavelet transform {transform}");
        if (data.Length != 5 + (hasPrecincts ? levels + 1 : 0))
            throw Malformed($"{name} segment has the wrong length for {levels} decomposition levels");

        if (!hasPrecincts)
            return new CodestreamBlockCoding(levels, width, height, style, transform == 1, WholePrecincts[levels], false);
        var precincts = new (int Width, int Height)[levels + 1];
        for (int i = 0; i < precincts.Length; i++)
        {
            precincts[i] = (data[5 + i] & 0xF, data[5 + i] >> 4);
            if (i > 0 && (precincts[i].Width == 0 || precincts[i].Height == 0))
                throw Malformed($"{name} segment gives resolution {i} precincts of one sample");
        }
        return new CodestreamBlockCoding(levels, width, height, style, transform == 1, precincts, true);
    }

    private static Jpeg2000Progression Progression(int value, string name) =>
        value <= (int)Jpeg2000Progression.ComponentPosition
            ? (Jpeg2000Progression)value
            : throw Malformed($"{name} segment has progression order {value}");

    private static int Component(ReadOnlySpan<byte> data, int room) => room == 1 ? data[0] : U16(data, 0);

    private static int U16(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadUInt16BigEndian(data[offset..]);

    private static uint U32(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadUInt32BigEndian(data[offset..]);
}
