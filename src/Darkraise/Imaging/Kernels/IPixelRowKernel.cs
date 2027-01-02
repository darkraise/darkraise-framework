namespace Darkraise.Imaging.Kernels;

internal readonly record struct NoArgs;

internal interface IPixelRowKernel<TArgs>
    where TArgs : struct
{
    static abstract void ProcessRow(ReadOnlySpan<byte> src, Span<byte> dst, in TArgs args);
    static abstract void ProcessRowV128(ReadOnlySpan<byte> src, Span<byte> dst, in TArgs args);
    static abstract void ProcessRowV256(ReadOnlySpan<byte> src, Span<byte> dst, in TArgs args);
    static virtual bool HasV128 => false;
    static virtual bool HasV256 => false;
}
