using System.Numerics;
using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Content;

/// <summary>What pages do with matrices.</summary>
internal static class PdfMatrix
{
    /// <summary>A matrix of a file; null when the array is not one.</summary>
    internal static Matrix3x2? Read(PdfArray? array)
    {
        if (array is not { Count: 6 })
            return null;
        return new Matrix3x2(Get(0), Get(1), Get(2), Get(3), Get(4), Get(5));

        float Get(int index) => (float)((array[index] as PdfNumber)?.Value ?? 0);
    }

    /// <summary>How long a line of length 1 to the right becomes.</summary>
    internal static float GetHorizontalScale(in Matrix3x2 matrix) => float.Hypot(matrix.M11, matrix.M12);

    /// <summary>How long a line of length 1 upwards becomes.</summary>
    internal static float GetVerticalScale(in Matrix3x2 matrix) => float.Hypot(matrix.M21, matrix.M22);

    /// <summary>How long a line of any direction becomes, about.</summary>
    internal static float GetScale(in Matrix3x2 matrix) => (GetHorizontalScale(matrix) + GetVerticalScale(matrix)) / 2;
}
