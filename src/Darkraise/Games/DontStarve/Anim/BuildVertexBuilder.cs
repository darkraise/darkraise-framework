namespace Darkraise.Games.DontStarve.Anim;

using Darkraise.Games.DontStarve.Formats;

public readonly record struct ImageRegion(int X, int Y, int Width, int Height);

/// <summary>Klei's build vertex generation: a quadtree splits a frame image into opaque and alpha quads.</summary>
public static class BuildVertexBuilder
{
    private enum BlockType
    {
        Opaque = 1,
        Empty = 2,
        Alpha = 3,
        Unknown = 4,
    }

    private sealed class Node
    {
        public ImageRegion Box;
        public BlockType Type = BlockType.Unknown;
        public Node[]? Children;
    }

    public static (IReadOnlyList<ImageRegion> Alpha, IReadOnlyList<ImageRegion> Opaque) Regions(
        byte[] rgba,
        int width,
        int height,
        int blockSize = 32
    )
    {
        var root = Build(rgba, width, new ImageRegion(0, 0, width, height), blockSize);
        return (Optimise(Collect(root, BlockType.Alpha)), Optimise(Collect(root, BlockType.Opaque)));
    }

    public static IReadOnlyList<BuildVertex> ForFrame(
        byte[] rgba,
        int width,
        int height,
        float frameX,
        float frameY,
        PackPlacement placement,
        int pageWidth,
        int pageHeight,
        float scale = 1f
    )
    {
        if (scale <= 0)
            throw new ArgumentOutOfRangeException(nameof(scale), scale, "The texture scale must be above 0.");
        var (alpha, opaque) = Regions(rgba, width, height);
        double xoff = frameX - width / (2.0 * scale),
            yoff = frameY - height / (2.0 * scale);
        var verts = new List<BuildVertex>();
        foreach (var r in alpha.Concat(opaque))
        {
            double left = xoff + r.X / (double)scale,
                right = left + r.Width / (double)scale,
                top = yoff + r.Y / (double)scale,
                bottom = top + r.Height / (double)scale;
            double umin = Clamp((placement.X + r.X) / (double)pageWidth),
                umax = Clamp((placement.X + r.X + r.Width) / (double)pageWidth);
            double vmin = Clamp(1 - (placement.Y + r.Y) / (double)pageHeight),
                vmax = Clamp(1 - (placement.Y + r.Y + r.Height) / (double)pageHeight);
            float page = placement.Page;
            verts.Add(new BuildVertex((float)left, (float)top, 0, (float)umin, (float)vmin, page));
            verts.Add(new BuildVertex((float)right, (float)top, 0, (float)umax, (float)vmin, page));
            verts.Add(new BuildVertex((float)left, (float)bottom, 0, (float)umin, (float)vmax, page));
            verts.Add(new BuildVertex((float)right, (float)top, 0, (float)umax, (float)vmin, page));
            verts.Add(new BuildVertex((float)right, (float)bottom, 0, (float)umax, (float)vmax, page));
            verts.Add(new BuildVertex((float)left, (float)bottom, 0, (float)umin, (float)vmax, page));
        }
        return verts;
    }

    private static double Clamp(double v) => Math.Clamp(v, 0.0, 1.0);

    private static BlockType Analyze(byte[] rgba, int width, ImageRegion b)
    {
        int alpha = 0,
            blank = 0,
            opaque = 0;
        for (int y = b.Y; y < b.Y + b.Height; y++)
        for (int x = b.X; x < b.X + b.Width; x++)
        {
            byte a = rgba[(y * width + x) * 4 + 3];
            if (a == 0)
                blank++;
            else if (a == 255)
                opaque++;
            else
                alpha++;
        }
        if (alpha == 0 && blank == 0)
            return BlockType.Opaque;
        if (alpha == 0 && opaque == 0)
            return BlockType.Empty;
        return BlockType.Alpha;
    }

    private static Node Build(byte[] rgba, int width, ImageRegion b, int blockSize)
    {
        var node = new Node { Box = b };
        if (b.Width > blockSize && b.Height > blockSize)
        {
            int hw = b.Width / 2,
                hh = b.Height / 2;
            ImageRegion[] boxes =
            [
                new(b.X, b.Y, hw, hh),
                new(b.X + hw, b.Y, b.Width - hw, hh),
                new(b.X, b.Y + hh, hw, b.Height - hh),
                new(b.X + hw, b.Y + hh, b.Width - hw, b.Height - hh),
            ];
            var types = boxes.Select(c => Analyze(rgba, width, c)).ToArray();
            bool same = types.All(t => t == types[0]);
            bool lastDiv = hw < blockSize || hh < blockSize;
            if (same && (types[0] != BlockType.Alpha || lastDiv))
                node.Type = types[0];
            else
                node.Children = boxes.Select(c => Build(rgba, width, c, blockSize)).ToArray();
            if (node.Children is { } kids && kids.All(k => k.Type == BlockType.Alpha))
            {
                node.Children = null;
                node.Type = BlockType.Alpha;
            }
        }
        else
            node.Type = Analyze(rgba, width, b);
        return node;
    }

    private static List<ImageRegion> Collect(Node node, BlockType type)
    {
        if (node.Children is { } kids)
            return kids.SelectMany(k => Collect(k, type)).ToList();
        return node.Type == type ? [node.Box] : [];
    }

    // doopt: sort by area descending (stable), then join neighbours of equal width or height until nothing joins.
    private static List<ImageRegion> Optimise(List<ImageRegion> regions)
    {
        var list = regions.OrderByDescending(r => r.Width * r.Height).ToList();
        while (true)
        {
            var next = new List<ImageRegion>();
            foreach (var o in list)
            {
                bool added = false;
                for (int i = 0; i < next.Count; i++)
                {
                    var n = next[i];
                    if (n.Width == o.Width && n.X == o.X && (n.Y + n.Height == o.Y || o.Y + o.Height == n.Y))
                    {
                        next.RemoveAt(i);
                        next.Add(new ImageRegion(n.X, Math.Min(o.Y, n.Y), n.Width, o.Height + n.Height));
                        added = true;
                        break;
                    }
                    if (n.Height == o.Height && n.Y == o.Y && (n.X + n.Width == o.X || o.X + o.Width == n.X))
                    {
                        next.RemoveAt(i);
                        next.Add(new ImageRegion(Math.Min(o.X, n.X), n.Y, n.Width + o.Width, o.Height));
                        added = true;
                        break;
                    }
                }
                if (!added)
                    next.Add(o);
            }
            if (next.Count == list.Count)
                return next;
            list = next;
        }
    }
}
