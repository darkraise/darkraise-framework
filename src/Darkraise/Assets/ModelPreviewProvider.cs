using Darkraise.Imaging.Pixels;
using Darkraise.Models;
using Darkraise.Models.Rendering;

namespace Darkraise.Assets;

/// <summary>
/// Previews models: reads the file, frames the model square and renders it shaded on a transparent background with
/// 2×2 supersampling, no grid. The preview is always <c>maxDimension</c> square, since a model has no size of its own.
/// </summary>
/// <param name="readers">The readers; <see cref="ModelReaderRegistry.CreateDefault"/> when null.</param>
/// <param name="renderer">The renderer; a <see cref="SoftwareRenderer"/> when null.</param>
public sealed class ModelPreviewProvider(ModelReaderRegistry? readers = null, IModelRenderer? renderer = null)
    : IAssetPreviewProvider
{
    private readonly ModelReaderRegistry _readers = readers ?? ModelReaderRegistry.CreateDefault();
    private readonly IModelRenderer _renderer = renderer ?? new SoftwareRenderer();

    /// <inheritdoc/>
    public bool CanPreview(AssetEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return entry.Kind == AssetKind.Model;
    }

    /// <inheritdoc/>
    /// <exception cref="Darkraise.Imaging.UnsupportedFormatException">No reader recognises the file.</exception>
    /// <exception cref="ModelLimitExceededException">The model is larger than the reader or the renderer allows.</exception>
    public PixelBuffer CreatePreview(AssetEntry entry, int maxDimension, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxDimension);
        cancellationToken.ThrowIfCancellationRequested();

        Model model = _readers.ReadFile(entry.Path, cancellationToken: cancellationToken);
        using IPreparedModel prepared = _renderer.Prepare(model, cancellationToken);
        using PixelBuffer straight = PixelBuffer.Allocate(maxDimension, maxDimension, PixelFormat.Bgra8);
        _renderer.Render(
            prepared,
            ModelCamera.Frame(prepared.Bounds, aspect: 1),
            straight,
            new RenderOptions { Supersampling = 2 },
            cancellationToken
        );
        return Premultiply(straight);
    }

    internal static PixelBuffer Premultiply(PixelBuffer straight)
    {
        PixelBuffer result = PixelBuffer.Allocate(straight.Width, straight.Height, AssetPreview.Format);
        for (int y = 0; y < straight.Height; y++)
        {
            ReadOnlySpan<byte> source = straight.GetRow(0, y);
            Span<byte> target = result.GetRow(0, y);
            for (int i = 0; i < source.Length; i += 4)
            {
                int alpha = source[i + 3];
                target[i] = (byte)(((source[i] * alpha) + 127) / 255);
                target[i + 1] = (byte)(((source[i + 1] * alpha) + 127) / 255);
                target[i + 2] = (byte)(((source[i + 2] * alpha) + 127) / 255);
                target[i + 3] = (byte)alpha;
            }
        }

        return result;
    }
}
