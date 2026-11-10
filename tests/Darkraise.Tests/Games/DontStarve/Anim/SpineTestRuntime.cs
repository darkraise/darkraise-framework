namespace Darkraise.Tests.Games.DontStarve.Anim;

using System.Text.Json;
using Darkraise.Games.DontStarve.Anim.Export;
using Darkraise.Imaging.Formats.Png;
using Darkraise.Imaging.Testing;

internal sealed class MemoryExportSink : IExportSink
{
    public Dictionary<string, byte[]> Files { get; } = new(StringComparer.Ordinal);
    public List<string> Created { get; } = [];

    public Stream Create(string relativePath)
    {
        Created.Add(relativePath);
        return new Capture(this, relativePath);
    }

    private sealed class Capture(MemoryExportSink owner, string path) : MemoryStream
    {
        protected override void Dispose(bool disposing)
        {
            if (disposing)
                owner.Files[path] = ToArray();
            base.Dispose(disposing);
        }
    }
}

/// <summary>x axis (Xx, Xy), y axis (Yx, Yy), translation (Tx, Ty); a point maps to (Xx·px + Yx·py + Tx, Xy·px + Yy·py + Ty).</summary>
internal readonly record struct SpineWorld(double Xx, double Xy, double Yx, double Yy, double Tx, double Ty)
{
    public SpineWorld Then(SpineWorld local) =>
        new(
            Xx * local.Xx + Yx * local.Xy,
            Xy * local.Xx + Yy * local.Xy,
            Xx * local.Yx + Yx * local.Yy,
            Xy * local.Yx + Yy * local.Yy,
            Xx * local.Tx + Yx * local.Ty + Tx,
            Xy * local.Tx + Yy * local.Ty + Ty
        );
}

internal sealed class SpineTestRuntime
{
    public sealed record State(
        IReadOnlyDictionary<string, SpineWorld> Bones,
        IReadOnlyDictionary<string, string?> Attachments,
        IReadOnlyList<string> DrawOrder
    );

    public sealed record Region(string Path, double X, double Y, double Width, double Height, double Rotation);

    private sealed record Setup(
        double X,
        double Y,
        double Rotation,
        double ScaleX,
        double ScaleY,
        double ShearX,
        double ShearY,
        string? Parent
    );

    private sealed record Img(int Width, int Height, double[] Premultiplied);

    private readonly JsonElement root;
    private readonly IReadOnlyDictionary<string, byte[]> files;
    private readonly Dictionary<string, Setup> setup = [];
    private readonly List<string> boneOrder = [];
    private readonly Dictionary<string, string?> setupAttachment = [];
    private readonly Dictionary<string, Img> images = [];

    public List<string> SlotNames { get; } = [];
    public Dictionary<string, string> BoneOfSlot { get; } = [];

    public SpineTestRuntime(JsonDocument json, IReadOnlyDictionary<string, byte[]> files)
    {
        root = json.RootElement;
        this.files = files;
        foreach (var b in root.GetProperty("bones").EnumerateArray())
        {
            string name = b.GetProperty("name").GetString()!;
            boneOrder.Add(name);
            setup[name] = new Setup(
                Num(b, "x", 0),
                Num(b, "y", 0),
                Num(b, "rotation", 0),
                Num(b, "scaleX", 1),
                Num(b, "scaleY", 1),
                Num(b, "shearX", 0),
                Num(b, "shearY", 0),
                b.TryGetProperty("parent", out var parent) ? parent.GetString() : null
            );
        }
        foreach (var s in root.GetProperty("slots").EnumerateArray())
        {
            string name = s.GetProperty("name").GetString()!;
            SlotNames.Add(name);
            BoneOfSlot[name] = s.GetProperty("bone").GetString()!;
            setupAttachment[name] = s.TryGetProperty("attachment", out var a) ? a.GetString() : null;
        }
    }

    private static double Num(JsonElement e, string name, double fallback) =>
        e.TryGetProperty(name, out var v) ? v.GetDouble() : fallback;

