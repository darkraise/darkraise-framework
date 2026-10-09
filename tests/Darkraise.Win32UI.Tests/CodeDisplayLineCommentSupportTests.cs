namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// <see cref="CodeDisplay.ToggleLineComment"/> silently returns for a language with no line-comment
/// syntax: <c>LineCommentPrefix</c> (CodeDisplay.LineOps.cs:202-209) maps C-family languages,
/// Python/YAML/Bash and SQL, and falls through to null for everything else — including
/// <see cref="CodeLanguage.SrConfig"/> and <see cref="CodeLanguage.SrMessage"/>.
///
/// That is correct behaviour for the command, but a caller has no way to ask, so the modder's
/// editor toolbar renders an enabled "Toggle line comment (Ctrl+/)" button on every .cfg/.ini/.lng
/// /.txt/.dat file that does nothing when clicked. <see cref="CodeDisplay.SupportsLineComment"/>
/// is what lets a toolbar disable it instead of lying about it.
/// </summary>
[Collection("ThemeManager")]
public class CodeDisplayLineCommentSupportTests
{
    public CodeDisplayLineCommentSupportTests() =>
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static CodeDisplay Editor(CodeLanguage language, string text) =>
        new()
        {
            Language = language,
            Code = text,
            Width = 600,
            Height = 400,
            ReadOnly = false,
        };

    [Theory]
    [InlineData(CodeLanguage.SrScript)]
    [InlineData(CodeLanguage.CSharp)]
    [InlineData(CodeLanguage.Python)]
    [InlineData(CodeLanguage.Sql)]
    public void SupportsLineComment_IsTrueForALanguageWithAPrefix(CodeLanguage language) =>
        Assert.True(Editor(language, "one").SupportsLineComment);

    [Theory]
    [InlineData(CodeLanguage.SrConfig)]
    [InlineData(CodeLanguage.SrMessage)]
    public void SupportsLineComment_IsFalseForALanguageWithNone(CodeLanguage language) =>
        Assert.False(Editor(language, "one").SupportsLineComment);

    [Fact]
    public void SupportsLineComment_FollowsTheLanguage()
    {
        // The property is not latched at construction: an editor retargeted from a script to a
        // config must stop advertising the command.
        var editor = Editor(CodeLanguage.SrScript, "one");
        Assert.True(editor.SupportsLineComment);

        editor.Language = CodeLanguage.SrConfig;
        Assert.False(editor.SupportsLineComment);
    }

    [Fact]
    public void ToggleLineComment_DoesNothingWhereItIsUnsupported()
    {
        var config = Editor(CodeLanguage.SrConfig, "one");
        config.ToggleLineComment();
        Assert.Equal("one", config.Code);

        // Paired positive: the same call on a language that DOES support comments changes the text,
        // so the assertion above is about the language rather than about a command that never works.
        var script = Editor(CodeLanguage.SrScript, "one");
        script.ToggleLineComment();
        Assert.Equal("// one", script.Code);
    }
}
