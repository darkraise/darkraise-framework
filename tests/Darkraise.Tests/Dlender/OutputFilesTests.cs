using System.Diagnostics;
using Darkraise.Dlender;

namespace Darkraise.Tests.Dlender;

/// <summary>What a run leaves behind that fails, or that was killed, and what files are called.</summary>
public sealed class OutputFilesTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("dlender-files-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void A_run_that_fails_takes_the_folders_it_made_with_it_but_no_other()
    {
        Directory.CreateDirectory(In("there"));

        using (var files = new OutputFiles(null))
        {
            files.Write("a", In("there/new/deep/a.txt"), stream => stream.Write("a"u8));
            files.Write("b", In("there/new/b.txt"), stream => stream.Write("b"u8));
            Assert.True(Directory.Exists(In("there/new/deep")));
        }

        Assert.Equal(["there"], Left());
    }

    [Fact]
    public void A_folder_that_holds_something_of_another_run_stays()
    {
        using (var files = new OutputFiles(In("out")))
        {
            files.Write("a", "a.txt", stream => stream.Write("a"u8));
            File.WriteAllText(In("out/other.txt"), "other");
        }

        Assert.Equal(["out", "out/other.txt"], Left());
    }

    [Fact]
    public void A_folder_that_was_made_stays_with_the_files_that_are_kept()
    {
        using var files = new OutputFiles(In("out"));
        files.Write("a", "a.txt", stream => stream.Write("a"u8));
        files.Commit(CancellationToken.None);
        files.Keep();
        files.Dispose();

        Assert.Equal(["out", "out/a.txt", "out/dlender.lock"], Left());
    }

    [Fact]
    public void What_a_killed_run_left_of_the_same_file_is_taken_away_and_nothing_else()
    {
        int gone = Gone();
        string left = Waiting().Replace($"-{Environment.ProcessId}-", $"-{gone}-", StringComparison.Ordinal);
        string[] stay =
        [
            // Of a run that is still there, of another file, and what no run of this program has written.
            left.Replace($"-{gone}-", $"-{Environment.ProcessId}-9", StringComparison.Ordinal),
            "b" + left[1..],
            left.Replace(".new", ".old", StringComparison.Ordinal),
            left.Replace(".new", "x.new", StringComparison.Ordinal),
            "x" + left,
            "a.txt.new",
            $"a.txt.{gone}-1.new",
            "a.txt.2026-12.new",
            // Of another computer, where this number may be a run that is still there.
            $"a.txt.dlender-00000000-{gone}-1.new",
        ];
        foreach (string name in stay.Append(left).Append(left.Replace(".new", "7.new", StringComparison.Ordinal)))
            File.WriteAllText(In(name), name);

        using (var files = new OutputFiles(null))
        {
            files.Write("a", In("a.txt"), stream => stream.Write("a"u8));
            files.Commit(CancellationToken.None);
            files.Keep();
        }

        Assert.Equal(stay.Append("a.txt").Order(StringComparer.Ordinal), Left());
    }

    [Theory]
    [InlineData("arm_L", "arm_L")]
    [InlineData("foot.L", "foot.L")]
    [InlineData("tête-2", "tête-2")]
    public void A_name_of_letters_digits_and_the_signs_of_names_stays(string name, string file) =>
        Assert.Equal(file, OutputFiles.NameOf(name));

    [Fact]
    public void Two_names_that_would_look_the_same_become_two_files()
    {
        string[] names = ["arm L", "arm_L", "arm/L", "arm:L", "arm  L", "arm__L"];

        Assert.Equal(names.Length, names.Select(OutputFiles.NameOf).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(names, name => Assert.StartsWith("arm_", OutputFiles.NameOf(name), StringComparison.Ordinal));
    }

    /// <summary>What a file is called that this process has written beside <c>a.txt</c> and not put in place.</summary>
    private string Waiting()
    {
        using var files = new OutputFiles(null);
        files.Write("a", In("a.txt"), stream => stream.Write("a"u8));
        return Assert.Single(Left());
    }

    /// <summary>The number of a process that has ended.</summary>
    private static int Gone()
    {
        using Process process = Process.Start(
            new ProcessStartInfo("dotnet", "--version") { RedirectStandardOutput = true, UseShellExecute = false }
        )!;
        process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return process.Id;
    }

    private IEnumerable<string> Left() =>
        Directory
            .GetFileSystemEntries(_folder, "*", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(_folder, path).Replace('\\', '/'))
            .Order(StringComparer.Ordinal);

    private string In(string name) => Path.Combine(_folder, name);
}
