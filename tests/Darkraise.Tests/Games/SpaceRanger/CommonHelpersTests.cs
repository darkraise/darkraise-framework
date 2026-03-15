using Darkraise.Games.SpaceRanger.Helpers;

namespace Darkraise.Tests.Games.SpaceRanger;

public sealed class CommonHelpersTests
{
    // =========== 1. IsRussian ===========

    [Theory]
    [InlineData("Привет мир", true)]
    [InlineData("Hello world", false)]
    [InlineData("Mixed Привет", true)]
    [InlineData("123 !@#", false)]
    [InlineData("", false)]
    public void IsRussian_DetectsCyrillicCharacters(string text, bool expected)
    {
        Assert.Equal(expected, CommonHelpers.IsRussian(text));
    }

    // =========== 2. CountWords ===========

    [Theory]
    [InlineData("hello world", 2)]
    [InlineData("one", 1)]
    [InlineData("one two three four", 4)]
    [InlineData("  spaced  out  ", 2)]
    [InlineData("tab\tseparated", 2)]
    [InlineData("newline\nseparated", 2)]
    public void CountWords_CountsCorrectly(string text, int expected)
    {
        Assert.Equal(expected, CommonHelpers.CountWords(text));
    }

    // =========== 3. IsSentence ===========

    [Theory]
    [InlineData("This is a full sentence here", true)]
    [InlineData("one two three four five", true)]
    [InlineData("only three words", false)]
    [InlineData("two words", false)]
    [InlineData("single", false)]
    public void IsSentence_RequiresMoreThanThreeWords(string text, bool expected)
    {
        Assert.Equal(expected, CommonHelpers.IsSentence(text));
    }

    // =========== 4. HasCode ===========

    [Theory]
    [InlineData("doSomething()", true)]
    [InlineData("Console.WriteLine(x)", true)]
    [InlineData("func(a, b)", true)]
    [InlineData("no code here", false)]
    [InlineData("just=value", false)]
    public void HasCode_DetectsFunctionCallPatterns(string text, bool expected)
    {
        Assert.Equal(expected, CommonHelpers.HasCode(text));
    }

    // =========== 5. HasTag ===========

    [Theory]
    [InlineData("<html>", true)]
    [InlineData("<div class='test'>", true)]
    [InlineData("no tags here", false)]
    [InlineData("", false)]
    public void HasTag_DetectsHtmlTags(string text, bool expected)
    {
        Assert.Equal(expected, CommonHelpers.HasTag(text));
    }

    // =========== 6. ExtractStringFromCode ===========

    [Fact]
    public void ExtractStringFromCode_ExtractsSingleQuotedStrings()
    {
        var code = "var x = 'hello'; var y = 'world';";
        var result = CommonHelpers.ExtractStringFromCode(code).ToList();

        Assert.Equal(2, result.Count);
        Assert.Contains("hello", result);
        Assert.Contains("world", result);
    }

    [Fact]
    public void ExtractStringFromCode_NoStrings_ReturnsEmpty()
    {
        var code = "var x = 42;";
        var result = CommonHelpers.ExtractStringFromCode(code);
        Assert.Empty(result);
    }

    // =========== 7. IsDatFile / IsTextFile ===========

    [Theory]
    [InlineData("main.dat", true)]
    [InlineData("MAIN.DAT", true)]
    [InlineData("main.txt", false)]
    [InlineData("file.exe", false)]
    public void IsDatFile_ChecksExtension(string path, bool expected)
    {
        Assert.Equal(expected, CommonHelpers.IsDatFile(path));
    }

    [Theory]
    [InlineData("notes.txt", true)]
    [InlineData("NOTES.TXT", true)]
    [InlineData("notes.dat", false)]
    [InlineData("file.exe", false)]
    public void IsTextFile_ChecksExtension(string path, bool expected)
    {
        Assert.Equal(expected, CommonHelpers.IsTextFile(path));
    }
}
