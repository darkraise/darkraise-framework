using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Dialogs;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

[Collection("ThemeManager")]
public class FileIconMapTests
{
    public FileIconMapTests() => ThemeManager.Initialize();

    // Expected category passed as a string — FileCategory is internal and can't be a public test parameter.
    [Theory]
    [InlineData("photo.png", "Image")]
    [InlineData("PHOTO.JPG", "Image")]
    [InlineData("main.cs", "Code")]
    [InlineData("data.json", "Code")]
    [InlineData("notes.md", "Document")]
    [InlineData("budget.xlsx", "Spreadsheet")]
    [InlineData("src.zip", "Archive")]
    [InlineData("song.mp3", "Audio")]
    [InlineData("clip.mp4", "Video")]
    [InlineData("manual.pdf", "Pdf")]
    [InlineData("binary.bin", "Generic")]
    [InlineData("Makefile", "Generic")]
    [InlineData(".gitignore", "Generic")]
    public void CategoryFor_MapsExtensions(string name, string expected) =>
        Assert.Equal(expected, FileIconMap.CategoryFor(name).ToString());

    [Fact]
    public void IconFor_ReturnsDistinctPinnedIconsPerCategory()
    {
        Assert.Equal(IconKind.FileImage, FileIconMap.IconFor(FileCategory.Image));
        Assert.Equal(IconKind.FileCode, FileIconMap.IconFor(FileCategory.Code));
        Assert.Equal(IconKind.FileSpreadsheet, FileIconMap.IconFor(FileCategory.Spreadsheet));
        Assert.Equal(IconKind.FileArchive, FileIconMap.IconFor(FileCategory.Archive));
        Assert.Equal(IconKind.File, FileIconMap.IconFor(FileCategory.Generic));
    }

    [Fact]
    public void ColorFor_UsesThemeTokens()
    {
        var t = ThemeManager.Current;
        Assert.Equal(t.Success.Base, FileIconMap.ColorFor(FileCategory.Image, t));
        Assert.Equal(t.Destructive.Base, FileIconMap.ColorFor(FileCategory.Pdf, t));
        Assert.Equal(t.ForegroundMuted, FileIconMap.ColorFor(FileCategory.Generic, t));
    }
}
