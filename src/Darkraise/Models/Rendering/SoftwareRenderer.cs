using Darkraise.Imaging.Pixels;

namespace Darkraise.Models.Rendering;

/// <summary>The portable renderer: draws on the CPU, with no window and no GPU.</summary>
public sealed class SoftwareRenderer : IModelRenderer
{
    /// <summary>The most triangles a prepared scene may draw, each instance counted; a larger one is refused.</summary>
    public long MaxTriangles { get; init; } = 16_777_216;

    /// <inheritdoc/>
    /// <exception cref="ModelLimitExceededException">The scene draws more than <see cref="MaxTriangles"/> triangles.</exception>
    public IPreparedModel Prepare(Model model, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(model);
        return SoftwareScene.Build(model, MaxTriangles, cancellationToken);
    }

    /// <inheritdoc/>
    public void Render(IPreparedModel model, ModelCamera camera, PixelBuffer target, RenderOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(camera);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(options);
        if (model is not SoftwareScene)
            throw new ArgumentException("The model was prepared by another renderer.", nameof(model));
        if (target.Format != PixelFormat.Bgra8)
            throw new ArgumentException("The target must be Bgra8.", nameof(target));

        RenderColor background = options.Background;
        for (int y = 0; y < target.Height; y++)
        {
            Span<byte> row = target.GetRow(0, y);
            for (int x = 0; x < target.Width; x++)
            {
                row[(x * 4) + 0] = background.B;
                row[(x * 4) + 1] = background.G;
                row[(x * 4) + 2] = background.R;
                row[(x * 4) + 3] = background.A;
            }
        }
    }
}
