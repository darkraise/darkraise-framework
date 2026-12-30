using Darkraise.Win32UI.Core;

namespace Darkraise.Win32UI.Tests;

public sealed class DropTextReaderTests
{
    [Theory]
    [InlineData(null, null)]
    [InlineData(" \r\n ", null)]
    [InlineData("https://site.test/a\0rest", "https://site.test/a")]
    [InlineData("\r\n  two words \nmore", "two words")]
    public void ALinkOrATextIsItsFirstLine(string? text, string? expected) =>
        Assert.Equal(expected, DropTextReader.FirstLine(text));

    [Fact]
    public void ADragWithoutDataHasNeither() => Assert.Empty(DropTextReader.ReadFilesOrLink(null));
}
