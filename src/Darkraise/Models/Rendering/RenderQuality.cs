namespace Darkraise.Models.Rendering;

/// <summary>How finely a frame is drawn: its resolution against the view's, and its samples per pixel along each axis.</summary>
/// <param name="ResolutionScale">The frame's size as a fraction of the view's; a smaller frame is shown stretched.</param>
/// <param name="Supersampling">The value for <see cref="RenderOptions.Supersampling"/>.</param>
public sealed record RenderQuality(float ResolutionScale, int Supersampling)
{
    private const long FullResolutionInMotion = 2_000_000;

    /// <summary>
    /// The quality to draw a model of <paramref name="triangles"/> with: at rest, full resolution with 2×2
    /// supersampling; in motion, full resolution up to 2,000,000 triangles and half resolution past that.
    /// </summary>
    /// <param name="triangles">The prepared model's <see cref="IPreparedModel.TriangleCount"/>.</param>
    /// <param name="cameraMoving">Whether the camera is moving, so frames must keep up.</param>
    public static RenderQuality For(long triangles, bool cameraMoving) =>
        !cameraMoving ? new(1, 2)
        : triangles > FullResolutionInMotion ? new(0.5f, 1)
        : new(1, 1);
}