    private static JsonElement? LastKey(JsonElement timeline, double time)
    {
        JsonElement? last = null;
        foreach (var key in timeline.EnumerateArray())
            if (Num(key, "time", 0) <= time + 1e-9)
                last = key;
        return last;
    }

    public State Evaluate(string animation, double time)
    {
        var anim = root.GetProperty("animations").GetProperty(animation);
        bool hasBones = anim.TryGetProperty("bones", out var boneTimelines);
        const double d2r = Math.PI / 180;
        var worlds = new Dictionary<string, SpineWorld>();
        foreach (string name in boneOrder)
        {
            var s = setup[name];
            double x = s.X,
                y = s.Y,
                rotation = s.Rotation,
                scaleX = s.ScaleX,
                scaleY = s.ScaleY,
                shearX = s.ShearX,
                shearY = s.ShearY;
            if (hasBones && boneTimelines.TryGetProperty(name, out var t))
            {
                if (t.TryGetProperty("translate", out var tl) && LastKey(tl, time) is { } k1)
                {
                    x += Num(k1, "x", 0);
                    y += Num(k1, "y", 0);
                }
                if (t.TryGetProperty("rotate", out var rl) && LastKey(rl, time) is { } k2)
                    rotation += Num(k2, "value", 0);
                if (t.TryGetProperty("scale", out var sl) && LastKey(sl, time) is { } k3)
                {
                    scaleX *= Num(k3, "x", 1);
                    scaleY *= Num(k3, "y", 1);
                }
                if (t.TryGetProperty("shear", out var hl) && LastKey(hl, time) is { } k4)
                {
                    shearX += Num(k4, "x", 0);
                    shearY += Num(k4, "y", 0);
                }
            }
            var local = new SpineWorld(
                Math.Cos((rotation + shearX) * d2r) * scaleX,
                Math.Sin((rotation + shearX) * d2r) * scaleX,
                Math.Cos((rotation + 90 + shearY) * d2r) * scaleY,
                Math.Sin((rotation + 90 + shearY) * d2r) * scaleY,
                x,
                y
            );
            worlds[name] = s.Parent is null ? local : worlds[s.Parent].Then(local);
        }

        var attachments = new Dictionary<string, string?>();
        foreach (string slot in SlotNames)
        {
            string? shown = setupAttachment[slot];
            if (
                anim.TryGetProperty("slots", out var slots)
                && slots.TryGetProperty(slot, out var one)
                && one.TryGetProperty("attachment", out var timeline)
                && LastKey(timeline, time) is { } key
            )
                shown = key.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
            attachments[slot] = shown;
        }

        var order = SlotNames.ToList();
        if (
            anim.TryGetProperty("drawOrder", out var drawOrder)
            && LastKey(drawOrder, time) is { } orderKey
            && orderKey.TryGetProperty("offsets", out var offsets)
        )
            order = ApplyOffsets(offsets);
        return new State(worlds, attachments, order);
    }

    // Spine's runtime algorithm: listed slots go to setupIndex + offset, the rest fill the gaps in setup order.
    private List<string> ApplyOffsets(JsonElement offsets)
    {
        int n = SlotNames.Count;
        var drawOrder = Enumerable.Repeat(-1, n).ToArray();
        var unchanged = new int[n];
        int originalIndex = 0,
            unchangedIndex = 0;
        foreach (var o in offsets.EnumerateArray())
        {
            int slotIndex = SlotNames.IndexOf(o.GetProperty("slot").GetString()!);
            while (originalIndex != slotIndex)
                unchanged[unchangedIndex++] = originalIndex++;
            drawOrder[originalIndex + o.GetProperty("offset").GetInt32()] = originalIndex++;
        }
        while (originalIndex < n)
            unchanged[unchangedIndex++] = originalIndex++;
        for (int i = n - 1; i >= 0; i--)
            if (drawOrder[i] == -1)
                drawOrder[i] = unchanged[--unchangedIndex];
        return [.. drawOrder.Select(i => SlotNames[i])];
    }

