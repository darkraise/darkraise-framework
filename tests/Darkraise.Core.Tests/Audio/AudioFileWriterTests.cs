using Darkraise.Audio;
using Darkraise.Audio.Encoders;
using Darkraise.Media;

namespace Darkraise.Tests.Audio;

public sealed class AudioFileWriterTests
{
    private const int Rate = 48_000;

    [Theory]
    [InlineData(".flac")]
    [InlineData(".ogg")]
    [InlineData(".m4a")]
    [InlineData(".mka")]
    public void Each_container_holds_the_same_sound(string extension)
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + extension);
        float[] samples = MakeTone(20_000);
        try
        {
            using (AudioStream sound = new AudioClip(samples, 2, Rate).OpenStream())
                AudioFileWriter.Encode(path, sound, new FlacEncoderOptions());

            AudioClip clip = AudioClip.ReadFile(AudioDecoderRegistry.CreateDefault(), path);
            Assert.Equal((2, Rate), (clip.Channels, clip.SampleRate));
            Assert.Equal(samples, clip.Samples.ToArray());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void A_file_that_cannot_be_made_is_left_as_it_was()
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        string[] paths = [path + ".webm", path + ".txt"];
        try
        {
            foreach (string own in paths)
                File.WriteAllText(own, "old");

            foreach (string own in paths)
            {
                Assert.Throws<ArgumentException>(() => AudioFileWriter.Create(own, new FlacEncoderOptions(), Rate, 2));
                Assert.Equal("old", File.ReadAllText(own));
            }
        }
        finally
        {
            foreach (string own in paths)
                File.Delete(own);
        }
    }

    [Fact]
    public void What_is_out_of_order_is_refused()
    {
        using var stream = new MemoryStream();
        var writer = AudioFileWriter.Create(stream, null, new FlacEncoderOptions(), Rate, 2);
        Assert.Throws<ArgumentException>(() => writer.Write(new float[3]));
        writer.Finish();
        writer.Finish();
        Assert.Throws<InvalidOperationException>(() => writer.Write(new float[2]));
        writer.Dispose();
        writer.Dispose();
        Assert.Throws<ObjectDisposedException>(() => writer.Write(new float[2]));
        Assert.True(stream.CanWrite);
    }

    private static float[] MakeTone(int frames) =>
        [.. Enumerable.Range(0, 2 * frames).Select(i => MathF.Round(9000 * MathF.Sin(i / 2 * 0.04f * (1 + i % 2))) / 32_768)];
}
