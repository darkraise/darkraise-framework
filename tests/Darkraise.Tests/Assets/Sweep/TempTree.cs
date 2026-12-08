using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Tests.Assets.Sweep;

/// <summary>A temporary folder of files, deleted on dispose.</summary>
internal sealed class TempTree : IDisposable
{
    public string Root { get; } = Directory.CreateTempSubdirectory("darkraise-sweep-").FullName;

    public void Dispose() => Directory.Delete(Root, recursive: true);

    public string Write(string relativePath, int bytes) => Write(relativePath, new byte[bytes]);

    public string WritePng(string relativePath, int width = 3, int height = 2)
    {
        using var buffer = PixelBuffer.Allocate(width, height, PixelFormat.Rgba8);
        using var stream = new MemoryStream();
        CodecRegistry.CreateDefault().Encode("png", [new EncodeFrame(buffer)], stream, new EncoderOptions());
        return Write(relativePath, stream.ToArray());
    }

    public string Write(string relativePath, byte[] content)
    {
        string path = Path.GetFullPath(Path.Combine(Root, relativePath));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, content);
        return path;
    }
}
