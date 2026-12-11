using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Diagnostics;
using Darkraise.Win32UI.Tests.Scenes;

namespace Darkraise.Win32UI.Tests.Diagnostics;

[Collection("ThemeManager")]
public class FrameTimingsReadmeTests
{
    private const string Heading = "## Frame timings";

    [Fact]
    public void ReadmeSample_IsTheRunnableMethod()
    {
        string root = ScenesProjectTests.RepositoryRoot();
        string[] readme = File.ReadAllLines(Path.Combine(root, "src", "Darkraise.Win32UI", "README.md"));
        int section = Array.FindIndex(readme, line => line.Trim() == Heading);
        Assert.True(section >= 0, $"the README has no '{Heading}' section");
        int open = Array.FindIndex(readme, section, line => line.TrimStart().StartsWith("```", StringComparison.Ordinal));
        Assert.True(open >= 0, $"the README's '{Heading}' section has no fenced block");
        int close = Array.FindIndex(readme, open + 1, line => line.TrimStart().StartsWith("```", StringComparison.Ordinal));
        string[] sample = [.. readme[(open + 1)..close].Select(line => line.Trim())];

        string[] source = File.ReadAllLines(
            Path.Combine(root, "tests", "Darkraise.Win32UI.Tests", "Diagnostics", "FrameTimingsReadmeTests.cs")
        );
        int start = Array.FindIndex(source, line => line.Trim() == "// README:frame-timings");
        Assert.True(start >= 0, "this file has no README:frame-timings sample");
        int end = Array.FindIndex(source, start + 1, line => line.Trim() == "// README:end");
        string[] method = [.. source[(start + 1)..end].Select(line => line.Trim())];

        Assert.Equal(method, sample);
    }

    [Fact]
    public void ReadmeFrameTimingsSample()
    {
        var window = new Window();
        // README:frame-timings
        var frames = new List<FrameTimings>();
        window.FrameTimed += frames.Add;

        if (frames.Count > 0)
        {
            FrameTimings last = frames[^1];
            Console.WriteLine($"layout {last.Layout.TotalMilliseconds} ms, paint {last.Paint.TotalMilliseconds} ms");
            Console.WriteLine($"present {last.Present.TotalMilliseconds} ms");
        }
        // README:end
        try
        {
            window.TimeFrameForTest(false);

            var frame = Assert.Single(frames);
            Assert.Equal(1, frame.FrameNumber);
        }
        finally
        {
            window.FrameTimed -= frames.Add;
        }
    }
}
