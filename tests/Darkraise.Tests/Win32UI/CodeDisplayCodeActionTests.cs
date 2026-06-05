namespace Darkraise.Tests.Win32UI;

using System.Collections.Generic;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeActions;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Controls.Diagnostics;
using Darkraise.Win32UI.Controls.Editing;
using Darkraise.Win32UI.Theming;

/// <summary>Quick fixes / code actions: the lightbulb, the Ctrl+. menu, and applying an action's edits.</summary>
[Collection("ThemeManager")]
public class CodeDisplayCodeActionTests
{
    private const int Enter = 0x0D,
        Esc = 0x1B,
        Down = 0x28,
        Period = 0xBE,
        VkZ = 0x5A;

    public CodeDisplayCodeActionTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static CodeDisplay Editor(string code = "") =>
        new()
        {
            Code = code,
            Language = CodeLanguage.CSharp,
            Width = 600,
            Height = 400,
            ReadOnly = false,
        };

    private static Diagnostic D(int line, int sc, int ec, string msg) =>
        new()
        {
            Line = line,
            StartColumn = sc,
            EndColumn = ec,
            Severity = DiagnosticSeverity.Warning,
            Message = msg,
        };

    private sealed class FixLineProvider : ICodeActionProvider
    {
        public IEnumerable<CodeAction> GetCodeActions(CodeActionContext c)
        {
            if (c.Diagnostics.Count == 0)
                yield break;
            yield return new CodeAction
            {
                Title = "Replace line",
                Kind = CodeActionKind.QuickFix,
                Edits =
                [
                    new CodeTextEdit
                    {
                        StartLine = c.Line,
                        StartColumn = 0,
                        EndLine = c.Line,
                        EndColumn = c.LineText.Length,
                        NewText = "fixed",
                    },
                ],
            };
        }
    }

    [Fact]
    public void ApplyEdits_MultipleEdits_AreOneUndoUnit()
    {
        var cd = Editor("aaa\nbbb\nccc");
        cd.ApplyEdits([
            new CodeTextEdit
            {
                StartLine = 0,
                StartColumn = 0,
                EndLine = 0,
                EndColumn = 3,
                NewText = "X",
            },
            new CodeTextEdit
            {
                StartLine = 2,
                StartColumn = 0,
                EndLine = 2,
                EndColumn = 3,
                NewText = "Z",
            },
        ]);
        Assert.Equal("X\nbbb\nZ", cd.Code);
        cd.HandleKey(VkZ, ctrl: true, shift: false);
        Assert.Equal("aaa\nbbb\nccc", cd.Code);
    }

    [Fact]
    public void Lightbulb_VisibleWhenActionExists()
    {
        var cd = Editor("bad line");
        cd.SetDiagnostics([D(0, 0, 3, "x")]);
        cd.AddCodeActionProvider(new FixLineProvider());
        Assert.True(cd.DebugLightbulbVisible);
    }

    [Fact]
    public void Lightbulb_HiddenWithoutActions()
    {
        var cd = Editor("ok");
        cd.AddCodeActionProvider(new FixLineProvider()); // no diagnostics → provider returns nothing
        Assert.False(cd.DebugLightbulbVisible);
    }

    [Fact]
    public void CtrlDot_OpensMenu()
    {
        var cd = Editor("bad line");
        cd.SetDiagnostics([D(0, 0, 3, "x")]);
        cd.AddCodeActionProvider(new FixLineProvider());
        cd.HandleKey(Period, ctrl: true, shift: false);
        Assert.True(cd.DebugCodeActionMenuActive);
        Assert.Contains("Replace line", cd.DebugCodeActions());
    }

    [Fact]
    public void AcceptAction_AppliesEdits()
    {
        var cd = Editor("bad line");
        cd.SetDiagnostics([D(0, 0, 3, "x")]);
        cd.AddCodeActionProvider(new FixLineProvider());
        cd.ShowCodeActions();
        cd.HandleKey(Enter, false, false);
        Assert.Equal("fixed", cd.Code);
        Assert.False(cd.DebugCodeActionMenuActive);
    }

    [Fact]
    public void Escape_DismissesMenu()
    {
        var cd = Editor("bad line");
        cd.SetDiagnostics([D(0, 0, 3, "x")]);
        cd.AddCodeActionProvider(new FixLineProvider());
        cd.ShowCodeActions();
        cd.HandleKey(Esc, false, false);
        Assert.False(cd.DebugCodeActionMenuActive);
    }

    [Fact]
    public void Down_MovesSelection()
    {
        var cd = Editor("bad line");
        cd.SetDiagnostics([D(0, 0, 3, "x")]);
        cd.AddCodeActionProvider(new TwoActionProvider());
        cd.ShowCodeActions();
        Assert.Equal(0, cd.DebugCodeActionIndex);
        cd.HandleKey(Down, false, false);
        Assert.Equal(1, cd.DebugCodeActionIndex);
    }

    [Fact]
    public void Action_InvokeCallbackRuns()
    {
        var cd = Editor("x");
        int ran = 0;
        cd.AddCodeActionProvider(new CallbackProvider(() => ran++));
        cd.ShowCodeActions();
        cd.HandleKey(Enter, false, false);
        Assert.Equal(1, ran);
    }

    private sealed class TwoActionProvider : ICodeActionProvider
    {
        public IEnumerable<CodeAction> GetCodeActions(CodeActionContext c)
        {
            yield return new CodeAction { Title = "First" };
            yield return new CodeAction { Title = "Second" };
        }
    }

    private sealed class CallbackProvider(System.Action onRun) : ICodeActionProvider
    {
        public IEnumerable<CodeAction> GetCodeActions(CodeActionContext c)
        {
            yield return new CodeAction { Title = "Run", Invoke = onRun };
        }
    }
}
