using Darkraise.Inference.Compute;
using Darkraise.Inference.Cpu.Kernels;

namespace Darkraise.Inference.Cpu;

/// <summary>
/// The inner loops of the nodes, for one width of vectors. <see cref="ScalarKernels"/> says what each has to give: the integer
/// ones the same bits at every width, the others the same up to rounding. A kernel gives a row the same bits whatever stands
/// beside it. No pointer has to be aligned but those of panels, scales, sums and scores.
/// </summary>
internal sealed unsafe class CpuKernels
{
    /// <summary>The widest kernels that the running code can use.</summary>
    internal static CpuKernels Best => For(CpuFeatures.Best);

    /// <summary>The width that these kernels have.</summary>
    internal required CpuTier Tier { get; init; }

    /// <summary>
    /// Makes a row of numbers into bytes. Gets the numbers, their count, and room for the magnitudes and for the signs, each up
    /// to the next multiple of 64, filled up with zeros. What the signs look like is a matter between the kernels of one width;
    /// the magnitudes are the absolute values. Gives 1 over the scale, or NaN when a number is not finite.
    /// </summary>
    internal required delegate* managed<float*, int, byte*, sbyte*, float> Quantize { get; init; }

    /// <summary>
    /// The products of four quantized rows with neighbouring panels. Gets the magnitudes, the signs, the distance of two rows of
    /// each, the panels, the lines of a panel, the number of panels, room for 16 sums a panel and row, and the distance of the
    /// sums of two rows.
    /// </summary>
    internal required delegate* managed<byte*, sbyte*, int, sbyte*, int, int, int*, int, void> MultiplyFourRows { get; init; }

    /// <summary>The same for one row: magnitudes, signs, panels, the lines of a panel, the number of panels, sums.</summary>
    internal required delegate* managed<byte*, sbyte*, sbyte*, int, int, int*, void> MultiplyRow { get; init; }

    /// <summary>
    /// Makes sums into columns of the result. Gets the sums, 1 over the scale of the row, the scales of the weight, the bias or
    /// null, the activation, room for the result, and its columns. There are sums and scales for whole panels, but a bias and
    /// room for just the columns.
    /// </summary>
    internal required delegate* managed<int*, float, float*, float*, Activation, float*, int, void> FinishSums { get; init; }

    /// <summary>
    /// The products of four rows with neighbouring panels of F32. Gets the rows, their distance, the panels, the columns of a
    /// row, the number of panels, room for 16 sums a panel and row, and the distance of the sums of two rows.
    /// </summary>
    internal required delegate* managed<float*, int, float*, int, int, float*, int, void> MultiplyFourFloatRows { get; init; }

    /// <summary>The same for one row: the row, the panels, its columns, the number of panels, sums.</summary>
    internal required delegate* managed<float*, float*, int, int, float*, void> MultiplyFloatRow { get; init; }

    /// <summary>As <see cref="FinishSums"/>, for sums of F32: the sums, the bias or null, the activation, the result, its columns.</summary>
    internal required delegate* managed<float*, float*, Activation, float*, int, void> FinishFloatSums { get; init; }

    /// <summary>
    /// Makes 256 numbers of a row ready for products with blocks. Gets the numbers, and the block that is written. Gives whether
    /// all numbers were finite.
    /// </summary>
    internal required delegate* managed<float*, QuantizedBlock*, bool> QuantizeBlock { get; init; }

    /// <summary>The products with <see cref="K4Block"/>.</summary>
    internal required BlockProduct MultiplyK4 { get; init; }

    /// <summary>The products with <see cref="K6Block"/>.</summary>
    internal required BlockProduct MultiplyK6 { get; init; }

    /// <summary>The products with <see cref="G8Group"/>.</summary>
    internal required BlockProduct MultiplyG8 { get; init; }

    /// <summary>Whether every one of some numbers is finite.</summary>
    internal required delegate* managed<float*, int, bool> AreFinite { get; init; }

    /// <summary><see cref="Compute.AddNormalize"/> for one row: x, y, gamma, beta, epsilon, the result, its columns.</summary>
    internal required delegate* managed<float*, float*, float*, float*, float, float*, int, void> AddNormalize { get; init; }

