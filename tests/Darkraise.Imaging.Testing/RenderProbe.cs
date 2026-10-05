using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using EngineRect = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Imaging.Testing;

// Test-harness bridge: renders a document region through the engine compositor and copies it into a
// Verification PixelBuffer (channel order R, G, B, A), so image-comparison suites can score engine
// output. The composite lease is copied and disposed before returning; nothing stays pinned.
public static class RenderProbe
{
    public static PixelBuffer RenderRegion(
        Document document,
        EngineRect region,
        NodeId? belowNode = null,
        CancellationToken ct = default
    )
    {
        using var pin = document.PinForComposite();
        var revision = pin.Revision;
        using var lease = document.Composite.ReadCompositeRegion(
            revision,
            pin.Stamp,
            region,
            belowNode,
            0,
            ct
        );
        bool wide = lease.Format.Depth == PixelDepth.Unorm16;
        var buffer = PixelBuffer.Allocate(
            region.Width,
            region.Height,
            4,
            wide ? BitDepth.Sixteen : BitDepth.Eight
        );
        var pixels = lease.Pixels;
        int stride = lease.Stride;
        for (int y = 0; y < region.Height; y++)
        {
            int row = y * stride;
            for (int x = 0; x < region.Width; x++)
            {
                if (wide)
                {
                    int o = row + x * 8;
                    buffer.SetSample(x, y, 0, pixels[o + 4] | (pixels[o + 5] << 8)); // R
                    buffer.SetSample(x, y, 1, pixels[o + 2] | (pixels[o + 3] << 8)); // G
                    buffer.SetSample(x, y, 2, pixels[o] | (pixels[o + 1] << 8)); // B
                    buffer.SetSample(x, y, 3, pixels[o + 6] | (pixels[o + 7] << 8)); // A
                }
                else
                {
                    int o = row + x * 4;
                    buffer.SetSample(x, y, 0, pixels[o + 2]); // R
                    buffer.SetSample(x, y, 1, pixels[o + 1]); // G
                    buffer.SetSample(x, y, 2, pixels[o]); // B
                    buffer.SetSample(x, y, 3, pixels[o + 3]); // A
                }
            }
        }
        return buffer;
    }
}
