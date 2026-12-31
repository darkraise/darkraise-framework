using Darkraise.Win32UI.Core;

namespace Darkraise.Win32UI.Tests;

public sealed class DropTextReaderTests
{
    [Theory]
    [InlineData(null, null)]
    [InlineData(" \r\n ", null)]
    [InlineData("https://site.test/a\0rest", "https://site.test/a")]
    [InlineData("\r\n  http://site.test/ \nmore", "http://site.test/")]
    [InlineData("two words", null)]
    [InlineData("javascript:alert(1)", null)]
    [InlineData("file:///C:/secret.html", null)]
    [InlineData(@"C:\secret.html", null)]
    [InlineData(@"\\server\share\page.html", null)]
    [InlineData("https://site.test/\u0007", null)]
    public void OnlyAnAddressOfTheWebIsALink(string? text, string? expected) =>
        Assert.Equal(expected, DropTextReader.WebAddress(text));

    [Fact]
    public void ADragWithoutDataHasNeither() => Assert.Empty(DropTextReader.ReadFilesOrLink(null));
}
