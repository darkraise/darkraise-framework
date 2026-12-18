namespace Darkraise.Win32UI.Graphics.Direct2D;

using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

// The outlines of a shaped text's draw batches, each made on first use and held for the text's lifetime.
internal sealed class GlyphOutlines(int batches) : IDisposable
{
    private readonly ID2D1PathGeometry?[] _geometries = new ID2D1PathGeometry?[batches];

    internal ID2D1PathGeometry Of(int index, GlyphDrawBatch batch, GlyphPlacement placement, GlyphRunData run) =>
        _geometries[index] ??= OutlineOf(batch, placement, run);

    public void Dispose()
    {
        for (int i = 0; i < _geometries.Length; i++)
            ComHelper.Release(ref _geometries[i]);
    }

    // A batch's glyph outlines, from the baseline's start.
    private static unsafe ID2D1PathGeometry OutlineOf(GlyphDrawBatch batch, GlyphPlacement placement, GlyphRunData run)
    {
        Marshal.ThrowExceptionForHR(D2DFactoryManager.D2DFactory.CreatePathGeometry(out var geometry));
        Marshal.ThrowExceptionForHR(geometry.Open(out var opened));
        ID2D1GeometrySink? sink = opened;
        void* sinkPointer = ComInterfaceMarshaller<ID2D1GeometrySink>.ConvertToUnmanaged(sink);
        try
        {
            fixed (ushort* indices = run.Indices)
            fixed (float* advances = batch.Advances ?? run.Advances)
            fixed (DWRITE_GLYPH_OFFSET* offsets = run.Offsets)
            {
                // IDWriteFontFace::GetGlyphRunOutline is slot 14; its sink is ID2D1SimplifiedGeometrySink.
                var table = *(void***)run.FontFace;
                var outline = (delegate* unmanaged[Stdcall]<
                    IntPtr,
                    float,
                    ushort*,
                    float*,
                    DWRITE_GLYPH_OFFSET*,
                    uint,
                    int,
                    int,
                    void*,
                    int>)
                    table[14];
                Marshal.ThrowExceptionForHR(
                    outline(
                        run.FontFace,
                        run.EmSize,
                        indices + placement.GlyphStart,
                        advances + (batch.Advances is null ? placement.GlyphStart : 0),
                        offsets + placement.GlyphStart,
                        (uint)batch.GlyphCount,
                        0,
                        (int)(run.BidiLevel & 1),
                        sinkPointer
                    )
                );
            }
            Marshal.ThrowExceptionForHR(sink.Close());
            return geometry;
        }
        finally
        {
            ComInterfaceMarshaller<ID2D1GeometrySink>.Free(sinkPointer);
            ComHelper.Release(ref sink);
        }
    }
}
