using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Darkraise.Imaging;
using Darkraise.Inference.Compute;
using Darkraise.Inference.Quantization;

namespace Darkraise.Inference.Cpu;

/// <summary>How the rows of a block type lie in a panel. All have blocks of <see cref="QuantizedBlock.Columns"/> columns.</summary>
internal enum BlockLayout
{
    /// <summary><see cref="K4Block"/>, for Q4_K.</summary>
    K4,

    /// <summary><see cref="K6Block"/>, for Q6_K.</summary>
    K6,

    /// <summary>Eight times <see cref="G8Group"/>, for Q4_0, Q5_0, Q5_1, Q8_0 and Q5_K.</summary>
    G8,
}

/// <summary>
/// 256 columns of the 16 rows of a panel, as Q4_K has them: 8 groups of 32 columns, whose number is
/// <c>Factor * Scale * n - Floor * Min</c> with n from 0 to 15. A line has 4 columns of each row in its lower half bytes and
/// the next 4 in the upper ones.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct K4Block
{
    internal const int Groups = 8;
    internal const int GroupColumns = 32;
    internal const int LinesPerGroup = 4;

    /// <summary>F16, one for each row.</summary>
    internal fixed ushort Factors[CpuWeight.PanelRows];

    /// <summary>F16, one for each row.</summary>
    internal fixed ushort Floors[CpuWeight.PanelRows];

    /// <summary>For each group one for each row.</summary>
    internal fixed byte Scales[Groups * CpuWeight.PanelRows];

    /// <summary>For each group one for each row.</summary>
    internal fixed byte Mins[Groups * CpuWeight.PanelRows];

    internal fixed byte Lines[Groups * LinesPerGroup * BytePanels.LineBytes];
}

/// <summary>
/// 256 columns of the 16 rows of a panel, as Q6_K has them: 16 groups of 16 columns, whose number is <c>Factor * Scale * (n - 32)</c>
/// with n from 0 to 63. A group has three lines: two with the lower 4 bits, as in <see cref="K4Block"/>, and one with the upper 2
/// bits, whose byte has those of the first 4 columns in its lowest bits and those of the last 4 in its highest.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct K6Block
{
    internal const int Groups = 16;
    internal const int GroupColumns = 16;
    internal const int LinesPerGroup = 3;

    /// <summary>F16, one for each row.</summary>
    internal fixed ushort Factors[CpuWeight.PanelRows];

    /// <summary>Lets the lines begin at a multiple of 64 bytes.</summary>
    private fixed byte _unused[32];

    /// <summary>For each group one for each row.</summary>
    internal fixed sbyte Scales[Groups * CpuWeight.PanelRows];

    internal fixed byte Lines[Groups * LinesPerGroup * BytePanels.LineBytes];
}

/// <summary>32 columns of the 16 rows of a panel: numbers <c>Scale * n + Offset</c> with 8 bits for n, in lines of 4 columns.</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct G8Group
{
    internal const int PerBlock = 8;
    internal const int Columns = 32;
    internal const int Lines = 8;

    /// <summary>One for each row.</summary>
    internal fixed float Scales[CpuWeight.PanelRows];

    /// <summary>One for each row.</summary>
    internal fixed float Offsets[CpuWeight.PanelRows];

    internal fixed sbyte Numbers[Lines * BytePanels.LineBytes];
}

/// <summary>256 columns of a row of a product's left side, as 8-bit numbers from -127 to 127 with a scale of their own.</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct QuantizedBlock
{
    internal const int Columns = 256;

    /// <summary>The sums of 16 neighbouring numbers each.</summary>
    internal fixed short HalfSums[16];

    /// <summary>The sums of 32 neighbouring numbers each.</summary>
    internal fixed short Sums[8];

    /// <summary>The sums of the sizes of the negative ones among 32 neighbouring numbers each.</summary>
    internal fixed short Negatives[8];

    /// <summary>What a number is multiplied with to become that of the row again.</summary>
    internal float Inverse;

    /// <summary>Lets the numbers begin at a multiple of 64 bytes.</summary>
    private fixed byte _unused[60];

    internal fixed sbyte Numbers[Columns];
}

/// <summary>
/// The rows of a block type. Those of Q4_K and Q6_K keep the numbers of the file, and the others are brought into one form with
/// 8 bits, in which a number differs by one rounding at most. Rows are filled up to whole blocks of 256 columns with zeros.
/// </summary>
internal sealed unsafe class BlockPanels : CpuWeight
{
    private readonly NativeBlock _panels;

    private BlockPanels(WeightRequest request, CpuBackend backend)
        : base(request, backend)
    {
        Layout = LayoutOf(request.Type);
        BlocksPerPanel = BlocksOf(request);
        _panels = NativeBlock.Allocate(BytesOf(request), $"the weight '{request.Name}'");
    }

    internal BlockLayout Layout { get; }

    internal int BlocksPerPanel { get; }

    internal long PanelBytes => (long)BlocksPerPanel * BlockBytes(Layout);

