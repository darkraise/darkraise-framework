namespace Darkraise.Games.DontStarve.Anim.Export;

using System.Globalization;
using Darkraise.Imaging.Formats.Psd;
using Darkraise.Imaging.Primitives;

public static class AnimPsdExport
{
    public static (PsdDocument? Doc, string? Refusal) Build(
        AnimExportScene scene,
        Animation v,
        int frame,
        AnimExportSize size,
        CancellationToken ct
    )
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(v);
        if (frame < 0 || frame >= v.Frames.Count)
            throw new ArgumentOutOfRangeException(nameof(frame), frame, "The frame is outside the animation.");
        ct.ThrowIfCancellationRequested();

        var source = v.Frames[frame];
        var whole = Copy(v, source, source.Elements);
        var (plan, refusal) = AnimExportBounds.Measure(scene, [whole], ct).Plan(whole, [0], size);
        if (plan is null)
            return (null, refusal);

        var merged = AnimExportRenderer.Frames(scene, whole, [0], plan, null, ct).Single().BgraStraight;

        var layers = new List<(uint LayerHash, PsdLayer Layer)>();
        foreach (var element in source.Elements)
        {
            ct.ThrowIfCancellationRequested();
            if (scene.HiddenSymbols.Contains(element.SymbolHash) || scene.HiddenLayers.Contains(element.LayerHash))
                continue;
            var alone = Copy(v, source, [element]);
            var pixels = AnimExportRenderer.Frames(scene, alone, [0], plan, null, ct).Single().BgraStraight;
            if (Crop(pixels, plan.Width, plan.Height) is not { } cropped)
                continue;
            string name = $"{NameOf(scene, element.SymbolHash)}-{element.SymbolFrame}";
            layers.Add((element.LayerHash, new PsdLayer(name, cropped.Bounds, cropped.Pixels)));
        }
        if (layers.Count == 0)
            return (null, AnimExportBounds.NothingToExport);

        var nodes = new List<PsdWriteNode>();
        for (int i = 0; i < layers.Count; )
        {
            uint layerHash = layers[i].LayerHash;
            var children = new List<PsdWriteNode>();
            for (; i < layers.Count && layers[i].LayerHash == layerHash; i++)
                children.Add(layers[i].Layer);
            nodes.Add(new PsdGroup(NameOf(scene, layerHash), children));
        }
        return (new PsdDocument(new SizeI(plan.Width, plan.Height), nodes, merged), null);
    }

    private static Animation Copy(Animation v, AnimFrame source, IEnumerable<AnimElement> elements)
    {
        var one = new AnimFrame
        {
            X = source.X,
            Y = source.Y,
            Width = source.Width,
            Height = source.Height,
        };
        one.Elements.AddRange(elements);
        var copy = new Animation
        {
            Name = v.Name,
            Facing = v.Facing,
            BankHash = v.BankHash,
            FrameRate = v.FrameRate,
        };
        copy.Frames.Add(one);
        return copy;
    }

    private static string NameOf(AnimExportScene scene, uint hash) =>
        scene.NameOf(hash) ?? string.Create(CultureInfo.InvariantCulture, $"0x{hash:X8}");

    private static (RectI Bounds, byte[] Pixels)? Crop(byte[] bgra, int width, int height)
    {
        int minX = width,
            minY = height,
            maxX = -1,
            maxY = -1;
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            if (bgra[(y * width + x) * 4 + 3] == 0)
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
        var pixels = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            Buffer.BlockCopy(bgra, ((minY + y) * width + minX) * 4, pixels, y * w * 4, w * 4);
        return (new RectI(minX, minY, w, h), pixels);
    }
}
