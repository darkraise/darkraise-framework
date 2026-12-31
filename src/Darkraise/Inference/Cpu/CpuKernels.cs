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

    /// <summary>Whether every one of some numbers is finite.</summary>
    internal required delegate* managed<float*, int, bool> AreFinite { get; init; }

    /// <summary><see cref="Compute.AddNormalize"/> for one row: x, y, gamma, beta, epsilon, the result, its columns.</summary>
    internal required delegate* managed<float*, float*, float*, float*, float, float*, int, void> AddNormalize { get; init; }

    /// <summary>The sums of two rows: both, the result, its columns.</summary>
    internal required delegate* managed<float*, float*, float*, int, void> Add { get; init; }

    /// <summary>
    /// Takes a row out of a panel of bytes: its first 4 bytes, the columns, the scale of the row, the factor, the result.
    /// </summary>
    internal required delegate* managed<sbyte*, int, float, float, float*, void> ReadByteRow { get; init; }

    /// <summary>Takes a row out of a panel of F32: its first number, the columns, the factor, the result.</summary>
    internal required delegate* managed<float*, int, float, float*, void> ReadFloatRow { get; init; }

    /// <summary>
    /// One head of one query row over F32 keys. Gets the query, the keys and the values at the columns of the head and at the
    /// first row, the distance of two rows of keys and of values, the numbers of the rows or null when they follow each other,
    /// their count, the width of the head, the scale, room for a score of each row up to the next multiple of 16, and the
    /// result.
    /// </summary>
    internal required delegate* managed<
        float*,
        void*,
        void*,
        int,
        int,
        int*,
        int,
        int,
        float,
        float*,
        float*,
        void> Attend { get; init; }

    /// <summary><see cref="Attend"/> over keys and values of F16.</summary>
    internal required delegate* managed<
        float*,
        void*,
        void*,
        int,
        int,
        int*,
        int,
        int,
        float,
        float*,
        float*,
        void> AttendHalves { get; init; }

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
            AreFinite = &ScalarKernels.AreFinite,
            AddNormalize = &ScalarKernels.AddNormalize,
            Add = &ScalarKernels.Add,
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
            AreFinite = &RowKernels.AreFiniteV128,
            AddNormalize = &RowKernels.AddNormalizeV128,
            Add = &RowKernels.AddV128,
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
            AreFinite = &RowKernels.AreFiniteV256,
            AddNormalize = &RowKernels.AddNormalizeV256,
            Add = &RowKernels.AddV256,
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
            AreFinite = &RowKernels.AreFiniteV512,
            AddNormalize = &RowKernels.AddNormalizeV512,
            Add = &RowKernels.AddV512,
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
