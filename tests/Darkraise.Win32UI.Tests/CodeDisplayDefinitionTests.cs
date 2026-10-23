namespace Darkraise.Win32UI.Tests;

using System;
using System.Collections.Generic;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Controls.Navigation;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Go to Definition: the provider hook and where each kind of answer sends the caret or the host. A target in
/// this document moves the caret, a target in another document is the host's to open, and no target is a
/// message — the provider's own, or "No definition found" when nobody answered.
/// </summary>
[Collection("ThemeManager")]
public class CodeDisplayDefinitionTests
{
    public CodeDisplayDefinitionTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private const string Sample = "local function helper()\nend\n\nhelper()\ninst.AnimState:PlayAnimation(\"idle\")";

    private const string EngineMessage = "AnimState:PlayAnimation is defined by the game engine; it has no Lua source.";

    private sealed class Answer(DefinitionResult? result) : IDefinitionProvider
    {
        public List<DefinitionContext> Asked { get; } = [];

        public DefinitionResult? GetDefinition(DefinitionContext context)
        {
            Asked.Add(context);
            return result;
        }
    }

    private sealed class Outcome
    {
        public Outcome(CodeDisplay editor)
        {
            editor.DefinitionRequested += Requested.Add;
            editor.DefinitionMissed += Missed.Add;
        }

        public List<DefinitionResult> Requested { get; } = [];

        public List<string> Missed { get; } = [];
    }

    private static CodeDisplay Editor(string code = Sample, bool readOnly = true) =>
        new()
        {
            Code = code,
            Language = CodeLanguage.Lua,
            Width = 600,
            Height = 400,
            ReadOnly = readOnly,
        };

    /// <summary>Put the caret on (line, column) with the keys a reader would use.</summary>
    private static void Caret(CodeDisplay cd, int line, int column)
    {
        cd.HandleKey(0x24, ctrl: true, shift: false); // Ctrl+Home
        for (int i = 0; i < line; i++)
            cd.HandleKey(0x28, ctrl: false, shift: false); // Down
        for (int i = 0; i < column; i++)
            cd.HandleKey(0x27, ctrl: false, shift: false); // Right
    }

    [Fact]
    public void A30_AnAnswerInThisDocument_MovesTheCaretAndOpensNothing()
    {
        var cd = Editor();
        cd.AddDefinitionProvider(new Answer(DefinitionResult.InThisDocument(0, 15)));
        var outcome = new Outcome(cd);
        Caret(cd, 3, 2);

        cd.GoToDefinition();

        Assert.Equal((0, 15), (cd.CaretLine, cd.CaretColumn));
        Assert.False(cd.HasSelection);
        Assert.Empty(outcome.Requested);
        Assert.Empty(outcome.Missed);
    }

    [Fact]
    public void TheProviderIsAskedAboutTheCaretAndCanReadTheDocument()
    {
        var cd = Editor();
        var provider = new Answer(null);
        cd.AddDefinitionProvider(provider);
        Caret(cd, 3, 2);

        cd.GoToDefinition();

        var asked = Assert.Single(provider.Asked);
        Assert.Equal((3, 2), (asked.Line, asked.Column));
        Assert.Equal(5, asked.LineCount);
        Assert.Equal("helper()", asked.GetLine(3));
        Assert.Equal(CodeLanguage.Lua, asked.Language);
    }

    [Fact]
    public void AJumpInThisDocument_ScrollsTheTargetIntoView()
    {
        var lines = new List<string>();
        for (int i = 0; i < 300; i++)
            lines.Add("line" + i);
        var cd = Editor(string.Join("\n", lines));
        cd.LayoutForTest();
        cd.AddDefinitionProvider(new Answer(DefinitionResult.InThisDocument(250, 2)));

        cd.GoToDefinition();

        Assert.Equal((250, 2), (cd.CaretLine, cd.CaretColumn));
        Assert.True(cd.ScrollYForTest > 0, "the target line is far below the first screen");
    }

    [Fact]
    public void AnOutOfRangeTarget_IsClampedToTheDocument()
    {
        var cd = Editor();
        cd.AddDefinitionProvider(new Answer(DefinitionResult.InThisDocument(99, 99)));

        cd.GoToDefinition();

        Assert.Equal((4, Sample.Split('\n')[4].Length), (cd.CaretLine, cd.CaretColumn));
    }

