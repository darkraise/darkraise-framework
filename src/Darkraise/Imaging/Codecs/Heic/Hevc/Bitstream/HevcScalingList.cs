namespace Darkraise.Imaging.Codecs.Heic.Hevc.Bitstream;

// scaling_list_data(), 7.3.4 and 7.4.5: per sizeId (4x4 to 32x32) and matrixId, the coded list in up-right diagonal
// order, or null for the default list of Tables 7-5 and 7-6, and the DC value of the 16x16 and 32x32 lists. The
// 32x32 size has matrixIds 0 and 3 only (4:2:0 and 4:0:0).
internal sealed class HevcScalingList
{
    internal const int Sizes = 4;
    internal const int Matrices = 6;
    internal const int DefaultDc = 16;

    private readonly int[]?[] _coefficients = new int[Sizes * Matrices][];
    private readonly int[] _dc = new int[Sizes * Matrices];

    // The matrixId whose default list stands for a list without coefficients: its own, or that of the list it predicts from.
    private readonly int[] _defaults = [.. Enumerable.Range(0, Sizes * Matrices).Select(index => index % Matrices)];

    private HevcScalingList() { }

    // Null when the list is the default one.
    internal int[]? Coefficients(int sizeId, int matrixId) => _coefficients[(sizeId * Matrices) + matrixId];

    internal int DefaultOf(int sizeId, int matrixId) => _defaults[(sizeId * Matrices) + matrixId];

    internal int Dc(int sizeId, int matrixId) => _dc[(sizeId * Matrices) + matrixId];

    // sps_infer_scaling_list: every list default.
    internal static HevcScalingList Default()
    {
        var list = new HevcScalingList();
        Array.Fill(list._dc, DefaultDc);
        return list;
    }

    internal static HevcScalingList Read(ref HevcBitReader reader)
    {
        var list = new HevcScalingList();
        for (int sizeId = 0; sizeId < Sizes; sizeId++)
        {
            int step = sizeId == 3 ? 3 : 1;
            for (int matrixId = 0; matrixId < Matrices; matrixId += step)
            {
                int index = (sizeId * Matrices) + matrixId;
                if (!reader.Flag("scaling_list_pred_mode_flag"))
                {
                    uint delta = reader.Ue("scaling_list_pred_matrix_id_delta");
                    if (delta > (uint)(matrixId / step))
                        throw new MalformedFileException("An HEVC scaling list predicts from a list after its own.");
                    if (delta == 0)
                    {
                        list._dc[index] = DefaultDc;
                    }
                    else
                    {
                        int reference = index - ((int)delta * step);
                        list._coefficients[index] = list._coefficients[reference];
                        list._dc[index] = list._dc[reference];
                        list._defaults[index] = list._defaults[reference];
                    }

                    continue;
                }

                int next = 8;
                int count = Math.Min(64, 1 << (4 + (sizeId << 1)));
                list._dc[index] = DefaultDc;
                if (sizeId > 1)
                {
                    int dc = reader.Se("scaling_list_dc_coef_minus8");
                    if (dc is < -7 or > 247)
                        throw new MalformedFileException(
                            "An HEVC scaling list's scaling_list_dc_coef_minus8 is outside -7 to 247."
                        );
                    next = dc + 8;
                    list._dc[index] = next;
                }

                var coefficients = new int[count];
                for (int i = 0; i < count; i++)
                {
                    int delta = reader.Se("scaling_list_delta_coef");
                    if (delta is < -128 or > 127)
                        throw new MalformedFileException(
                            "An HEVC scaling list's scaling_list_delta_coef is outside -128 to 127."
                        );
                    next = (next + delta + 256) % 256;
                    coefficients[i] = next;
                }

                list._coefficients[index] = coefficients;
            }
        }

        return list;
    }
}
