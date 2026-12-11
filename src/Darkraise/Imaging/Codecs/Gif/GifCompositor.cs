using System.Runtime.InteropServices;

namespace Darkraise.Imaging.Codecs.Gif;

// Owns the Rgba8 canvas and the one copy a restore-to-previous frame needs. Before frame i, Prepare applies frame i - 1's
// disposal (spec §3 Compositing, Decision 7 rows (a) and (b)): 2 clears the region to (0, 0, 0, 0) (A32), 3 and 4 (read
// as 3) restore the copy Save took before that frame was drawn, frame 0 included; 0, 1 and 5-7 leave the canvas.
internal sealed class GifCompositor(GifFile file, byte[] canvas, byte[]? copy, CancellationToken cancellationToken)
{
    private const int RowCheckInterval = 256;
    private const int Background = 2;
    private const int Previous = 3;
    private const int PreviousQuirk = 4;

    public byte[] Canvas { get; } = canvas;

    public void Prepare(int index)
    {
        GifCheckpoints.Check(GifCheckpoint.Frame, index, cancellationToken);
        if (index == 0)
            return;
        GifFrameRecord last = file.Frames[index - 1];
        if (last.Disposal == Background)
            Apply(last, restore: false);
        else if (IsPrevious(last))
            Apply(last, restore: true);
    }

    public void Save(int index)
    {
        GifFrameRecord frame = file.Frames[index];
        if (!IsPrevious(frame) || copy is null)
            return;
        (int x, int y, int width, int height) = Clip(frame);
        Span<uint> pixels = MemoryMarshal.Cast<byte, uint>(Canvas.AsSpan());
        Span<uint> saved = MemoryMarshal.Cast<byte, uint>(copy.AsSpan());
        for (int row = 0; row < height; row++)
            pixels.Slice((y + row) * file.CanvasWidth + x, width).CopyTo(saved.Slice(row * width, width));
    }

    // The largest region a restore-to-previous frame among frames 0..last needs copied, in bytes.
    public static long CopyBytes(GifFile file, int last)
    {
        long largest = 0;
        for (int i = 0; i <= last; i++)
        {
            GifFrameRecord frame = file.Frames[i];
            if (IsPrevious(frame))
            {
                (_, _, int width, int height) = Clip(file, frame);
                largest = Math.Max(largest, (long)width * height * 4);
            }
        }
        return largest;
    }

    private void Apply(GifFrameRecord frame, bool restore)
    {
        (int x, int y, int width, int height) = Clip(frame);
        Span<uint> pixels = MemoryMarshal.Cast<byte, uint>(Canvas.AsSpan());
        ReadOnlySpan<uint> saved = copy is null ? default : MemoryMarshal.Cast<byte, uint>(copy.AsSpan());
        for (int row = 0; row < height; row++)
        {
            if (row % RowCheckInterval == 0)
                GifCheckpoints.Check(GifCheckpoint.Disposal, row, cancellationToken);
            Span<uint> target = pixels.Slice((y + row) * file.CanvasWidth + x, width);
            if (restore)
                saved.Slice(row * width, width).CopyTo(target);
            else
                target.Clear();
        }
    }

    private static bool IsPrevious(GifFrameRecord frame) => frame.Disposal is Previous or PreviousQuirk;

    private (int X, int Y, int Width, int Height) Clip(GifFrameRecord frame) => Clip(file, frame);

    private static (int X, int Y, int Width, int Height) Clip(GifFile file, GifFrameRecord frame)
    {
        int width = Math.Max(0, Math.Min(frame.Width, file.CanvasWidth - frame.X));
        int height = Math.Max(0, Math.Min(frame.Height, file.CanvasHeight - frame.Y));
        return width == 0 || height == 0 ? (0, 0, 0, 0) : (frame.X, frame.Y, width, height);
    }
}
