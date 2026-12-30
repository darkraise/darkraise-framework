using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Tests.Models.Comparing;

/// <summary>A picture a test draws, pixel by pixel.</summary>
internal sealed class DrawnPicture(int width, int height)
{
    private readonly byte[] _pixels = new byte[width * height * 4];

    public delegate (double R, double G, double B, double A) Brush(int x, int y);

    public int Width => width;

    public int Height => height;

    /// <summary>Colours every pixel whose middle is in <paramref name="inside"/>.</summary>
    public DrawnPicture Draw(Func<double, double, bool> inside, Brush brush)
    {
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                if (!inside(x + 0.5, y + 0.5))
                    continue;
                (double r, double g, double b, double a) = brush(x, y);
                int at = ((y * width) + x) * 4;
                _pixels[at] = (byte)Math.Round(r);
                _pixels[at + 1] = (byte)Math.Round(g);
                _pixels[at + 2] = (byte)Math.Round(b);
                _pixels[at + 3] = (byte)Math.Round(a);
            }
        }

        return this;
    }

    public DrawnPicture Box(double left, double top, double right, double bottom, byte grey = 60) =>
        Draw((x, y) => x > left && x < right && y > top && y < bottom, (_, _) => (grey, grey, grey, 255));

    public PixelBuffer Open() => PixelBuffer.Wrap(_pixels, width, height, PixelFormat.Rgba8, width * 4);

    public byte[] Png()
    {
        using var output = new MemoryStream();
        using PixelBuffer picture = Open();
        CodecRegistry.CreateDefault().Encode("png", [new EncodeFrame(picture)], output, new EncoderOptions());
        return output.ToArray();
    }
}
