using Darkraise.Audio;
using Darkraise.Audio.Mpeg;
using Darkraise.Audio.Vorbis;
using Darkraise.Audio.Wav;
using Darkraise.DependencyInjection;
using Darkraise.Imaging;
using Darkraise.IO;
using static Darkraise.Tests.Audio.AudioTestFiles;

namespace Darkraise.Tests.Audio;

public sealed class AudioDecoderRegistryTests
{
    [Fact]
    public void CreateDefault_ListsEveryDecoderOfCore()
    {
        AudioDecoderRegistry registry = AudioDecoderRegistry.CreateDefault();

        Assert.Equal(["wav", "ogg", "flac", "mp3", "media"], registry.Decoders.Select(decoder => decoder.Format.Id));
    }

    [Fact]
    public void Find_PrefersTheSignatureToTheExtension()
    {
        AudioDecoderRegistry registry = AudioDecoderRegistry.CreateDefault();
        using IByteSource ogg = ByteSource.FromMemory(File.ReadAllBytes(VorbisCase("mono-8000-best")));
        using IByteSource unknown = ByteSource.FromMemory(new byte[16]);

        Assert.IsType<VorbisDecoder>(registry.Find(ogg, ".wav"));
        Assert.IsType<WavDecoder>(registry.Find(unknown, ".wav"));
        Assert.IsType<MpegDecoder>(registry.Find(unknown, ".mp3"));
        Assert.Null(registry.Find(unknown, ".wma"));
        Assert.Throws<UnsupportedFormatException>(() => registry.Open(unknown, ".wma"));
    }

    [Fact]
    public void With_AsksTheAddedDecodersLast()
    {
        var extra = new WavDecoder();

        AudioDecoderRegistry registry = AudioDecoderRegistry.CreateDefault().With(extra);

        Assert.Equal(6, registry.Decoders.Count);
        Assert.Same(extra, registry.Decoders[^1]);
    }

    [Fact]
    public void OpenFile_ClosesTheFileWithTheStream()
    {
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-audio-{Guid.NewGuid():N}.ogg");
        File.Copy(VorbisCase("mono-8000-best"), path);
        try
        {
            AudioStream stream = AudioDecoderRegistry.CreateDefault().OpenFile(path);
            Assert.Equal(4000, ReadAll(stream).Length);
            stream.Dispose();

            File.Delete(path);
            Assert.False(File.Exists(path));
            Assert.Throws<ObjectDisposedException>(() => stream.Read(new float[4]));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void AddAudio_RegistersTheDefaultRegistry()
    {
        var container = new ServiceContainer();

        container.AddAudio();

        Assert.Equal(5, container.GetRequiredService<AudioDecoderRegistry>().Decoders.Count);
    }
}