    internal byte* Panels => _panels.Pointer;

    /// <summary>Takes a row out of a panel: the panel, the place of the row in it, the columns, a factor, the result.</summary>
    internal delegate* managed<byte*, int, int, float, float*, void> ReadRow =>
        Layout switch
        {
            BlockLayout.K4 => &ReadK4Row,
            BlockLayout.K6 => &ReadK6Row,
            _ => &ReadG8Row,
        };

    internal override IEnumerable<NativeBlock> Blocks => [_panels];

    internal static new Int128 BytesOf(WeightRequest request) =>
        (Int128)PanelsOf(request) * BlocksOf(request) * BlockBytes(LayoutOf(request.Type));

    internal static new BlockPanels Load(WeightRequest request, IWeightSource source, CpuBackend backend)
    {
        if (request.Columns % request.Type.BlockColumns() != 0)
            throw new ArgumentException(
                $"The weight '{request.Name}' of {request.Type} has {request.Columns} columns, which are no whole blocks."
            );
        var weight = new BlockPanels(request, backend);
        try
        {
            PackPanel pack = weight.Layout switch
            {
                BlockLayout.K4 => weight.PackK4,
                BlockLayout.K6 => weight.PackK6,
                _ => weight.PackG8,
            };
            PanelPacking.Run(request, source, weight.PanelBytes, backend.Team, (rows, panel, count, buffer) =>
            {
                rows.ReadRows(panel * PanelRows, buffer);
                int rowBytes = buffer.Length / count;
                for (int row = 0; row < count; row++)
                    pack(weight.Panels + panel * weight.PanelBytes, panel, row, buffer.Slice(row * rowBytes, rowBytes));
            });
            return weight;
        }
        catch
        {
            weight.Release();
            throw;
        }
    }

    private static int BlocksOf(WeightRequest request) =>
        (int)(((long)request.Columns + QuantizedBlock.Columns - 1) / QuantizedBlock.Columns);

    private static BlockLayout LayoutOf(TensorType type) =>
        type switch
        {
            TensorType.Q4_K => BlockLayout.K4,
            TensorType.Q6_K => BlockLayout.K6,
            _ => BlockLayout.G8,
        };

    private static int BlockBytes(BlockLayout layout) =>
        layout switch
        {
            BlockLayout.K4 => sizeof(K4Block),
            BlockLayout.K6 => sizeof(K6Block),
            _ => G8Group.PerBlock * sizeof(G8Group),
        };

    // Packs one row, of which the panel has room for 16.
    private delegate void PackPanel(byte* target, int panel, int row, ReadOnlySpan<byte> source);

    private void PackK4(byte* target, int panel, int row, ReadOnlySpan<byte> source)
    {
        Span<sbyte> numbers = stackalloc sbyte[QuantizedBlock.Columns];
        ReadOnlySpan<int> fours = MemoryMarshal.Cast<sbyte, int>(numbers);
        Span<byte> scales = stackalloc byte[K4Block.Groups],
            mins = stackalloc byte[K4Block.Groups];
        int bytes = TensorType.Q4_K.BlockBytes();
        var block = (K4Block*)target;
        for (; !source.IsEmpty; source = source[bytes..], block++)
        {
            block->Factors[row] = ReadFactor(source, panel, row);
            block->Floors[row] = ReadFactor(source[sizeof(ushort)..], panel, row);
            BlockCodec.ReadSixBitScales(source[..bytes], scales, mins);
            for (int group = 0; group < K4Block.Groups; group++)
            {
                block->Scales[group * PanelRows + row] = scales[group];
                block->Mins[group * PanelRows + row] = mins[group];
            }

            BlockCodec.ReadNumbers(TensorType.Q4_K, source[..bytes], numbers);
            for (int i = 0; i < fours.Length; i += 2)
                *(int*)LineOf(block->Lines, i / 2, row) = fours[i] | fours[i + 1] << 4;
        }
    }

    private void PackK6(byte* target, int panel, int row, ReadOnlySpan<byte> source)
    {
        const int lowerBits = 0x0F0F0F0F,
            upperBits = 0x03030303,
            middle = 0x20202020;
        Span<sbyte> numbers = stackalloc sbyte[QuantizedBlock.Columns];
        Span<int> fours = MemoryMarshal.Cast<sbyte, int>(numbers);
        int bytes = TensorType.Q6_K.BlockBytes();
        var block = (K6Block*)target;
        for (; !source.IsEmpty; source = source[bytes..], block++)
        {
            block->Factors[row] = ReadFactor(source[(bytes - sizeof(ushort))..], panel, row);
            ReadOnlySpan<sbyte> scales = BlockCodec.SixBitScales(source[..bytes]);
            BlockCodec.ReadNumbers(TensorType.Q6_K, source[..bytes], numbers);
            for (int group = 0; group < K6Block.Groups; group++)
            {
                block->Scales[group * PanelRows + row] = scales[group];
                // Adding 32 to a number from -32 to 31 turns its sixth bit and clears those above.
                Span<int> n = fours.Slice(group * 4, 4);
                for (int i = 0; i < n.Length; i++)
                    n[i] = (n[i] ^ middle) & (lowerBits | upperBits << 4);
                int line = group * K6Block.LinesPerGroup;
                *(int*)LineOf(block->Lines, line, row) = n[0] & lowerBits | (n[1] & lowerBits) << 4;
                *(int*)LineOf(block->Lines, line + 1, row) = n[2] & lowerBits | (n[3] & lowerBits) << 4;
                int upper = 0;
                for (int i = 0; i < n.Length; i++)
                    upper |= (n[i] >> 4 & upperBits) << 2 * i;
                *(int*)LineOf(block->Lines, line + 2, row) = upper;
            }
        }
    }

