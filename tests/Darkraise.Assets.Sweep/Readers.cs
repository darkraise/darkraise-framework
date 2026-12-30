using Darkraise.Audio;
using Darkraise.Graphics.Svg;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Svg;
using Darkraise.IO;
using Darkraise.Models;

namespace Darkraise.Assets.Sweep;

/// <summary>The reader of each format that has one today. A format's epic adds its line here.</summary>
internal static class Readers
{
    private static readonly CodecRegistry Codecs = CodecRegistry.CreateDefault();
    private static readonly ModelReaderRegistry Models = ModelReaderRegistry.CreateDefault();
    private static readonly AudioDecoderRegistry Audio = AudioDecoderRegistry.CreateDefault();

    public static AssetReader? For(string format) =>
        format switch
        {
            "png" or "jpg" or "gif" or "bmp" or "dds" or "jbig2" => Image,
            "svg" => Svg,
            "gltf" or "glb" or "obj" or "fbx" => Model,
            "wav" or "ogg" => Sound,
            _ => null,
        };

    private static void Image(string path)
    {
        using IByteSource source = ByteSource.FromFile(path);
        Codecs.DecodeToBuffer(source, extensionHint: Path.GetExtension(path)).Dispose();
    }

    private static void Model(string path) => Models.ReadFile(path);

    private static void Svg(string path)
    {
        byte[] file = File.ReadAllBytes(path);
        SvgDocumentInfo info = SvgDocument.Read(file);
        SvgRasterizer.Default.Rasterize(file, info, SvgRasterRequest.Whole(info, 256)).Dispose();
    }

    // Decodes every frame: a decoder reports most malformed data only when it reaches it.
    private static void Sound(string path)
    {
        using AudioStream stream = Audio.OpenFile(path);
        var buffer = new float[16_384 * stream.Info.Channels];
        while (stream.Read(buffer) > 0) { }
    }
}