    public Region RegionOf(string slot, string attachment)
    {
        var a = root.GetProperty("skins")[0].GetProperty("attachments").GetProperty(slot).GetProperty(attachment);
        return new Region(
            a.GetProperty("path").GetString()!,
            Num(a, "x", 0),
            Num(a, "y", 0),
            a.GetProperty("width").GetDouble(),
            a.GetProperty("height").GetDouble(),
            Num(a, "rotation", 0)
        );
    }

    private Img Image(string path)
    {
        if (images.TryGetValue(path, out var cached))
            return cached;
        var sink = new MemoryRasterSink();
        PngDecoder.Decode(files[$"images/{path}.png"], sink, CancellationToken.None);
        var px = new double[sink.Size.Width * sink.Size.Height * 4];
        for (int i = 0; i < px.Length; i += 4)
        {
            double a = sink.Pixels[i + 3];
            for (int c = 0; c < 3; c++)
                px[i + c] = sink.Pixels[i + c] * a / 255;
            px[i + 3] = a;
        }
        return images[path] = new Img(sink.Size.Width, sink.Size.Height, px);
    }

    /// <summary>Premultiplied BGRA of the model rectangle (left, top, width, height), model y down, drawn back to front.</summary>
    public byte[] Render(State state, int left, int top, int width, int height)
    {
        var acc = new double[width * height * 4];
        foreach (string slot in state.DrawOrder)
        {
            if (state.Attachments[slot] is not { } name)
                continue;
            var region = RegionOf(slot, name);
            Assert.Equal(0d, region.Rotation);
            var image = Image(region.Path);
            var world = state.Bones[BoneOfSlot[slot]];
            double det = world.Xx * world.Yy - world.Yx * world.Xy;
            if (Math.Abs(det) < 1e-12)
                continue;
            for (int py = 0; py < height; py++)
            for (int px = 0; px < width; px++)
            {
                double dx = left + px + 0.5 - world.Tx,
                    dy = -(top + py + 0.5) - world.Ty;
                double lx = (world.Yy * dx - world.Yx * dy) / det - region.X,
                    ly = (-world.Xy * dx + world.Xx * dy) / det - region.Y;
                if (Math.Abs(lx) >= region.Width / 2 || Math.Abs(ly) >= region.Height / 2)
                    continue;
                double u = (lx + region.Width / 2) / region.Width * image.Width,
                    v = (region.Height / 2 - ly) / region.Height * image.Height;
                int i = (py * width + px) * 4;
                double[] s = Sample(image, u, v);
                double k = 1 - s[3] / 255;
                for (int c = 0; c < 4; c++)
                    acc[i + c] = s[c] + acc[i + c] * k;
            }
        }
        return [.. acc.Select(v => (byte)Math.Clamp((int)Math.Round(v), 0, 255))];
    }

    // Bilinear on premultiplied texels with the coordinate clamped to the texel centres: the compositor's rule.
    private static double[] Sample(Img image, double u, double v)
    {
        double su = Math.Clamp(u, 0.5, image.Width - 0.5) - 0.5,
            sv = Math.Clamp(v, 0.5, image.Height - 0.5) - 0.5;
        int x0 = (int)Math.Floor(su),
            y0 = (int)Math.Floor(sv);
        int x1 = Math.Min(x0 + 1, image.Width - 1),
            y1 = Math.Min(y0 + 1, image.Height - 1);
        double fx = su - x0,
            fy = sv - y0;
        var result = new double[4];
        for (int c = 0; c < 4; c++)
        {
            double P(int x, int y) => image.Premultiplied[(y * image.Width + x) * 4 + c];
            double top = P(x0, y0) * (1 - fx) + P(x1, y0) * fx,
                bottom = P(x0, y1) * (1 - fx) + P(x1, y1) * fx;
            result[c] = top * (1 - fy) + bottom * fy;
        }
        return result;
    }
}
