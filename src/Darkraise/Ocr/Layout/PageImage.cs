using System.Numerics;
using Darkraise.Imaging;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Ocr.Network;

namespace Darkraise.Ocr.Layout;

/// <summary>A page in grey, turned so that its lines are level, and the way back to the picture.</summary>
/// <param name="Pixels">The page.</param>
/// <param name="ToPicture">Where a place on it is in the picture.</param>
internal sealed record PageImage(LineImage Pixels, Matrix3x2 ToPicture)
{
    private const long MostGrowth = 4;

    /// <summary>Makes a picture grey, on white paper where it is transparent.</summary>
    internal static LineImage ToGrey(PixelBuffer picture)
    {
        var grey = new LineImage(picture.Width, picture.Height);
        if (!PixelConverter.CanConvert(picture.Format, PixelFormat.Rgba8))
            throw new UnsupportedFormatException("Text is not read in pictures of this pixel format.");
        var colours = new byte[picture.Width * 4];
        for (int y = 0; y < picture.Height; y++)
        {
            Span<byte> row = grey.WritableRow(y);
            ReadOnlySpan<byte> source = picture.GetRow(0, y);
            if (picture.Format == PixelFormat.Gray8)
            {
                source[..row.Length].CopyTo(row);
                continue;
            }

            PixelConverter.ConvertRows(
                picture.Format,
                source,
                source.Length,
                PixelFormat.Rgba8,
                colours,
                colours.Length,
                picture.Width,
                1
            );
            for (int x = 0; x < row.Length; x++)
            {
                ReadOnlySpan<byte> pixel = colours.AsSpan(4 * x, 4);
                int light = (3 * pixel[0] + 5 * pixel[1] + 2 * pixel[2] + 5) / 10;
                row[x] = (byte)((light * pixel[3] + 255 * (255 - pixel[3]) + 127) / 255);
            }
        }

        return grey;
    }

    /// <summary>Turns the page by a quarter to the right, some times.</summary>
    internal PageImage TurnQuarters(int times)
    {
        if (times % 4 == 0)
            return this;
        LineImage source = Pixels;
        (int width, int height) = (source.Width, source.Height);
        LineImage turned = times == 2 ? new(width, height) : new(height, width);
        for (int y = 0; y < turned.Height; y++)
        {
            Span<byte> row = turned.WritableRow(y);
            if (times == 2)
            {
                source.Row(height - 1 - y).CopyTo(row);
                row.Reverse();
                continue;
            }

            for (int x = 0; x < row.Length; x++)
                row[x] = times == 1 ? source.Pixels[(height - 1 - x) * width + y] : source.Pixels[x * width + width - 1 - y];
        }

        Matrix3x2 back = times switch
        {
            1 => new Matrix3x2(0, -1, 1, 0, 0, height),
            2 => new Matrix3x2(-1, 0, 0, -1, width, height),
            _ => new Matrix3x2(0, 1, -1, 0, width, 0),
        };
        return new PageImage(turned, back * ToPicture);
    }

    /// <summary>
    /// Turns the page so that lines are level that fall to the right by some degrees. A strip that is much larger when it is
    /// turned stays as it is.
    /// </summary>
    internal PageImage Level(double degrees, CancellationToken cancellationToken)
    {
        (float sine, float cosine) = MathF.SinCos((float)(degrees * Math.PI / 180));
        LineImage source = Pixels;
        int width = (int)MathF.Ceiling(source.Width * cosine + source.Height * MathF.Abs(sine)),
            height = (int)MathF.Ceiling(source.Height * cosine + source.Width * MathF.Abs(sine));
        if (Math.BigMul(width, height) > MostGrowth * source.Pixels.LongLength)
            return this;
        var turned = new LineImage(width, height);
        // The middle stays the middle.
        Matrix3x2 back =
            Matrix3x2.CreateTranslation(-width / 2f, -height / 2f)
            * new Matrix3x2(cosine, sine, -sine, cosine, 0, 0)
            * Matrix3x2.CreateTranslation(source.Width / 2f, source.Height / 2f);
        for (int y = 0; y < height; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Span<byte> row = turned.WritableRow(y);
            for (int x = 0; x < width; x++)
            {
                Vector2 place = Vector2.Transform(new Vector2(x + 0.5f, y + 0.5f), back) - new Vector2(0.5f);
                int left = (int)MathF.Floor(place.X),
                    top = (int)MathF.Floor(place.Y);
                float over = place.X - left,
                    down = place.Y - top;
                row[x] = (byte)(
                    (1 - down) * ((1 - over) * At(left, top) + over * At(left + 1, top))
                    + down * ((1 - over) * At(left, top + 1) + over * At(left + 1, top + 1))
                    + 0.5f
                );
            }
        }

        return new PageImage(turned, back * ToPicture);

        int At(int x, int y) =>
            (uint)x < (uint)source.Width && (uint)y < (uint)source.Height ? source.Pixels[y * source.Width + x] : 255;
    }

    /// <summary>Copies a part of the page.</summary>
    internal LineImage Crop(RectI part)
    {
        var crop = new LineImage(part.Width, part.Height);
        for (int y = 0; y < part.Height; y++)
            Pixels.Row(part.Y + y).Slice(part.X, part.Width).CopyTo(crop.WritableRow(y));
        return crop;
    }

    /// <summary>The smallest rectangle in the picture around one of the page.</summary>
    internal RectD ToPictureBounds(RectD part)
    {
        Span<Vector2> corners =
        [
            new((float)part.X, (float)part.Y),
            new((float)(part.X + part.Width), (float)part.Y),
            new((float)part.X, (float)(part.Y + part.Height)),
            new((float)(part.X + part.Width), (float)(part.Y + part.Height)),
        ];
        Vector2 least = new(float.MaxValue),
            most = new(float.MinValue);
        foreach (Vector2 corner in corners)
        {
            Vector2 place = Vector2.Transform(corner, ToPicture);
            (least, most) = (Vector2.Min(least, place), Vector2.Max(most, place));
        }

        return new RectD(least.X, least.Y, most.X - least.X, most.Y - least.Y);
    }
}
