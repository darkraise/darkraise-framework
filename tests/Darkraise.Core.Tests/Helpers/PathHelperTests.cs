using Darkraise.Helpers;

namespace Darkraise.Tests.Helpers;

public sealed class PathHelperTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "drpathhelper_" + Guid.NewGuid().ToString("N"));

    public PathHelperTests()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Source, "payload");
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch { }
    }

    private string Source => Path.Combine(_dir, "source.txt");

    private string MissingSource => Path.Combine(_dir, "missing.txt");

    [Fact]
    public void A_bare_file_name_is_copied_into_the_current_directory()
    {
        var destination = "drcopy_" + Guid.NewGuid().ToString("N") + ".tmp";
        var copied = Path.Combine(Directory.GetCurrentDirectory(), destination);
        try
        {
            PathHelper.CopyFileSafe(Source, destination);

            Assert.True(File.Exists(copied));
            Assert.Equal("payload", File.ReadAllText(copied));
        }
        finally
        {
            File.Delete(copied);
        }
    }

    [Theory]
    [InlineData("empty", true)]
    [InlineData("empty", false)]
    [InlineData("root", true)]
    [InlineData("root", false)]
    [InlineData("null", true)]
    [InlineData("null", false)]
    public void An_empty_root_or_null_destination_throws(string destinationKind, bool sourceExists)
    {
        var source = sourceExists ? Source : MissingSource;
        var destination = destinationKind switch
        {
            "empty" => "",
            "root" => Path.GetPathRoot(Path.GetTempPath()),
            _ => null,
        };

        if (destination == null)
        {
            var error = Assert.Throws<ArgumentNullException>(() => PathHelper.CopyFileSafe(source, destination!));
            Assert.Equal("destFileName", error.ParamName);
        }
        else
        {
            var error = Assert.Throws<ArgumentException>(() => PathHelper.CopyFileSafe(source, destination));
            Assert.Equal("destFileName", error.ParamName);
        }

        Assert.Equal(new[] { Source }, Directory.GetFileSystemEntries(_dir));
    }

    [Fact]
    public void A_missing_source_creates_nothing()
    {
        PathHelper.CopyFileSafe(MissingSource, Path.Combine(_dir, "a", "b", "out.txt"));

        Assert.False(Directory.Exists(Path.Combine(_dir, "a")));
    }

    [Fact]
    public void Missing_destination_folders_are_created()
    {
        var destination = Path.Combine(_dir, "a", "b", "out.txt");

        PathHelper.CopyFileSafe(Source, destination);

        Assert.Equal("payload", File.ReadAllText(destination));
    }

    [Fact]
    public void An_existing_destination_throws_unless_overwrite_is_set()
    {
        var destination = Path.Combine(_dir, "out.txt");
        File.WriteAllText(destination, "old");

        Assert.Throws<IOException>(() => PathHelper.CopyFileSafe(Source, destination));
        Assert.Equal("old", File.ReadAllText(destination));

        PathHelper.CopyFileSafe(Source, destination, overwrite: true);
        Assert.Equal("payload", File.ReadAllText(destination));
    }
}
