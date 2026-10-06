using Darkraise.Imaging.Documents;

namespace Darkraise.Imaging.Editor.Testing.Fakes;

/// <summary>
/// Always non-throwing and immediately completing by default, so it is safe as
/// <see cref="FakeDocumentSurface"/>'s inert default for tests that never touch thumbnails at all —
/// nothing here schedules real background work; the queue built around it is the thing that owns
/// timing. Content is derived from the id and the lane rather than fixed, so a test does not have to
/// configure anything to catch a bitmap landing on the wrong row, or a mask lane answered from the
/// layer's own render.
/// </summary>
public sealed class FakeThumbnailRenderer : ILayerThumbnailRenderer
{
    public List<LayerId> Calls { get; } = [];
    public List<LayerId> MaskCalls { get; } = [];

    /// <summary>Models the layer having vanished mid-render (LayerThumbnailQueue.FailureCount's own case).</summary>
    public bool ThrowUnknownLayer { get; set; }

    public ValueTask<ThumbnailBitmap> RenderLayerThumbnailAsync(
        LayerId id,
        int maxSize,
        CancellationToken ct
    )
    {
        Calls.Add(id);
        if (ThrowUnknownLayer)
            throw new InvalidLayerOperationException(
                LayerOperationError.UnknownLayer,
                $"No layer {id.Value}"
            );
        return new ValueTask<ThumbnailBitmap>(Bitmap(id, mask: false));
    }

    public ValueTask<ThumbnailBitmap> RenderMaskThumbnailAsync(
        LayerId id,
        int maxSize,
        CancellationToken ct
    )
    {
        MaskCalls.Add(id);
        return new ValueTask<ThumbnailBitmap>(Bitmap(id, mask: true));
    }

    /// <summary>[id, lane marker, 0, 255] — distinct across every id and between the two lanes.</summary>
    public static ThumbnailBitmap Bitmap(LayerId id, bool mask) =>
        new()
        {
            Width = 1,
            Height = 1,
            Bgra = new byte[] { (byte)id.Value, (byte)(mask ? 200 : 100), 0, 255 },
            HasContent = true,
        };
}
