using Darkraise.Telegram.Models;

namespace Darkraise.Tests.Telegram.Models;

public class InputFileTests
{
    [Fact]
    public void FromFileId_SetsFileId()
    {
        var file = InputFile.FromFileId("abc123");

        Assert.True(file.IsFileId);
        Assert.False(file.IsUrl);
        Assert.False(file.IsStream);
        Assert.Equal("abc123", file.FileId);
        Assert.Null(file.Url);
        Assert.Null(file.Content);
    }

    [Fact]
    public void FromUrl_SetsUrl()
    {
        var file = InputFile.FromUrl("https://example.com/photo.jpg");

        Assert.False(file.IsFileId);
        Assert.True(file.IsUrl);
        Assert.False(file.IsStream);
        Assert.Equal("https://example.com/photo.jpg", file.Url);
    }

    [Fact]
    public void FromStream_SetsStreamAndFileName()
    {
        using var stream = new MemoryStream([1, 2, 3]);
        var file = InputFile.FromStream(stream, "test.jpg");

        Assert.False(file.IsFileId);
        Assert.False(file.IsUrl);
        Assert.True(file.IsStream);
        Assert.Same(stream, file.Content);
        Assert.Equal("test.jpg", file.FileName);
    }
}
