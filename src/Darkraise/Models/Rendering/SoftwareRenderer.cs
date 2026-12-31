using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Models.Rendering;

/// <summary>The portable renderer: draws on the CPU, with no window and no GPU.</summary>
public sealed class SoftwareRenderer : IModelRenderer
{
    /// <summary>The most triangles a prepared scene may draw, each instance counted; a larger one is refused.</summary>
    public long MaxTriangles { get; init; } = 16_777_216;

    /// <summary>The lights, in view space; tests replace the default rig.</summary>
    internal LightRig Rig { get; init; } = LightRig.Default;

    /// <summary>The codecs that decode texture images.</summary>
    public CodecRegistry Codecs { get; init; } = CodecRegistry.CreateDefault();

    /// <summary>The limits each texture image is decoded under; an image past them is drawn without, and reported.</summary>
    public DecodeLimits TextureLimits { get; init; } = PictureLimits;

    /// <summary>The usual <see cref="TextureLimits"/>.</summary>
    internal static DecodeLimits PictureLimits =>
        DecodeLimits.Default with
        {
            MaxWidth = 16_384,
            MaxHeight = 16_384,
            MaxPixels = 67_108_864,
        };

    /// <inheritdoc/>
    /// <exception cref="ModelLimitExceededException">The scene draws more than <see cref="MaxTriangles"/> triangles.</exception>
    public IPreparedModel Prepare(Model model, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(model);
        return SoftwareScene.Build(model, MaxTriangles, Codecs, TextureLimits, cancellationToken);
    }

    /// <inheritdoc/>
    public void Render(
        IPreparedModel model,
        ModelCamera camera,
        PixelBuffer target,
        RenderOptions options,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(camera);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(options);
        if (model is not SoftwareScene)
            throw new ArgumentException("The model was prepared by another renderer.", nameof(model));
        if (target.Format != PixelFormat.Bgra8)
            throw new ArgumentException("The target must be Bgra8.", nameof(target));
        if (options.Supersampling is not (1 or 2 or 4))
            throw new ArgumentOutOfRangeException(nameof(options), options.Supersampling, "Supersampling must be 1, 2 or 4.");

        SoftwareFrame.Render((SoftwareScene)model, camera, target, options, Rig, cancellationToken);
    }
}