    [Fact]
    public void AJumpInThisDocument_LeavesOneCaret()
    {
        var cd = Editor(readOnly: false);
        cd.AddCaretBelow();
        Assert.Equal(2, cd.CaretCount);
        cd.AddDefinitionProvider(new Answer(DefinitionResult.InThisDocument(3, 0)));

        cd.GoToDefinition();

        Assert.Equal(1, cd.CaretCount);
        Assert.Equal(3, cd.CaretLine);
    }

    [Fact]
    public void AnAnswerInAnotherDocument_GoesToTheHostAndKeepsTheCaret()
    {
        var cd = Editor();
        cd.AddDefinitionProvider(new Answer(DefinitionResult.InDocument("scripts/components/health.lua", 41, 9)));
        var outcome = new Outcome(cd);
        Caret(cd, 4, 16);

        cd.GoToDefinition();

        var target = Assert.Single(outcome.Requested);
        Assert.Equal("scripts/components/health.lua", target.Document);
        Assert.Equal((41, 9), (target.Line, target.Column));
        Assert.Null(target.Message);
        Assert.Equal((4, 16), (cd.CaretLine, cd.CaretColumn));
        Assert.Empty(outcome.Missed);
    }

    [Fact]
    public void A35_AMissingAnswer_ReportsItsMessageAndKeepsTheCaret()
    {
        var cd = Editor();
        cd.AddDefinitionProvider(new Answer(DefinitionResult.Missing(EngineMessage)));
        var outcome = new Outcome(cd);
        Caret(cd, 4, 16);

        cd.GoToDefinition();

        Assert.Equal([EngineMessage], outcome.Missed);
        Assert.Equal((4, 16), (cd.CaretLine, cd.CaretColumn));
        Assert.Empty(outcome.Requested);
    }

    [Fact]
    public void A35_WithNoProvider_ItIsNoDefinitionFound()
    {
        var cd = Editor();
        var outcome = new Outcome(cd);

        cd.GoToDefinition();

        Assert.Equal(["No definition found"], outcome.Missed);
    }

    [Fact]
    public void A35_WhenEveryProviderPasses_ItIsNoDefinitionFound()
    {
        var cd = Editor();
        cd.AddDefinitionProvider(new Answer(null));
        cd.AddDefinitionProvider(new Answer(null));
        var outcome = new Outcome(cd);

        cd.GoToDefinition();

        Assert.Equal(["No definition found"], outcome.Missed);
    }

    [Fact]
    public void TheFirstAnswerWins_AndLaterProvidersAreNotAsked()
    {
        var cd = Editor();
        var passes = new Answer(null);
        var answers = new Answer(DefinitionResult.InThisDocument(0, 15));
        var later = new Answer(DefinitionResult.Missing("later"));
        cd.AddDefinitionProvider(passes);
        cd.AddDefinitionProvider(answers);
        cd.AddDefinitionProvider(later);
        var outcome = new Outcome(cd);

        cd.GoToDefinition();

        Assert.Single(passes.Asked);
        Assert.Single(answers.Asked);
        Assert.Empty(later.Asked);
        Assert.Empty(outcome.Missed);
        Assert.Equal((0, 15), (cd.CaretLine, cd.CaretColumn));
    }

    [Fact]
    public void ClearDefinitionProviders_LeavesNoAnswer()
    {
        var cd = Editor();
        cd.AddDefinitionProvider(new Answer(DefinitionResult.InThisDocument(0, 15)));
        cd.ClearDefinitionProviders();
        var outcome = new Outcome(cd);

        cd.GoToDefinition();

        Assert.Equal(["No definition found"], outcome.Missed);
        Assert.Equal((0, 0), (cd.CaretLine, cd.CaretColumn));
    }

    [Fact]
    public void TheResultFactories_SayWhatKindOfAnswerTheyAre()
    {
        var here = DefinitionResult.InThisDocument(3, 4);
        Assert.Null(here.Document);
        Assert.Null(here.Message);
        Assert.Equal((3, 4), (here.Line, here.Column));

        var missing = DefinitionResult.Missing("why");
        Assert.Null(missing.Document);
        Assert.Equal("why", missing.Message);

        Assert.Throws<ArgumentException>(() => DefinitionResult.InDocument("", 0, 0));
        Assert.Throws<ArgumentException>(() => DefinitionResult.Missing(""));
    }

    [Fact]
    public void GoToPosition_ClampsAndPlacesOneCaret()
    {
        var cd = new CodeDisplay { Code = "alpha\nbeta" };
        cd.GoToPosition(1, 2);
        Assert.Equal((1, 2), (cd.CaretLine, cd.CaretColumn));
        cd.GoToPosition(9, 99);
        Assert.Equal((1, 4), (cd.CaretLine, cd.CaretColumn));
    }
}
