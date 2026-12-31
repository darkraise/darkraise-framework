using Darkraise.Imaging.Codecs.Heic.Hevc.Syntax;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;

// The state one picture's stages share. Width and Height are the input's rounded up to a multiple of eight, as
// pic_width_in_luma_samples holds them; Source is the input with the last column and row it holds repeated up to them.
// Everything is allocated by the constructor, about 9.5 bytes a luma sample at 4:2:0, each array through
// AllocationHook.Allocate with its count computed as a long, so a test sees a request before it is made.
internal sealed class HevcEncoderPicture
{
    internal HevcEncoderPicture(HevcEncoderInput input, HevcEncoderSettings settings)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(settings);
        Settings = settings;
        Width = (input.Width + 7) & ~7;
        Height = (input.Height + 7) & ~7;
        HasChroma = input.Cb is not null;
        WidthInCtus = (Width + HevcCtu.Size - 1) / HevcCtu.Size;
        HeightInCtus = (Height + HevcCtu.Size - 1) / HevcCtu.Size;

        Source = AllocatePlanes();
        Unfiltered = AllocatePlanes();
        Deblocked = AllocatePlanes();
        Cells = AllocationHook.Allocate<HevcCell>((long)(Width / 4) * (Height / 4));
        Sao = AllocationHook.Allocate<HevcSaoParameters>((long)WidthInCtus * HeightInCtus * 3);

        Load(input);
    }

    internal HevcEncoderSettings Settings { get; }

    internal int Width { get; }

    internal int Height { get; }

    internal bool HasChroma { get; }

    internal int WidthInCtus { get; }

    internal int HeightInCtus { get; }

    // By component: one plane at 4:0:0, three at 4:2:0. The stride is Width for luma and Width / 2 for chroma.
    internal ushort[][] Source { get; }

    // The reconstruction before any loop filter, which is what intra prediction reads. The CTU search writes its CTU.
    internal ushort[][] Unfiltered { get; }

    // The reconstruction as the deblocking filter leaves it, for the SAO search alone, which writes it. After the last CTU
    // it is wholly deblocked. No stage applies SAO, because nothing in an intra picture reads the result: a decoder's
    // picture is this one with Sao applied.
    internal ushort[][] Deblocked { get; }

    // One cell per 4x4 luma unit in raster order, Width / 4 a row. The CTU search writes its CTU's.
    internal HevcCell[] Cells { get; }

    // Three per CTU (Y, Cb, Cr) in raster order. The SAO search writes its CTU's.
    internal HevcSaoParameters[] Sao { get; }

    // Puts a picture of the constructor's size and chroma format into Source.
    internal void Load(HevcEncoderInput input)
    {
        CopyPlane(input.Y.AsSpan(input.YOffset), input.YStride, input.SourceWidth, input.SourceHeight, Source[0], Width);
        if (input is not { Cb: { } cb, Cr: { } cr })
            return;
        int width = input.SourceWidth / 2;
        int height = input.SourceHeight / 2;
        CopyPlane(cb.AsSpan(input.ChromaOffset), input.ChromaStride, width, height, Source[1], Width / 2);
        CopyPlane(cr.AsSpan(input.ChromaOffset), input.ChromaStride, width, height, Source[2], Width / 2);
    }

    // The cell of the luma sample at (x, y).
    internal ref HevcCell CellAt(int x, int y) => ref Cells[((y >> 2) * (Width >> 2)) + (x >> 2)];

    private ushort[][] AllocatePlanes()
    {
        long luma = (long)Width * Height;
        return HasChroma ? [Allocate(luma), Allocate(luma / 4), Allocate(luma / 4)] : [Allocate(luma)];

        static ushort[] Allocate(long samples) => AllocationHook.Allocate<ushort>(samples);
    }

    private static void CopyPlane(ReadOnlySpan<ushort> from, int fromStride, int width, int height, Span<ushort> to, int stride)
    {
        for (int y = 0; y < height; y++)
        {
            Span<ushort> row = to.Slice(y * stride, stride);
            from.Slice(y * fromStride, width).CopyTo(row);
            row[width..].Fill(row[width - 1]);
        }

        ReadOnlySpan<ushort> last = to.Slice((height - 1) * stride, stride);
        for (int at = height * stride; at < to.Length; at += stride)
            last.CopyTo(to[at..]);
    }
}
