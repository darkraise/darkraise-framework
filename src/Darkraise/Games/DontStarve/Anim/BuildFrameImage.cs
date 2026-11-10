namespace Darkraise.Games.DontStarve.Anim;

/// <summary>A frame's image as premultiplied, top-down RGBA.</summary>
public sealed record FramePixels(int Width, int Height, byte[] Premultiplied);

public static class BuildFrameImage
{
    /// <summary>The most pixels one frame's image may hold: 4096 × 4096, the largest page.</summary>
    public const long MaxPixels = 4096L * 4096;

    /// <summary>
    /// Reassembles a frame's image from its quads at <paramref name="scale"/> page pixels per on-screen unit;
    /// pixels no quad covers stay transparent. A frame whose stored size is over <see cref="MaxPixels"/> or not a number
    /// throws <see cref="InvalidDataException"/> before anything is allocated.
    /// </summary>
    public static FramePixels Extract(BuildFile build, BuildSymbolFrame frame, IReadOnlyList<BuildPagePixels?> pages, float scale)
    {
        if (scale <= 0)
            throw new ArgumentOutOfRangeException(nameof(scale), scale, "The texture scale must be above 0.");
        var (width, height) = StoredSize(frame, scale);
        var image = new byte[width * height * 4];
        var sizes = pages.Select(p => p is null ? ((int, int)?)null : (p.Width, p.Height)).ToList();
        double originX = frame.X - frame.Width / 2.0,
            originY = frame.Y - frame.Height / 2.0;
        foreach (var q in BuildQuadReader.Read(build, frame, sizes, skipUnknownPages: false))
        {
            var page = pages[q.Page]!;
            long dx = Round((q.Left - originX) * scale),
                dy = Round((q.Top - originY) * scale);
            long x0 = Math.Max(0, Math.Max(-dx, -(long)q.PageX)),
                x1 = Math.Min(q.PixelWidth, Math.Min(width - dx, (long)page.Width - q.PageX)),
                y0 = Math.Max(0, Math.Max(-dy, -(long)q.PageY)),
                y1 = Math.Min(q.PixelHeight, Math.Min(height - dy, (long)page.Height - q.PageY));
            if (x0 >= x1)
                continue;
            int rowBytes = (int)(x1 - x0) * 4;
            for (long row = y0; row < y1; row++)
                Array.Copy(
                    page.Premultiplied,
                    (int)(((q.PageY + row) * page.Width + q.PageX + x0) * 4),
                    image,
                    (int)(((dy + row) * width + dx + x0) * 4),
                    rowBytes
                );
        }
        return new FramePixels(width, height, image);
    }

    /// <summary>The size of the frame's image at <paramref name="scale"/>, as <see cref="Extract"/> allocates it.</summary>
    internal static (int Width, int Height) StoredSize(BuildSymbolFrame frame, float scale)
    {
        // A build.bin from a downloaded mod sets these; NaN fails every comparison below, so it is refused too.
        double width = Math.Max(0, Math.Round((double)frame.Width * scale, MidpointRounding.AwayFromZero)),
            height = Math.Max(0, Math.Round((double)frame.Height * scale, MidpointRounding.AwayFromZero));
        if (!(width <= MaxPixels && height <= MaxPixels && width * height <= MaxPixels))
            throw new InvalidDataException(
                FormattableString.Invariant(
                    $"Frame {frame.FrameNumber} is {width} × {height} pixels; a frame image holds at most {MaxPixels:N0} pixels."
                )
            );
        return ((int)width, (int)height);
    }

    private static int Round(double value) => (int)Math.Round(value, MidpointRounding.AwayFromZero);
}
