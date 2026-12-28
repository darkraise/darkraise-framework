using Darkraise.Imaging.Pixels;

namespace Darkraise.Tests.Ocr;

/// <summary>Draws the letters that <see cref="TinyModel"/> reads.</summary>
internal sealed class TinyPage
{
    internal const int LetterWidth = 12;
    internal const int LetterHeight = 20;
    internal const int Pitch = 20;

    /// <summary>The height of a line with room for high and low letters, and where the letters begin in it.</summary>
    internal const int LineHeight = 40;
    internal const int LineTop = 10;

    private readonly byte[] _pixels;

    internal TinyPage(int width, int height, byte paper = 255)
    {
        (Width, Height, _pixels) = (width, height, new byte[width * height]);
        _pixels.AsSpan().Fill(paper);
    }

    internal int Width { get; }

    internal int Height { get; }

    /// <summary>Draws a line, whose spaces are strokes.</summary>
    internal TinyPage Write(int x, int y, string text, byte ink = 0)
    {
        foreach (char letter in text)
        {
            (int top, int bottom) = letter switch
            {
                'A' => (0, 13),
                'B' => (10, 20),
                'C' => (0, 20),
                _ => (7, 13),
            };
            // Light letters have slits: a light box is an empty cell of a table.
            for (int row = top; row < bottom; row++)
                Fill(x, y + row, ink != 0 && (row - top) % 5 == 3 ? 3 : LetterWidth, 1, ink);
            x += Pitch;
        }

        return this;
    }

    internal TinyPage Fill(int x, int y, int width, int height, byte grey)
    {
        for (int row = y; row < y + height; row++)
            _pixels.AsSpan(row * Width + x, width).Fill(grey);
        return this;
    }

    internal PixelBuffer ToPicture()
    {
        PixelBuffer picture = PixelBuffer.Allocate(Width, Height, PixelFormat.Gray8);
        for (int y = 0; y < Height; y++)
            _pixels.AsSpan(y * Width, Width).CopyTo(picture.GetRow(0, y));
        return picture;
    }

    /// <summary>The picture turned to the right by some quarters.</summary>
    internal TinyPage Turn(int quarters)
    {
        TinyPage turned = this;
        for (int i = 0; i < quarters; i++)
        {
            var next = new TinyPage(turned.Height, turned.Width);
            for (int y = 0; y < turned.Height; y++)
            {
                for (int x = 0; x < turned.Width; x++)
                    next._pixels[x * next.Width + next.Width - 1 - y] = turned._pixels[y * turned.Width + x];
            }

            turned = next;
        }

        return turned;
    }
}
