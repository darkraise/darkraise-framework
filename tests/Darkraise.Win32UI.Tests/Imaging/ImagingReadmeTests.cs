using Darkraise.Imaging.Codecs;
using Darkraise.Win32UI.Imaging.Codecs;

namespace Darkraise.Win32UI.Tests.Imaging;

// The README's "Image engine on Windows" sample of a codec is the code of this test.
public sealed class ImagingReadmeTests
{
    [Fact]
    public void A_host_can_prefer_a_codec_of_Windows()
    {
        // README:wic-codec
        CodecRegistry codecs = CodecRegistry
            .CreateDefault()
            .ToBuilder()
            .Add(new WicJpegCodec(), CodecPriority.Default + 1)
            .Build();
        // README:end

        Assert.IsType<WicJpegCodec>(codecs.Find("jpeg", CodecCapabilities.Decode));
        string root = Scenes.ScenesProjectTests.RepositoryRoot();
        string readme = Joined(File.ReadLines(Path.Combine(root, "src", "Darkraise.Win32UI", "README.md")));
        IEnumerable<string> source = File.ReadLines(
                Path.Combine(root, "tests", "Darkraise.Win32UI.Tests", "Imaging", "ImagingReadmeTests.cs")
            )
            .SkipWhile(line => line.Trim() != "// README:wic-codec")
            .Skip(1)
            .TakeWhile(line => line.Trim() != "// README:end");
        Assert.Contains(Joined(source), readme, StringComparison.Ordinal);
    }

    private static string Joined(IEnumerable<string> lines) => string.Join('\n', lines.Select(line => line.Trim()));
}
