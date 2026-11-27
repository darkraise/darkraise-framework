namespace Darkraise.Tests.Games.DontStarve.Anim;

using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;

internal sealed record RgbaImage(int Width, int Height, byte[] Rgba);

internal static class RgbaPng
{
    private static readonly CodecRegistry Registry = CodecRegistry.CreateDefault();

    public static RgbaImage Decode(ReadOnlyMemory<byte> png)
    {
        using var source = ByteSource.FromMemory(png);
        using var buffer = Registry.DecodeToBuffer(source, target: PixelFormat.Rgba8);
        return new RgbaImage(buffer.Width, buffer.Height, buffer.GetPlane(0).ToArray());
    }
}
