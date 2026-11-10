namespace Darkraise.Games.DontStarve.Anim.Export;

using System.Globalization;
using Darkraise.Games.DontStarve.Anim.Render;

/// <summary><paramref name="Left"/> and <paramref name="Top"/> are the canvas's top-left in model pixels at
/// <paramref name="Scale"/>, whole numbers held as floats.</summary>
public sealed record AnimCanvasPlan(int Width, int Height, float Scale, float Left, float Top);

public sealed class AnimExportBounds
{
    public const string NothingToExport = "Nothing to export: the chosen frames draw nothing.";
    private const int MaxEdge = 4096;

    private readonly Dictionary<Animation, AnimBoundsF[]> measured;

    private AnimExportBounds(Dictionary<Animation, AnimBoundsF[]> measured) => this.measured = measured;

    public static AnimExportBounds Measure(AnimExportScene scene, IReadOnlyList<Animation> variants, CancellationToken ct)
    {
        var measured = new Dictionary<Animation, AnimBoundsF[]>(ReferenceEqualityComparer.Instance);
        foreach (var v in variants)
        {
            if (measured.ContainsKey(v))
                continue;
            var bounds = new AnimBoundsF[v.Frames.Count];
            for (int i = 0; i < bounds.Length; i++)
            {
                ct.ThrowIfCancellationRequested();
                bounds[i] = AnimCompositor.BoundsF(
                    new AnimRenderInput
                    {
                        Animation = v,
                        Frame = i,
                        Symbols = scene.Symbols,
                        Scale = 1f,
                        HiddenSymbols = scene.HiddenSymbols,
                        HiddenLayers = scene.HiddenLayers,
                    }
                );
            }
            measured[v] = bounds;
        }
        return new AnimExportBounds(measured);
    }

    public AnimBoundsF Frame(Animation v, int frame)
    {
        if (!measured.TryGetValue(v, out var bounds))
            throw new ArgumentException("The animation was not measured.", nameof(v));
        ArgumentOutOfRangeException.ThrowIfNegative(frame);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(frame, bounds.Length);
        return bounds[frame];
    }

    public (AnimCanvasPlan? Plan, string? Refusal) Plan(Animation v, IReadOnlyList<int> frames, AnimExportSize size)
    {
        if (size.MaxDimension is { } max)
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(max, nameof(size));
        else if (!(size.Scale > 0) || float.IsPositiveInfinity(size.Scale))
            throw new ArgumentOutOfRangeException(nameof(size), size.Scale, "The scale must be a finite number above 0.");
        if (frames.Count == 0)
            throw new ArgumentException("Choose at least one frame.", nameof(frames));

        float left = float.MaxValue,
            top = float.MaxValue,
            right = float.MinValue,
            bottom = float.MinValue;
        bool any = false;
        foreach (int f in frames)
        {
            var b = Frame(v, f);
            if (b.IsEmpty)
                continue;
            any = true;
            left = Math.Min(left, b.Left);
            top = Math.Min(top, b.Top);
            right = Math.Max(right, b.Right);
            bottom = Math.Max(bottom, b.Bottom);
        }
        if (!any)
            return (null, NothingToExport);

        var union = new AnimBoundsF(left, top, right, bottom);
        float scale = size.MaxDimension is { } target ? FitScale(union, target) : size.Scale;
        var (l, t, r, btm) = Edges(union, scale);
        double width = (double)r - l,
            height = (double)btm - t;
        if (width > MaxEdge || height > MaxEdge)
            return (
                null,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The export would be {width:N0} × {height:N0} pixels; the largest edge allowed is 4,096. Lower the scale."
                )
            );
        return (new AnimCanvasPlan((int)width, (int)height, scale, l, t), null);
    }

    // The compositor scales each vertex in float after the matrix, and a float product is monotonic, so scaling the
    // scale-1 extremes the same way gives the very floats it floors and ceils: every frame fits at a whole-pixel offset.
    private static (float Left, float Top, float Right, float Bottom) Edges(AnimBoundsF union, float scale) =>
        (
            MathF.Floor(union.Left * scale),
            MathF.Floor(union.Top * scale),
            MathF.Ceiling(union.Right * scale),
            MathF.Ceiling(union.Bottom * scale)
        );

    private static float FitScale(AnimBoundsF union, int target)
    {
        double longEdge = Math.Max((double)union.Right - union.Left, (double)union.Bottom - union.Top);
        float scale = (float)(target / longEdge);
        while (true)
        {
            var (l, t, r, b) = Edges(union, scale);
            if (Math.Max((double)r - l, (double)b - t) <= target)
                return scale;
            float next = scale - MathF.Min(1e-4f, scale * 0.01f);
            // From a scale of 2,048 a 1e-4 step is below half a float ulp and would leave the scale unchanged.
            if (!(next < scale))
                next = MathF.BitDecrement(scale);
            // No positive scale fits (a 1-pixel target for a union across a pixel edge): keep the smallest one reached.
            if (!(next > 0))
                return scale;
            scale = next;
        }
    }
}
