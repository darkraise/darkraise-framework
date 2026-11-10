namespace Darkraise.Games.DontStarve.Anim.Export;

using Darkraise.Games.DontStarve.Anim.Render;
using Darkraise.Imaging.Primitives;

/// <summary><paramref name="Frame"/> is the 0-based index into the animation's frames; <paramref name="BgraStraight"/>
/// is the plan's whole canvas.</summary>
public sealed record AnimExportFrame(int Frame, byte[] BgraStraight, int Misses);

public static class AnimExportRenderer
{
    public static IEnumerable<AnimExportFrame> Frames(
        AnimExportScene scene,
        Animation v,
        IReadOnlyList<int> frames,
        AnimCanvasPlan plan,
        Bgr? background,
        CancellationToken ct
    )
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(v);
        ArgumentNullException.ThrowIfNull(frames);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentOutOfRangeException.ThrowIfNegative(plan.Width, nameof(plan));
        ArgumentOutOfRangeException.ThrowIfNegative(plan.Height, nameof(plan));
        foreach (int f in frames)
            if (f < 0 || f >= v.Frames.Count)
                throw new ArgumentOutOfRangeException(nameof(frames), f, "A frame index is outside the animation.");
        return Render(scene, v, frames, plan, background, ct);
    }

    private static IEnumerable<AnimExportFrame> Render(
        AnimExportScene scene,
        Animation v,
        IReadOnlyList<int> frames,
        AnimCanvasPlan plan,
        Bgr? background,
        CancellationToken ct
    )
    {
        int w = plan.Width,
            h = plan.Height,
            left = (int)plan.Left,
            top = (int)plan.Top;
        // Only a background needs the premultiplied canvas; without one each render goes straight to its output.
        var canvas = background is null ? null : new byte[w * h * 4];
        // One accumulator for the whole run: the shared pool would round each size up and keep it.
        var accumulator = new AnimAccumulator();
        foreach (int index in frames)
        {
            ct.ThrowIfCancellationRequested();
            var render = Compose(scene, v, index, plan, accumulator, ct);
            int dx = -render.OriginX - left,
                dy = -render.OriginY - top;
            var straight = new byte[w * h * 4];
            if (canvas is not null)
            {
                Array.Clear(canvas);
                Place(render, canvas, w, h, dx, dy, toStraight: false);
                Fill(canvas, background!.Value);
                ToStraight(canvas, straight);
            }
            else
                Place(render, straight, w, h, dx, dy, toStraight: true);
            yield return new AnimExportFrame(index, straight, render.Misses.Count);
        }
    }

    /// <summary>The pixels <see cref="Frames"/> would draw for frame <paramref name="frame"/>, cut to the smallest rectangle
    /// of the plan's canvas that holds every pixel with alpha above 0; null when the frame draws nothing there. Allocates
    /// only that rectangle, so a layer of a large canvas costs its own size and not the canvas's.</summary>
    public static (RectI Bounds, byte[] BgraStraight)? FrameCropped(
        AnimExportScene scene,
        Animation v,
        int frame,
        AnimCanvasPlan plan,
        CancellationToken ct
    )
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(v);
        ArgumentNullException.ThrowIfNull(plan);
        if (frame < 0 || frame >= v.Frames.Count)
            throw new ArgumentOutOfRangeException(nameof(frame), frame, "A frame index is outside the animation.");
        ct.ThrowIfCancellationRequested();
        var render = Compose(scene, v, frame, plan, null, ct);
        int dx = -render.OriginX - (int)plan.Left,
            dy = -render.OriginY - (int)plan.Top;
        int x0 = Math.Max(0, -dx),
            x1 = Math.Min(render.Width, plan.Width - dx),
            y0 = Math.Max(0, -dy),
            y1 = Math.Min(render.Height, plan.Height - dy);
        int minX = x1,
            minY = y1,
            maxX = -1,
            maxY = -1;
        for (int y = y0; y < y1; y++)
        for (int x = x0; x < x1; x++)
        {
            if (render.Bgra[(y * render.Width + x) * 4 + 3] == 0)
                continue;
            minX = Math.Min(minX, x);
            maxX = Math.Max(maxX, x);
            minY = Math.Min(minY, y);
            maxY = Math.Max(maxY, y);
        }
        if (maxX < 0)
            return null;
        int w = maxX - minX + 1,
            h = maxY - minY + 1;
        var straight = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            ToStraight(render.Bgra.AsSpan(((minY + y) * render.Width + minX) * 4, w * 4), straight.AsSpan(y * w * 4, w * 4));
        return (new RectI(minX + dx, minY + dy, w, h), straight);
    }

    private static AnimRender Compose(
        AnimExportScene scene,
        Animation v,
        int index,
        AnimCanvasPlan plan,
        AnimAccumulator? accumulator,
        CancellationToken ct
    ) =>
        AnimCompositor.Compose(
            new AnimRenderInput
            {
                Animation = v,
                Frame = index,
                Symbols = scene.Symbols,
                Scale = plan.Scale,
                HiddenSymbols = scene.HiddenSymbols,
                HiddenLayers = scene.HiddenLayers,
                Cube = scene.Cube,
                Bands = Environment.ProcessorCount,
                Accumulator = accumulator,
            },
            ct
        );

    // Clipped, so a frame whose bounds disagree with the plan can never write outside the canvas.
    private static void Place(AnimRender render, byte[] target, int w, int h, int dx, int dy, bool toStraight)
    {
        int x0 = Math.Max(0, -dx),
            x1 = Math.Min(render.Width, w - dx);
        if (x1 <= x0)
            return;
        int y0 = Math.Max(0, -dy),
            y1 = Math.Min(render.Height, h - dy);
        int bytes = (x1 - x0) * 4;
        for (int y = y0; y < y1; y++)
        {
            int from = (y * render.Width + x0) * 4,
                to = ((y + dy) * w + x0 + dx) * 4;
            if (toStraight)
                ToStraight(render.Bgra.AsSpan(from, bytes), target.AsSpan(to, bytes));
            else
                Array.Copy(render.Bgra, from, target, to, bytes);
        }
    }

    // Premultiplied over: colour never exceeds alpha in the compositor's output, so no channel passes 255.
    private static void Fill(byte[] canvas, Bgr bg)
    {
        for (int i = 0; i < canvas.Length; i += 4)
        {
            int inverse = 255 - canvas[i + 3];
            canvas[i] = (byte)(canvas[i] + (bg.B * inverse + 127) / 255);
            canvas[i + 1] = (byte)(canvas[i + 1] + (bg.G * inverse + 127) / 255);
            canvas[i + 2] = (byte)(canvas[i + 2] + (bg.R * inverse + 127) / 255);
            canvas[i + 3] = 255;
        }
    }

    /// <summary>round(c · 255 / a) per colour channel, ties up, clamped to 255; alpha 0 gives colour 0.</summary>
    public static void ToStraight(ReadOnlySpan<byte> premultipliedBgra, Span<byte> straightBgra)
    {
        if (premultipliedBgra.Length != straightBgra.Length || premultipliedBgra.Length % 4 != 0)
            throw new ArgumentException("Both buffers must hold the same whole number of BGRA pixels.", nameof(straightBgra));
        for (int i = 0; i < premultipliedBgra.Length; i += 4)
        {
            int a = premultipliedBgra[i + 3];
            if (a == 0)
            {
                straightBgra.Slice(i, 4).Clear();
                continue;
            }
            int twoA = 2 * a;
            straightBgra[i] = (byte)Math.Min(255, (2 * 255 * premultipliedBgra[i] + a) / twoA);
            straightBgra[i + 1] = (byte)Math.Min(255, (2 * 255 * premultipliedBgra[i + 1] + a) / twoA);
            straightBgra[i + 2] = (byte)Math.Min(255, (2 * 255 * premultipliedBgra[i + 2] + a) / twoA);
            straightBgra[i + 3] = (byte)a;
        }
    }
}
