using Darkraise.AotTests;

namespace Darkraise.Tests.Aot;

public sealed class CheckContextTests
{
    [Fact]
    public void WriteFile_writes_below_a_directory_it_created_making_the_folders_between()
    {
        using var context = new CheckContext();
        string directory = context.CreateTempDirectory();

        string path = context.WriteFile(directory, "Assets/Models/box.obj", "v 0 0 0\n"u8);

        Assert.Equal(Path.Combine(directory, "Assets", "Models", "box.obj"), path);
        Assert.Equal("v 0 0 0\n"u8.ToArray(), File.ReadAllBytes(path));
    }

    [Theory]
    [InlineData("../escaped.txt")]
    [InlineData("Assets/../../escaped.txt")]
    public void WriteFile_refuses_a_path_that_leaves_the_directory(string relativePath)
    {
        using var context = new CheckContext();
        string directory = context.CreateTempDirectory();

        Assert.Throws<ArgumentException>(() => context.WriteFile(directory, relativePath, [1]));
        Assert.False(File.Exists(Path.GetFullPath(Path.Combine(directory, relativePath))));
    }

    [Fact]
    public void WriteFile_refuses_a_directory_the_context_did_not_create()
    {
        using var context = new CheckContext();
        using var other = new CheckContext();
        string foreign = other.CreateTempDirectory();

        Assert.Throws<ArgumentException>(() => context.WriteFile(foreign, "file.txt", [1]));
        Assert.False(File.Exists(Path.Combine(foreign, "file.txt")));
    }
}