    private void PackG8(byte* target, int panel, int row, ReadOnlySpan<byte> source)
    {
        TensorType type = Request.Type;
        int bytes = type.BlockBytes(),
            groups = type.BlockColumns() / G8Group.Columns;
        Span<sbyte> numbers = stackalloc sbyte[type.BlockColumns()];
        Span<float> scales = stackalloc float[BlockCodec.MaxGroups],
            offsets = stackalloc float[BlockCodec.MaxGroups];
        var group = (G8Group*)target;
        for (; !source.IsEmpty; source = source[bytes..])
        {
            BlockCodec.ReadScales(type, source[..bytes], scales, offsets);
            BlockCodec.ReadNumbers(type, source[..bytes], numbers);
            for (int g = 0; g < groups; g++, group++)
            {
                if (!float.IsFinite(scales[g]) || !float.IsFinite(offsets[g]))
                    throw Damaged(panel, row);
                group->Scales[row] = scales[g];
                group->Offsets[row] = offsets[g];
                ReadOnlySpan<int> fours = MemoryMarshal.Cast<sbyte, int>(numbers.Slice(g * G8Group.Columns, G8Group.Columns));
                for (int i = 0; i < fours.Length; i++)
                    *(int*)LineOf((byte*)group->Numbers, i, row) = fours[i];
            }
        }
    }

    private static byte* LineOf(byte* lines, int line, int row) =>
        lines + line * BytePanels.LineBytes + row * BytePanels.LineColumns;

    private ushort ReadFactor(ReadOnlySpan<byte> source, int panel, int row)
    {
        Half factor = BinaryPrimitives.ReadHalfLittleEndian(source);
        return Half.IsFinite(factor) ? BitConverter.HalfToUInt16Bits(factor) : throw Damaged(panel, row);
    }

    private MalformedFileException Damaged(int panel, int row) =>
        new($"Row {panel * PanelRows + row} of the weight '{Request.Name}' has a scale that is not finite.");

    private static void ReadK4Row(byte* panel, int row, int columns, float factor, float* result)
    {
        var block = (K4Block*)panel;
        for (int i = 0; i < columns; i += K4Block.GroupColumns)
        {
            int group = i / K4Block.GroupColumns % K4Block.Groups,
                place = group * PanelRows + row;
            float scale = ReadHalf(block->Factors[row]) * block->Scales[place],
                floor = ReadHalf(block->Floors[row]) * block->Mins[place];
            for (int c = 0; c < K4Block.GroupColumns; c++)
                result[i + c] =
                    (scale * (LineOf(block->Lines, group * K4Block.LinesPerGroup + c / 8, row)[c % 4] >> (c & 4) & 15) - floor)
                    * factor;
            if (group == K4Block.Groups - 1)
                block++;
        }
    }

    private static void ReadK6Row(byte* panel, int row, int columns, float factor, float* result)
    {
        var block = (K6Block*)panel;
        for (int i = 0; i < columns; i += K6Block.GroupColumns)
        {
            int group = i / K6Block.GroupColumns % K6Block.Groups,
                line = group * K6Block.LinesPerGroup;
            float scale = ReadHalf(block->Factors[row]) * block->Scales[group * PanelRows + row];
            for (int c = 0; c < K6Block.GroupColumns; c++)
            {
                int lower = LineOf(block->Lines, line + c / 8, row)[c % 4] >> (c & 4) & 15,
                    upper = LineOf(block->Lines, line + 2, row)[c % 4] >> c / 4 * 2 & 3;
                result[i + c] = scale * ((lower | upper << 4) - 32) * factor;
            }

            if (group == K6Block.Groups - 1)
                block++;
        }
    }

    private static void ReadG8Row(byte* panel, int row, int columns, float factor, float* result)
    {
        var group = (G8Group*)panel;
        for (int i = 0; i < columns; i += G8Group.Columns, group++)
        {
            for (int c = 0; c < G8Group.Columns; c++)
            {
                int number = ((sbyte*)LineOf((byte*)group->Numbers, c / 4, row))[c % 4];
                result[i + c] = (group->Scales[row] * number + group->Offsets[row]) * factor;
            }
        }
    }

    private static float ReadHalf(ushort bits) => (float)BitConverter.UInt16BitsToHalf(bits);
}
