using Darkraise.Imaging.Primitives;
using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Rendering;

/// <summary>The pictures a page has shown, for the next time it shows them.</summary>
internal sealed class ImageCache
{
    private const long MaxBytes = 64L << 20;

    private readonly Dictionary<PdfStream, (PdfImage? Image, SizeI Needed)> _images = [];
    private long _bytes;

    /// <summary>Finds a picture that was read for at least as many pixels; it is null for one that cannot be read.</summary>
    internal bool TryGet(PdfStream stream, SizeI needed, out PdfImage? image)
    {
        bool isKnown = _images.TryGetValue(stream, out (PdfImage? Image, SizeI Needed) known);
        image = known.Image;
        return isKnown && (image is null || (known.Needed.Width >= needed.Width && known.Needed.Height >= needed.Height));
    }

    /// <summary>Keeps a picture, in place of what was kept of its stream.</summary>
    internal void Add(PdfStream stream, SizeI needed, PdfImage? image)
    {
        if (_images.Remove(stream, out (PdfImage? Image, SizeI Needed) before))
            _bytes -= before.Image?.Bytes ?? 0;
        long bytes = image?.Bytes ?? 0;
        if (_bytes + bytes > MaxBytes)
        {
            _images.Clear();
            _bytes = 0;
        }

        if (bytes > MaxBytes)
            return;
        _images[stream] = (image, needed);
        _bytes += bytes;
    }
}
