using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Video;

/// <summary>What the kernels of the decoders do with vectors of samples and .NET has no name for.</summary>
internal static class SampleVectors
{
    /// <summary>Takes the lower halves of two vectors by turns.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Vector128<ushort> ZipLower(Vector128<ushort> a, Vector128<ushort> b) =>
        SimdOps.ZipLower(a.AsInt16(), b.AsInt16()).AsUInt16();

    /// <summary>Takes the upper halves of two vectors by turns.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Vector128<ushort> ZipUpper(Vector128<ushort> a, Vector128<ushort> b) =>
        SimdOps.ZipUpper(a.AsInt16(), b.AsInt16()).AsUInt16();

    /// <summary>Exchanges the rows and columns of 8 x 8 samples.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void Transpose(Span<Vector128<ushort>> rows)
    {
        rows = rows[..8];
        (Vector128<ushort> a, Vector128<ushort> b) = Zip(rows[0], rows[4]);
        (Vector128<ushort> c, Vector128<ushort> d) = Zip(rows[1], rows[5]);
        (Vector128<ushort> e, Vector128<ushort> f) = Zip(rows[2], rows[6]);
        (Vector128<ushort> g, Vector128<ushort> h) = Zip(rows[3], rows[7]);
        (a, e) = Zip(a, e);
        (c, g) = Zip(c, g);
        (b, f) = Zip(b, f);
        (d, h) = Zip(d, h);
        (rows[0], rows[1]) = Zip(a, c);
        (rows[2], rows[3]) = Zip(e, g);
        (rows[4], rows[5]) = Zip(b, d);
        (rows[6], rows[7]) = Zip(f, h);

        static (Vector128<ushort>, Vector128<ushort>) Zip(Vector128<ushort> a, Vector128<ushort> b) =>
            (ZipLower(a, b), ZipUpper(a, b));
    }
}