    /// <summary><see cref="Compute.Normalize"/> for one width: the numbers, their weights, epsilon, the result, its columns.</summary>
    internal required delegate* managed<float*, float*, float, float*, int, void> Normalize { get; init; }

    /// <summary>The sums of two rows: both, the result, its columns.</summary>
    internal required delegate* managed<float*, float*, float*, int, void> Add { get; init; }

    /// <summary>The products of the numbers of two rows: both, the result, its columns.</summary>
    internal required delegate* managed<float*, float*, float*, int, void> Multiply { get; init; }

    /// <summary><see cref="Compute.Unary"/>: the numbers, the function, the result, its columns.</summary>
    internal required delegate* managed<float*, UnaryKind, float*, int, void> Apply { get; init; }

    /// <summary>
    /// Turns pairs of numbers: the first of each pair, whose second ones follow them, the cosines, the sines, the result, and the
    /// number of pairs.
    /// </summary>
    internal required delegate* managed<float*, float*, float*, float*, int, void> Rotate { get; init; }

    /// <summary>
    /// <see cref="Compute.Convolve"/> for one row: for each column of the weight a row, the panels of the weight, its columns, the
    /// result, and the columns of that.
    /// </summary>
    internal required delegate* managed<float**, float*, int, float*, int, void> Convolve { get; init; }

    /// <summary><see cref="Compute.DeltaRule"/> for a text and some columns of a head.</summary>
    internal required delegate* managed<DeltaRows*, void> LearnDeltas { get; init; }

    /// <summary>
    /// Takes a row out of a panel of bytes: its first 4 bytes, the columns, the scale of the row, the factor, the result.
    /// </summary>
    internal required delegate* managed<sbyte*, int, float, float, float*, void> ReadByteRow { get; init; }

    /// <summary>Takes a row out of a panel of F32: its first number, the columns, the factor, the result.</summary>
    internal required delegate* managed<float*, int, float, float*, void> ReadFloatRow { get; init; }

    /// <summary>Attention over F32 keys: scores, their softmax, and the sums of the values.</summary>
    internal required delegate* managed<AttentionRows*, void> Attend { get; init; }

    /// <summary><see cref="Attend"/> over keys and values of F16.</summary>
    internal required delegate* managed<AttentionRows*, void> AttendHalves { get; init; }

    /// <summary>Rounds numbers to F16: the numbers, the result, the count.</summary>
    internal required delegate* managed<float*, Half*, int, void> ToHalves { get; init; }

    /// <summary>
    /// The logarithm of the sum of e^x, which a score is reduced by to become a log-probability: the scores and their count. It
    /// is negative infinity when every score is.
    /// </summary>
    internal required delegate* managed<float*, int, float> LogSum { get; init; }

    /// <summary>
    /// The first score above a bound, for a search that keeps the best ones: the scores, where to start, their count and the
    /// bound. Gives the count when there is none.
    /// </summary>
    internal required delegate* managed<float*, int, int, float, int> FindAbove { get; init; }

    internal static CpuKernels Scalar { get; } =
        new()
        {
            Tier = CpuTier.Scalar,
            Quantize = &ScalarKernels.Quantize,
            MultiplyFourRows = &ScalarKernels.MultiplyFourRows,
            MultiplyRow = &ScalarKernels.MultiplyRow,
            FinishSums = &ScalarKernels.FinishSums,
            MultiplyFourFloatRows = &ScalarKernels.MultiplyFourFloatRows,
            MultiplyFloatRow = &ScalarKernels.MultiplyFloatRow,
            FinishFloatSums = &ScalarKernels.FinishFloatSums,
            QuantizeBlock = &ScalarBlockKernels.Quantize,
            MultiplyK4 = new(&ScalarBlockKernels.MultiplyFourK4Rows, &ScalarBlockKernels.MultiplyK4Row),
            MultiplyK6 = new(&ScalarBlockKernels.MultiplyFourK6Rows, &ScalarBlockKernels.MultiplyK6Row),
            MultiplyG8 = new(&ScalarBlockKernels.MultiplyFourG8Rows, &ScalarBlockKernels.MultiplyG8Row),
            AreFinite = &ScalarKernels.AreFinite,
            AddNormalize = &ScalarKernels.AddNormalize,
            Normalize = &ScalarKernels.Normalize,
            Add = &ScalarKernels.Add,
            Multiply = &ScalarKernels.Multiply,
            Apply = &ScalarKernels.Apply,
            Rotate = &ScalarKernels.Rotate,
            Convolve = &ScalarKernels.Convolve,
            LearnDeltas = &ScalarKernels.LearnDeltas,
            ReadByteRow = &ScalarKernels.ReadByteRow,
            ReadFloatRow = &ScalarKernels.ReadFloatRow,
            Attend = &ScalarKernels.Attend,
            AttendHalves = &ScalarKernels.AttendHalves,
            ToHalves = &ScalarKernels.ToHalves,
            LogSum = &ScalarKernels.LogSum,
            FindAbove = &ScalarKernels.FindAbove,
        };

