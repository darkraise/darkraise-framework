namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Non-BMP characters occupy two UTF-16 code units. The caret, deletion, typing and column math
/// must all treat such a pair as one character, or the document gains lone surrogates.
/// </summary>
[Collection("ThemeManager")]
public class CodeDisplaySurrogatePairTests
{
    private const int Left = 0x25,
        Right = 0x27,
        Backspace = 0x08,
        Delete = 0x2E;

    // U+1F600 GRINNING FACE — one character, two code units.
    private const string Emoji = "\U0001F600";

    public CodeDisplaySurrogatePairTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static CodeDisplay Make(string code) =>
        new()
        {
            Code = code,
            ReadOnly = false,
            Width = 400,
            Height = 200,
        };

    private static void Type(CodeDisplay cd, string text)
    {
        foreach (var unit in text)
            cd.OnChar(unit);
    }

    [Fact]
    public void ArrowRight_StepsOverTheWholePair()
    {
        var cd = Make($"{Emoji}x");

        cd.HandleKey(Right, ctrl: false, shift: false);

        Assert.Equal(2, cd.CaretColumn);
    }

    [Fact]
    public void ArrowLeft_StepsOverTheWholePair()
    {
        var cd = Make($"{Emoji}x");
        cd.HandleKey(Right, false, false);
        cd.HandleKey(Right, false, false); // past the 'x'

        cd.HandleKey(Left, false, false);
        cd.HandleKey(Left, false, false);

        Assert.Equal(0, cd.CaretColumn);
    }

    [Fact]
    public void Backspace_DeletesTheWholePair_NotHalfOfIt()
    {
        var cd = Make(Emoji);
        cd.HandleKey(Right, false, false);

        cd.HandleKey(Backspace, false, false);

        Assert.Equal("", cd.Code);
    }

    [Fact]
    public void Delete_RemovesTheWholePair()
    {
        var cd = Make($"{Emoji}x");

        cd.HandleKey(Delete, false, false);

        Assert.Equal("x", cd.Code);
    }

    [Fact]
    public void Typing_InsertsTheRecombinedCharacter()
    {
        var cd = Make("");

        Type(cd, Emoji);

        Assert.Equal(Emoji, cd.Code);
    }

    [Fact]
    public void Undo_ReversesTheWholeTypedCharacter()
    {
        var cd = Make("");
        Type(cd, Emoji);

        cd.Undo();

        Assert.Equal("", cd.Code);
    }

    [Fact]
    public void LoneHighSurrogate_IsNotWrittenToTheDocument()
    {
        var cd = Make("");

        cd.OnChar(Emoji[0]); // high surrogate with no low surrogate following
        cd.OnChar('a');

        Assert.Equal("a", cd.Code);
    }
}
