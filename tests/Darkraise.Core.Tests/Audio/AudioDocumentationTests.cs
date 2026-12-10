using System.Runtime.CompilerServices;
using Darkraise.Audio;
using static Darkraise.Tests.Audio.AudioTestFiles;

namespace Darkraise.Tests.Audio;

public sealed class AudioDocumentationTests
{
    [Fact]
    public void ReadmeSample_IsTheRunnableMethod()
    {
        string[] readme = File.ReadAllLines(Path.Combine(Repo, "src", "Darkraise", "Audio", "README.md"));
        int section = Array.FindIndex(readme, line => line.Trim() == "## Decoding a file");
        Assert.True(section >= 0, "the README has no '## Decoding a file' section");
        int open = Array.FindIndex(readme, section, line => line.TrimStart().StartsWith("```", StringComparison.Ordinal));
        int close = Array.FindIndex(readme, open + 1, line => line.TrimStart().StartsWith("```", StringComparison.Ordinal));
        string[] sample = [.. readme[(open + 1)..close].Select(line => line.Trim())];

        string[] source = File.ReadAllLines(ThisFile());
        int start = Array.FindIndex(source, line => line.Trim() == "// README:decode");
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

    private static string ThisFile([CallerFilePath] string path = "") => path;
}
