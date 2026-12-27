using Darkraise.Logging;

namespace Darkraise.Tests.Logging;

// How a process ends is for CrashLogProcessTests, which start another program to crash in it.
public class CrashLogTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 10, 12, 34, 56, 789, TimeSpan.Zero);

    [Fact]
    public void WriteTo_WritesTheErrorWithItsCause()
    {
        using var folder = new Folder();
        var error = new InvalidOperationException("outer", new ArgumentException("inner"));

        string? path = CrashLog.WriteTo(Path.Combine(folder.Path, "new"), error, Now);

        string text = File.ReadAllText(path!);
        Assert.Contains("2026-10-10 12:34:56.789", text);
        Assert.Contains("outer", text);
        Assert.Contains("inner", text);
    }

    [Fact]
    public void WriteTo_KeepsTheNewestAndLeavesOtherFilesAlone()
    {
        using var folder = new Folder();
        string other = Path.Combine(folder.Path, "0.log");
        File.WriteAllText(other, "");

        for (int i = 0; i < CrashLog.Kept + 3; i++)
            CrashLog.WriteTo(folder.Path, $"crash {i}", Now.AddMinutes(i));

        string[] crashes = Directory.GetFiles(folder.Path, "*.crash.log").Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(CrashLog.Kept, crashes.Length);
        Assert.Contains("crash 3", File.ReadAllText(crashes[0]));
        Assert.True(File.Exists(other));
    }

    [Fact]
    public void WriteTo_AFolderThatCannotBe_GivesNull()
    {
        using var folder = new Folder();
        string file = Path.Combine(folder.Path, "file");
        File.WriteAllText(file, "");

        Assert.Null(CrashLog.WriteTo(Path.Combine(file, "below"), "error", Now));
    }

    private sealed class Folder : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("crash-log-").FullName;

        public void Dispose() => Directory.Delete(Path, recursive: true);
    }
}