    private static CpuKernels Narrow { get; } =
        new()
        {
            Tier = CpuTier.V128,
            Quantize = &ByteKernels.QuantizeV128,
            MultiplyFourRows = &ByteKernels.MultiplyFourRowsV128,
            MultiplyRow = &ByteKernels.MultiplyRowV128,
            FinishSums = &ByteKernels.FinishSumsV128,
            MultiplyFourFloatRows = &FloatKernels.MultiplyFourRowsV128,
            MultiplyFloatRow = &FloatKernels.MultiplyRowV128,
            FinishFloatSums = &FloatKernels.FinishSumsV128,
            QuantizeBlock = &BlockMath.QuantizeV128,
            MultiplyK4 = new(&K4Kernels.MultiplyFourRowsV128, &K4Kernels.MultiplyRowV128),
            MultiplyK6 = new(&K6Kernels.MultiplyFourRowsV128, &K6Kernels.MultiplyRowV128),
            MultiplyG8 = new(&G8Kernels.MultiplyFourRowsV128, &G8Kernels.MultiplyRowV128),
            AreFinite = &RowKernels.AreFiniteV128,
            AddNormalize = &RowKernels.AddNormalizeV128,
            Normalize = &RowKernels.NormalizeV128,
            Add = &RowKernels.AddV128,
            Multiply = &RowKernels.MultiplyV128,
            Apply = &RowKernels.ApplyV128,
            Rotate = &RowKernels.RotateV128,
            Convolve = &RecurrentKernels.ConvolveV128,
            LearnDeltas = &RecurrentKernels.LearnDeltasV128,
            ReadByteRow = &RowKernels.ReadByteRowV128,
            ReadFloatRow = &ScalarKernels.ReadFloatRow,
            Attend = &AttentionKernels.AttendV128,
            AttendHalves = &AttentionKernels.AttendHalvesV128,
            ToHalves = &RowKernels.ToHalvesV128,
            LogSum = &LogitKernels.LogSumV128,
            FindAbove = &LogitKernels.FindAboveV128,
        };

    private static CpuKernels Middle { get; } =
        new()
        {
            Tier = CpuTier.V256,
            Quantize = &ByteKernels.QuantizeV256,
            MultiplyFourRows = &ByteKernels.MultiplyFourRowsV256,
            MultiplyRow = &ByteKernels.MultiplyRowV256,
            FinishSums = &ByteKernels.FinishSumsV256,
            MultiplyFourFloatRows = &FloatKernels.MultiplyFourRowsV256,
            MultiplyFloatRow = &FloatKernels.MultiplyRowV256,
            FinishFloatSums = &FloatKernels.FinishSumsV256,
            QuantizeBlock = &BlockMath.QuantizeV256,
            MultiplyK4 = new(&K4Kernels.MultiplyFourRowsV256, &K4Kernels.MultiplyRowV256),
            MultiplyK6 = new(&K6Kernels.MultiplyFourRowsV256, &K6Kernels.MultiplyRowV256),
            MultiplyG8 = new(&G8Kernels.MultiplyFourRowsV256, &G8Kernels.MultiplyRowV256),
            AreFinite = &RowKernels.AreFiniteV256,
            AddNormalize = &RowKernels.AddNormalizeV256,
            Normalize = &RowKernels.NormalizeV256,
            Add = &RowKernels.AddV256,
            Multiply = &RowKernels.MultiplyV256,
            Apply = &RowKernels.ApplyV256,
            Rotate = &RowKernels.RotateV256,
            Convolve = &RecurrentKernels.ConvolveV256,
            LearnDeltas = &RecurrentKernels.LearnDeltasV256,
            ReadByteRow = &RowKernels.ReadByteRowV128,
            ReadFloatRow = &ScalarKernels.ReadFloatRow,
            Attend = &AttentionKernels.AttendV256,
            AttendHalves = &AttentionKernels.AttendHalvesV256,
            ToHalves = &RowKernels.ToHalvesV256,
            LogSum = &LogitKernels.LogSumV256,
            FindAbove = &LogitKernels.FindAboveV256,
        };

