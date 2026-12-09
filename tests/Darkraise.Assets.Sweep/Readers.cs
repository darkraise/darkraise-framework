using Darkraise.Imaging.Codecs;
using Darkraise.IO;
using Darkraise.Models;

namespace Darkraise.Assets.Sweep;

/// <summary>The reader of each format that has one today. A format's epic adds its line here.</summary>
internal static class Readers
{
    private static readonly CodecRegistry Codecs = CodecRegistry.CreateDefault();
    private static readonly ModelReaderRegistry Models = ModelReaderRegistry.CreateDefault();

    public static AssetReader? For(string format) =>
        format switch
        {
            "png" or "jpg" or "gif" or "bmp" => Image,
            "gltf" or "glb" or "obj" => Model,
            _ => null,
        };

    private static void Image(string path)
    {
        using IByteSource source = ByteSource.FromFile(path);
        Codecs.DecodeToBuffer(source, extensionHint: Path.GetExtension(path)).Dispose();
    }

    private static void Model(string path) => Models.ReadFile(path);
}
