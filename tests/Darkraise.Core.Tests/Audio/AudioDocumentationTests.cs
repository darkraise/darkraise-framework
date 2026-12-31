using Darkraise.Audio;
using Darkraise.Audio.Encoders;
using static Darkraise.Tests.Audio.AudioTestFiles;

namespace Darkraise.Tests.Audio;

public sealed class AudioDocumentationTests
{
    [Theory]
    [InlineData("## Decoding a file", "// README:decode")]
    [InlineData("## Encoding", "// README:encode")]
    public void ReadmeSample_IsTheRunnableMethod(string heading, string mark)
    {
        string[] readme = File.ReadAllLines(Path.Combine(Repo, "src", "Darkraise", "Audio", "README.md"));
        int section = Array.FindIndex(readme, line => line.Trim() == heading);
        Assert.True(section >= 0, $"the README has no '{heading}' section");
        int open = Array.FindIndex(readme, section, line => line.TrimStart().StartsWith("```", StringComparison.Ordinal));
        int close = Array.FindIndex(readme, open + 1, line => line.TrimStart().StartsWith("```", StringComparison.Ordinal));
        string[] sample = [.. readme[(open + 1)..close].Select(line => line.Trim())];

        string[] source = File.ReadAllLines(RepositoryFiles.Path("tests/Darkraise.Core.Tests/Audio/AudioDocumentationTests.cs"));
        int start = Array.FindIndex(source, line => line.Trim() == mark);
        int end = Array.FindIndex(source, start + 1, line => line.Trim() == "// README:end");
        string[] method = [.. source[(start + 1)..end].Select(line => line.Trim())];

        Assert.Equal(method, sample);
    }

    [Fact]
    public void ReadmeDecodeSample()
    {
        string path = Fixture(Path.Combine("ogg", "tone.ogg"));

        // README:decode
        AudioDecoderRegistry decoders = AudioDecoderRegistry.CreateDefault();
        using AudioStream stream = decoders.OpenFile(path);

        var buffer = new float[4096 * stream.Info.Channels];
        float peak = 0;
        int frames;
        while ((frames = stream.Read(buffer)) > 0)
        {
            foreach (float sample in buffer.AsSpan(0, frames * stream.Info.Channels))
                peak = Math.Max(peak, Math.Abs(sample));
        }
        // README:end

        Assert.Equal(stream.Info.FrameCount, stream.Position);
        Assert.InRange(peak, 0.38f, 0.45f);
    }

    [Fact]
    public void ReadmeEncodeSample()
    {
        string path = Fixture(Path.Combine("ogg", "tone.ogg")),
            folder = Directory.CreateTempSubdirectory("darkraise-audio-").FullName,
            opusPath = Path.Combine(folder, "tone.opus"),
            flacPath = Path.Combine(folder, "silence.flac");
        try
        {
            // README:encode
            using AudioStream sound = AudioDecoderRegistry.CreateDefault().OpenFile(path);
            AudioFileWriter.Encode(opusPath, sound, new OpusEncoderOptions { BitRate = 128_000 });

            using var writer = AudioFileWriter.Create(flacPath, new FlacEncoderOptions(), sampleRate: 44_100, channels: 2);
            writer.Write(new float[2 * 44_100]);
            writer.Finish();
            // README:end

            using AudioStream opus = AudioDecoderRegistry.CreateDefault().OpenFile(opusPath);
            Assert.Equal(48_000, opus.Info.SampleRate);
            writer.Dispose();
            using AudioStream flac = AudioDecoderRegistry.CreateDefault().OpenFile(flacPath);
            Assert.Equal(44_100, flac.Info.FrameCount);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }
}