    private static CpuKernels Wide { get; } =
        new()
        {
            Tier = CpuTier.V512,
            Quantize = &ByteKernels.QuantizeV512,
            MultiplyFourRows = &ByteKernels.MultiplyFourRowsV512,
            MultiplyRow = &ByteKernels.MultiplyRowV512,
            FinishSums = &ByteKernels.FinishSumsV512,
            MultiplyFourFloatRows = &FloatKernels.MultiplyFourRowsV512,
            MultiplyFloatRow = &FloatKernels.MultiplyRowV512,
            FinishFloatSums = &FloatKernels.FinishSumsV512,
            QuantizeBlock = &BlockMath.QuantizeV512,
            MultiplyK4 = new(&K4Kernels.MultiplyFourRowsV512, &K4Kernels.MultiplyRowV512),
            MultiplyK6 = new(&K6Kernels.MultiplyFourRowsV512, &K6Kernels.MultiplyRowV512),
            MultiplyG8 = new(&G8Kernels.MultiplyFourRowsV512, &G8Kernels.MultiplyRowV512),
            AreFinite = &RowKernels.AreFiniteV512,
            AddNormalize = &RowKernels.AddNormalizeV512,
            Normalize = &RowKernels.NormalizeV512,
            Add = &RowKernels.AddV512,
            Multiply = &RowKernels.MultiplyV512,
            Apply = &RowKernels.ApplyV512,
            Rotate = &RowKernels.RotateV512,
            Convolve = &RecurrentKernels.ConvolveV512,
            LearnDeltas = &RecurrentKernels.LearnDeltasV512,
            ReadByteRow = &RowKernels.ReadByteRowV128,
            ReadFloatRow = &ScalarKernels.ReadFloatRow,
            Attend = &AttentionKernels.AttendV512,
            AttendHalves = &AttentionKernels.AttendHalvesV512,
            ToHalves = &RowKernels.ToHalvesV512,
            LogSum = &LogitKernels.LogSumV512,
            FindAbove = &LogitKernels.FindAboveV512,
        };

    /// <summary>The kernels of a width that the running code can use.</summary>
    internal static CpuKernels For(CpuTier tier) =>
        tier switch
        {
            CpuTier.V128 => Narrow,
            CpuTier.V256 => Middle,
            CpuTier.V512 => Wide,
            _ => Scalar,
        };
}

/// <summary>The products of quantized rows with neighbouring panels of one layout.</summary>
internal readonly unsafe struct BlockProduct(
    delegate* managed<QuantizedBlock*, int, byte*, int, int, float*, int, void> fourRows,
    delegate* managed<QuantizedBlock*, byte*, int, int, float*, void> row
)
{
    /// <summary>
    /// Gets the blocks of the first row, the blocks from one row to the next, the panels, the blocks of a panel, the number of
    /// panels, room for 16 sums a panel and row, and the distance of the sums of two rows.
    /// </summary>
    internal delegate* managed<QuantizedBlock*, int, byte*, int, int, float*, int, void> FourRows { get; } = fourRows;

    /// <summary>The same for one row: its blocks, the panels, the blocks of a panel, the number of panels, sums.</summary>
    internal delegate* managed<QuantizedBlock*, byte*, int, int, float*, void> Row { get; } = row;
}
