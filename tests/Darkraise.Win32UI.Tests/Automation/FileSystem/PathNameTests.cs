using Darkraise.Win32UI.Automation.FileSystem;

namespace Darkraise.Win32UI.Tests.Automation.FileSystem;

public class PathNameTests
{
    [Fact]
    public void IsFullPath_AbsolutePath_ReturnsTrue()
    {
        Assert.True(PathName.IsFullPath(@"C:\Windows\System32"));
    }

    [Fact]
    public void IsFullPath_RelativePath_ReturnsFalse()
    {
        Assert.False(PathName.IsFullPath("relative/path"));
    }

    [Fact]
    public void IsFullPath_UncPath_ReturnsTrue()
    {
        Assert.True(PathName.IsFullPath(@"\\server\share\file.txt"));
    }

    [Fact]
    public void GetFileName_ReturnsFileName()
    {
        Assert.Equal("file.txt", PathName.GetFileName(@"C:\folder\file.txt"));
    }

    [Fact]
    public void GetFileName_NoExtension()
    {
        Assert.Equal("file", PathName.GetFileName(@"C:\folder\file"));
    }

    [Fact]
    public void GetFileNameWithoutExtension_RemovesExtension()
    {
        Assert.Equal("file", PathName.GetFileNameWithoutExtension(@"C:\folder\file.txt"));
    }

    [Fact]
    public void GetFileNameWithoutExtension_MultiDots()
    {
        Assert.Equal("archive.tar", PathName.GetFileNameWithoutExtension("archive.tar.gz"));
    }

    [Fact]
    public void GetExtension_ReturnsWithDot()
    {
        Assert.Equal(".txt", PathName.GetExtension("file.txt"));
    }

    [Fact]
    public void GetExtension_NoExtension_ReturnsEmpty()
    {
        Assert.Equal("", PathName.GetExtension("file"));
    }

    [Fact]
    public void GetDirectory_ReturnsParent()
    {
        var result = PathName.GetDirectory(@"C:\folder\subfolder\file.txt");
        Assert.Equal(@"C:\folder\subfolder", result);
    }

    [Fact]
    public void ChangeExtension_ChangesExtension()
    {
        Assert.Equal("file.md", PathName.ChangeExtension("file.txt", ".md"));
    }

    [Fact]
    public void ChangeExtension_AddsExtension()
    {
        Assert.Equal("file.txt", PathName.ChangeExtension("file", ".txt"));
    }

    [Fact]
    public void Combine_TwoParts()
    {
        var result = PathName.Combine("folder", "file.txt");
        Assert.Equal(Path.Combine("folder", "file.txt"), result);
    }

    [Fact]
    public void Combine_MultipleParts()
    {
        var result = PathName.Combine("a", "b", "c", "file.txt");
        Assert.Equal(Path.Combine("a", "b", "c", "file.txt"), result);
    }

    [Fact]
    public void Normalize_ResolvesFullPath()
    {
        var result = PathName.Normalize(".");
        Assert.True(Path.IsPathFullyQualified(result));
    }

    [Fact]
    public void Normalize_ResolvesDotDot()
    {
        var result = PathName.Normalize(@"C:\folder\subfolder\..\file.txt");
        Assert.Equal(@"C:\folder\file.txt", result);
    }

    [Fact]
    public void Expand_ExpandsEnvironmentVariable()
    {
        var result = PathName.Expand("%TEMP%");
        Assert.True(Path.IsPathFullyQualified(result));
        Assert.DoesNotContain("%", result);
    }

    [Fact]
    public void Expand_SystemRoot()
    {
        var result = PathName.Expand(@"%SystemRoot%\System32");
        Assert.True(Path.IsPathFullyQualified(result));
        Assert.DoesNotContain("%", result);
    }

    [Fact]
    public void GetTempPath_ReturnsExistingDirectory()
    {
        var temp = PathName.GetTempPath();
        Assert.True(Directory.Exists(temp));
    }

    [Fact]
    public void GetTempFileName_CreatesFile()
    {
        var tempFile = PathName.GetTempFileName();
        try
        {
            Assert.True(File.Exists(tempFile));
        }
        finally
        {
            File.Delete(tempFile);
        }
    }

    [Theory]
    [InlineData(@"C:\file.txt", true)]
    [InlineData("relative", false)]
    [InlineData(@".\file.txt", false)]
    [InlineData(@"D:\Users\test\docs", true)]
    public void IsFullPath_Various(string path, bool expected)
    {
        Assert.Equal(expected, PathName.IsFullPath(path));
    }

    [Theory]
    [InlineData("file.txt", ".txt")]
    [InlineData("archive.tar.gz", ".gz")]
    [InlineData("noext", "")]
    [InlineData(".hidden", ".hidden")]
    public void GetExtension_Various(string path, string expected)
    {
        Assert.Equal(expected, PathName.GetExtension(path));
    }
}
