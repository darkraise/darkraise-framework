using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Editor.Ports;

/// <summary>
/// Reads one pixel layer of an open document as the host sees it on the canvas: for a host's own layer tools (a
/// filter it writes back with <c>WriteRectCommand</c>, layers turned into the parts of a 2D skeleton).
/// </summary>
public static class LayerPixels
{
    /// <summary>
    /// A pixel layer's pixels over the canvas as 8-bit straight RGBA rows, top to bottom: the layer's offset applied,
    /// what lies off the canvas cut away, what the layer does not cover transparent. Null when the surface has no
    /// engine document behind it or the layer is not a pixel layer. Reads the revision current when it starts.
    /// </summary>
    public static Task<FlattenedImage?> ReadLayerRgba8Async(
        this IDocumentSurface surface,
        LayerId id,
        CancellationToken ct = default
    ) =>
        surface is DocumentSurface engine
            ? Task.Run(() => Read(engine.Document, id, ct), ct)
            : Task.FromResult<FlattenedImage?>(null);

    private static FlattenedImage? Read(Document document, LayerId id, CancellationToken ct)
    {
        // Pinned for the read: a command publishing meanwhile must not free the tiles being read.
        using CompositePin pin = document.PinForComposite();
        if (pin.Revision.FindLayer(id) is not RasterLayer layer)
            return null;
        SizeI canvas = pin.Revision.CanvasSize;
        byte[] rgba = new byte[canvas.Width * canvas.Height * 4];
        var surface = layer.Surface;
        const int T = TileFormat.TileSize;
        int bpp = surface.Format.BytesPerPixel;
        bool wide = surface.Format.Depth == PixelDepth.Unorm16;
        if (surface.Format.Channels != TileChannels.Bgra)
            return null;
        for (int ty = 0; ty < surface.TilesY; ty++)
        {
            for (int tx = 0; tx < surface.TilesX; tx++)
            {
                ct.ThrowIfCancellationRequested();
                int x0 = tx * T + layer.Offset.X,
                    y0 = ty * T + layer.Offset.Y;
                if (x0 >= canvas.Width || y0 >= canvas.Height || x0 + T <= 0 || y0 + T <= 0)
                    continue;
                if (surface.TryGetUniform(new TileIndex(tx, ty), out ulong uniform) && uniform == 0)
                    continue;
                using var lease = surface.ReadTile(new TileIndex(tx, ty));
                ReadOnlySpan<byte> pixels = lease.Pixels;
                for (int y = 0; y < T; y++)
                {
                    int sy = ty * T + y,
                        cy = sy + layer.Offset.Y;
                    if (sy >= surface.Size.Height || (uint)cy >= (uint)canvas.Height)
                        continue;
                    for (int x = 0; x < T; x++)
                    {
                        int sx = tx * T + x,
                            cx = sx + layer.Offset.X;
                        if (sx >= surface.Size.Width || (uint)cx >= (uint)canvas.Width)
                            continue;
                        int s = (y * T + x) * bpp,
                            d = (cy * canvas.Width + cx) * 4;
                        if (wide)
                        {
                            rgba[d] = pixels[s + 5];
                            rgba[d + 1] = pixels[s + 3];
                            rgba[d + 2] = pixels[s + 1];
                            rgba[d + 3] = pixels[s + 7];
                        }
                        else
                        {
                            rgba[d] = pixels[s + 2];
                            rgba[d + 1] = pixels[s + 1];
                            rgba[d + 2] = pixels[s];
                            rgba[d + 3] = pixels[s + 3];
                        }
                    }
                }
            }
        }

        return new FlattenedImage(canvas, rgba);
    }
}
