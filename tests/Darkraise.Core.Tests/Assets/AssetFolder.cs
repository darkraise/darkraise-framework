using System.Text;
using Darkraise.Assets;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Tests.Assets;

/// <summary>A temporary folder of test assets, deleted on dispose.</summary>
internal sealed class AssetFolder : IDisposable
{
    public string Root { get; } = Directory.CreateTempSubdirectory("darkraise-assets-").FullName;

    public void Dispose() => Directory.Delete(Root, recursive: true);

    public AssetEntry WritePng(string name, int width, int height, Func<int, int, (byte R, byte G, byte B, byte A)> pixel)
    {
        using var buffer = PixelBuffer.Allocate(width, height, PixelFormat.Rgba8);
        for (int y = 0; y < height; y++)
        {
            Span<byte> row = buffer.GetRow(0, y);
            for (int x = 0; x < width; x++)
                (row[x * 4], row[(x * 4) + 1], row[(x * 4) + 2], row[(x * 4) + 3]) = pixel(x, y);
        }

        using var stream = new MemoryStream();
        CodecRegistry.CreateDefault().Encode("png", [new EncodeFrame(buffer)], stream, new EncoderOptions());
        return Write(name, stream.ToArray(), AssetKind.Image);
    }

    public AssetEntry Write(string name, byte[] bytes, AssetKind kind)
    {
        string path = WriteFile(name, bytes);
        return new AssetEntry(path, name, kind, bytes.Length, File.GetLastWriteTimeUtc(path));
    }

    /// <summary>Writes a file below the root, creating its folders, and returns its full path.</summary>
    public string WriteFile(string relativePath, byte[] bytes)
    {
        string path = PathOf(relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    public string WriteFile(string relativePath, int length) => WriteFile(relativePath, new byte[length]);

    public string WriteText(string relativePath, string text) => WriteFile(relativePath, Encoding.UTF8.GetBytes(text));

    public string PathOf(string relativePath) => Path.GetFullPath(Path.Combine(Root, relativePath));

    /// <summary>An opaque image of one colour in the format <paramref name="formatId"/> names.</summary>
    public static byte[] EncodeImage(string formatId, int width, int height)
    {
        using var buffer = PixelBuffer.Allocate(width, height, PixelFormat.Rgba8);
        for (int y = 0; y < height; y++)
            buffer.GetRow(0, y).Fill(255);

        using var stream = new MemoryStream();
        CodecRegistry.CreateDefault().Encode(formatId, [new EncodeFrame(buffer)], stream, new EncoderOptions());
        return stream.ToArray();
    }
}
