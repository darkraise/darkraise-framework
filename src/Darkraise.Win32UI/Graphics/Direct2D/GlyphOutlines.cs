namespace Darkraise.Win32UI.Graphics.Direct2D;

using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Darkraise.Text.Fonts;

// The outlines of a glyph run's draw batches, by batch index, each made on first use and held for the run's lifetime.
internal sealed class GlyphOutlines : IDisposable
{
    private readonly Dictionary<int, ID2D1PathGeometry> _geometries = [];

    internal ID2D1PathGeometry Of(int index, GlyphDrawBatch batch, GlyphPlacement placement, GlyphRunData run)
    {
        if (!_geometries.TryGetValue(index, out var geometry))
            _geometries[index] = geometry = OutlineOf(batch, placement, run);
        return geometry;
    }

    public void Dispose()
    {
        foreach (var geometry in _geometries.Values)
        {
            ID2D1PathGeometry? held = geometry;
            ComHelper.Release(ref held);
        }
        _geometries.Clear();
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
            Write(batch, placement, run, sinkPointer);
            Marshal.ThrowExceptionForHR(sink.Close());
            return geometry;
        }
        finally
        {
            ComInterfaceMarshaller<ID2D1GeometrySink>.Free(sinkPointer);
            ComHelper.Release(ref sink);
        }
    }

    // Writes a text's outlines from the start of its baseline, with y pointing down. A colour glyph has its plain outline.
    internal static unsafe void Write(ShapedText text, IGlyphOutlineSink sink)
    {
        foreach (GlyphDrawBatch batch in text.DrawBatches)
        {
            GlyphPlacement placement = text.Placements[batch.PlacementIndex];
            if (placement.IsHidden)
                continue;
            GlyphRunData run = text.Runs[placement.RunIndex];
            var receiver = new OutlineReceiver(
                sink,
                placement.ScaleX,
                placement.DestinationX + (placement.BaselineX - placement.NaturalLeft) * placement.ScaleX,
                run.Y - text.Ascent
            );
            void* pointer = ComInterfaceMarshaller<IOutlineReceiver>.ConvertToUnmanaged(receiver);
            try
            {
                Write(batch, placement, run, pointer);
            }
            finally
            {
                ComInterfaceMarshaller<IOutlineReceiver>.Free(pointer);
            }
        }
    }

    // A batch's outlines written to an ID2D1SimplifiedGeometrySink, which it leaves open.
    internal static unsafe void Write(GlyphDrawBatch batch, GlyphPlacement placement, GlyphRunData run, void* sinkPointer)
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
    }
}
