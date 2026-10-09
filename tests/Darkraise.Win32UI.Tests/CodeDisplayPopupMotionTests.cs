namespace Darkraise.Win32UI.Tests;

using System.Collections.Generic;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeActions;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Controls.Completion;
using Darkraise.Win32UI.Controls.Diagnostics;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Task 5.2b (C-5 motion half): the six CodeDisplay intelligence popups Pop in/out through the shared
/// <see cref="PopupMotion"/> state machine instead of the instant <c>_xxxActive</c> flip — 150ms in / 90ms
/// out (code.md:131-133), fade applied via an opacity layer at the shared chrome seam, the logical flag
/// still gating input the instant a popup closes while only the PAINT lingers through the leave fade.
/// </summary>
[Collection("ThemeManager")]
public class CodeDisplayPopupMotionTests
{
    private const int Down = 0x28,
        End = 0x23,
        F2 = 0x71,
        Esc = 0x1B;

    public CodeDisplayPopupMotionTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static CodeDisplay Editor(string code, bool readOnly = false) =>
        new()
        {
            Code = code,
            Language = CodeLanguage.CSharp,
            Width = 600,
            Height = 400,
            ReadOnly = readOnly,
        };

    private static void Tick(CodeDisplay cd, float deltaMs) => ((IFrameTickable)cd).OnFrameTick(deltaMs);

    private static RecordingDrawingContext Render(CodeDisplay cd)
    {
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(cd, ctx, cd.Width, cd.Height);
        return ctx;
    }

    private static float EnterMs(CodeDisplay _) => ThemeManager.Current.MotionStateMs;

    private static float ExitMs(CodeDisplay _) => ThemeManager.Current.MotionStateMs * ThemeManager.Current.MotionExitFactor;

    // ── Completion ──

    private static CodeDisplay CompletionEditor()
    {
        var cd = Editor("foobar\nfo");
        cd.HandleKey(End, false, false);
        cd.HandleKey(Down, false, false);
        cd.HandleKey(End, false, false);
        return cd;
    }

    [Fact]
    public void Completion_Open_EntersImmediately_PaintsWhileEntering()
    {
        var cd = CompletionEditor();
        cd.TriggerCompletion();
        Assert.Equal(PopupMotion.MotionState.Entering, cd.DebugCompletionMotionState);
        // Entering at progress 0 still paints — the chrome test suite's structural assertions hold
        // regardless of animation progress (opacity is a compositing layer, not a recorded rect color).
        var ctx = Render(cd);
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRectWithBorder" && r.Color == ThemeManager.Current.SurfaceOverlay);
    }

    [Fact]
    public void Completion_TickToEnterDuration_BecomesShown()
    {
        var cd = CompletionEditor();
        cd.TriggerCompletion();
        Tick(cd, EnterMs(cd) - 1f);
        Assert.Equal(PopupMotion.MotionState.Entering, cd.DebugCompletionMotionState);
        Tick(cd, 1f);
        Assert.Equal(PopupMotion.MotionState.Shown, cd.DebugCompletionMotionState);
    }

    [Fact]
    public void Completion_Close_LeavesAtExitDuration_InputDeadImmediately_PaintGatedOffAfter()
    {
        var cd = CompletionEditor();
        cd.TriggerCompletion();
        Tick(cd, EnterMs(cd)); // -> Shown
        int indexBeforeClose = cd.DebugCompletionIndex;

        cd.HandleKey(Esc, false, false); // dismiss -> logical flag clears now, fade starts
        Assert.False(cd.IsCompletionActive);
        Assert.Equal(PopupMotion.MotionState.Leaving, cd.DebugCompletionMotionState);

        // Input dies at logical close: Down would normally move the highlighted index.
        cd.HandleKey(Down, false, false);
        Assert.Equal(indexBeforeClose, cd.DebugCompletionIndex);

        Tick(cd, ExitMs(cd) - 1f);
        Assert.Equal(PopupMotion.MotionState.Leaving, cd.DebugCompletionMotionState);
        var midCtx = Render(cd);
        Assert.Contains(midCtx.Rects, r => r.Op == "FillRoundedRectWithBorder" && r.Color == ThemeManager.Current.SurfaceOverlay);

        Tick(cd, 1f); // -> Hidden
        Assert.Equal(PopupMotion.MotionState.Hidden, cd.DebugCompletionMotionState);
        var afterCtx = Render(cd);
        Assert.DoesNotContain(
            afterCtx.Rects,
            r => r.Op == "FillRoundedRectWithBorder" && r.Color == ThemeManager.Current.SurfaceOverlay
        );
    }

    [Fact]
    public void Completion_Refilter_WhileShown_DoesNotRestartEntrance()
    {
        var cd = Editor("apple\napricot\nap");
        cd.HandleKey(Down, false, false);
        cd.HandleKey(Down, false, false);
        cd.HandleKey(End, false, false);
        cd.TriggerCompletion();
        Tick(cd, EnterMs(cd) / 2f); // partway through the entrance
        Assert.Equal(PopupMotion.MotionState.Entering, cd.DebugCompletionMotionState);

        cd.OnChar('p'); // re-filters the list ("app" -> only "apple")
        Assert.Equal(PopupMotion.MotionState.Entering, cd.DebugCompletionMotionState); // not restarted
    }

    [Fact]
    public void Completion_PaintIsWrappedInAnOpacityLayer_WithTheEasedValue()
    {
        var cd = CompletionEditor();
        cd.TriggerCompletion();
        Tick(cd, EnterMs(cd) / 2f);
        var ctx = Render(cd);
        Assert.NotEmpty(ctx.OpacityPushes);
        // The eased opacity at a partial entrance is strictly between 0 and 1.
        Assert.All(ctx.OpacityPushes, o => Assert.InRange(o, 0.0001f, 0.9999f));
    }

    // ── Hover ──

    private sealed class WordHoverProvider(Dictionary<string, string> docs) : IHoverProvider
    {
        public HoverInfo? GetHover(HoverContext c) =>
            docs.TryGetValue(c.Word, out var d) ? new HoverInfo { Title = c.Word, Content = d } : null;
    }

    [Fact]
    public void Hover_Open_EntersImmediately_ThenBecomesShownAtEnterDuration()
    {
        var cd = Editor("foo bar");
        cd.AddHoverProvider(new WordHoverProvider(new() { ["foo"] = "the foo symbol" }));
        cd.DebugShowHover(0, 1);
        Assert.Equal(PopupMotion.MotionState.Entering, cd.DebugHoverMotionState);
        Tick(cd, EnterMs(cd));
        Assert.Equal(PopupMotion.MotionState.Shown, cd.DebugHoverMotionState);
        Assert.True(cd.DebugHoverActive);
    }

    [Fact]
    public void Hover_ClearDiagnostics_DismissesHoverOverDiagnostic_LeavesThenHides()
    {
        var cd = Editor("x = 1;");
        cd.SetDiagnostics([
            new Diagnostic
            {
                Line = 0,
                StartColumn = 0,
                EndColumn = 1,
                Severity = DiagnosticSeverity.Warning,
                Message = "bad",
            },
        ]);
        cd.DebugShowHover(0, 0);
        Assert.True(cd.DebugHoverActive);
        Tick(cd, EnterMs(cd));
        Assert.Equal(PopupMotion.MotionState.Shown, cd.DebugHoverMotionState);

        cd.ClearDiagnostics();
        Assert.False(cd.DebugHoverActive); // logical close is immediate
        Assert.Equal(PopupMotion.MotionState.Leaving, cd.DebugHoverMotionState);

        var midCtx = Render(cd);
        Assert.Contains(midCtx.Rects, r => r.Op == "FillRoundedRectWithBorder" && r.Color == ThemeManager.Current.SurfaceOverlay);

        Tick(cd, ExitMs(cd));
        Assert.Equal(PopupMotion.MotionState.Hidden, cd.DebugHoverMotionState);
        var afterCtx = Render(cd);
        Assert.DoesNotContain(
            afterCtx.Rects,
            r => r.Op == "FillRoundedRectWithBorder" && r.Color == ThemeManager.Current.SurfaceOverlay
        );
    }

    // ── Signature help ──

    private sealed class SubstringSigProvider : ISignatureHelpProvider
    {
        public SignatureHelp? GetSignatureHelp(SignatureHelpContext c) =>
            c.FunctionName == "Substring"
                ? new SignatureHelp
                {
                    Label = "Substring(int start, int length)",
                    Parameters =
                    [
                        new SignatureParameter { Label = "int start" },
                        new SignatureParameter { Label = "int length" },
                    ],
                }
                : null;
    }

    private static CodeDisplay SignatureEditor()
    {
        var cd = Editor("Substring");
        cd.AddSignatureHelpProvider(new SubstringSigProvider());
        cd.HandleKey(End, false, false);
        return cd;
    }

    [Fact]
    public void Signature_Open_Entering_ThenShown_ThenDismissLeaves_ThenHidden()
    {
        var cd = SignatureEditor();
        cd.OnChar('(');
        Assert.Equal(PopupMotion.MotionState.Entering, cd.DebugSignatureMotionState);
        Tick(cd, EnterMs(cd));
        Assert.Equal(PopupMotion.MotionState.Shown, cd.DebugSignatureMotionState);

        cd.OnChar(')'); // closes the call -> dismisses
        Assert.False(cd.DebugSignatureActive);
        Assert.Equal(PopupMotion.MotionState.Leaving, cd.DebugSignatureMotionState);

        Tick(cd, ExitMs(cd));
        Assert.Equal(PopupMotion.MotionState.Hidden, cd.DebugSignatureMotionState);
    }

    [Fact]
    public void Signature_ActiveParameterChange_WhileEntering_DoesNotRestart()
    {
        var cd = SignatureEditor();
        cd.OnChar('(');
        Tick(cd, EnterMs(cd) / 2f);
        Assert.Equal(PopupMotion.MotionState.Entering, cd.DebugSignatureMotionState);

        cd.OnChar('5');
        cd.OnChar(','); // advances the active parameter -> re-shows, must not restart
        Assert.Equal(1, cd.DebugSignatureActiveParam);
        Assert.Equal(PopupMotion.MotionState.Entering, cd.DebugSignatureMotionState); // still the same phase, not reset
    }

    // ── Code actions ──

    private static Diagnostic Warn(int line, int sc, int ec, string msg) =>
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
            yield return new CodeAction { Title = "Fix it", Kind = CodeActionKind.QuickFix };
        }
    }

    [Fact]
    public void CodeActionMenu_OpenCloseCycle_MatchesTheSharedMotionRules()
    {
        var cd = Editor("x = 1;");
        cd.SetDiagnostics([Warn(0, 0, 1, "bad")]);
        cd.AddCodeActionProvider(new FixLineProvider());
        cd.ShowCodeActions();
        Assert.Equal(PopupMotion.MotionState.Entering, cd.DebugCodeActionMotionState);
        Tick(cd, EnterMs(cd));
        Assert.Equal(PopupMotion.MotionState.Shown, cd.DebugCodeActionMotionState);

        cd.HandleKey(Esc, false, false);
        Assert.False(cd.DebugCodeActionMenuActive);
        Assert.Equal(PopupMotion.MotionState.Leaving, cd.DebugCodeActionMotionState);

        Tick(cd, ExitMs(cd));
        Assert.Equal(PopupMotion.MotionState.Hidden, cd.DebugCodeActionMotionState);
        var ctx = Render(cd);
        Assert.DoesNotContain(
            ctx.Rects,
            r => r.Op == "FillRoundedRectWithBorder" && r.Color == ThemeManager.Current.SurfaceOverlay
        );
    }

    // ── Go-to-Symbol ──

    private const string NestedSample = "class Foo\n{\n    void Bar()\n    {\n        x();\n    }\n}";

    [Fact]
    public void SymbolPicker_OpenCloseCycle_MatchesTheSharedMotionRules()
    {
        var cd = Editor(NestedSample);
        cd.HandleKey(0x4F, ctrl: true, shift: true); // Ctrl+Shift+O
        Assert.Equal(PopupMotion.MotionState.Entering, cd.DebugSymbolPickerMotionState);
        Tick(cd, EnterMs(cd));
        Assert.Equal(PopupMotion.MotionState.Shown, cd.DebugSymbolPickerMotionState);

        cd.HandleKey(Esc, false, false);
        Assert.False(cd.DebugSymbolPickerActive);
        Assert.Equal(PopupMotion.MotionState.Leaving, cd.DebugSymbolPickerMotionState);

        Tick(cd, ExitMs(cd));
        Assert.Equal(PopupMotion.MotionState.Hidden, cd.DebugSymbolPickerMotionState);
    }

    // ── Diff peek ──

    [Fact]
    public void DiffPeek_OpenCloseCycle_MatchesTheSharedMotionRules()
    {
        var cd = Editor("a\nX\nc", readOnly: true);
        cd.SetBaseline("a\nb\nc");
        cd.DebugTogglePeek(1);
        Assert.True(cd.DebugPeekActive);
        Assert.Equal(PopupMotion.MotionState.Entering, cd.DebugDiffPeekMotionState);
        Tick(cd, EnterMs(cd));
        Assert.Equal(PopupMotion.MotionState.Shown, cd.DebugDiffPeekMotionState);

        cd.DebugTogglePeek(1); // toggle closed
        Assert.False(cd.DebugPeekActive);
        Assert.Equal(PopupMotion.MotionState.Leaving, cd.DebugDiffPeekMotionState);

        var midCtx = Render(cd);
        Assert.Contains(midCtx.Rects, r => r.Op == "FillRoundedRectWithBorder" && r.Color == ThemeManager.Current.SurfaceOverlay);

        Tick(cd, ExitMs(cd));
        Assert.Equal(PopupMotion.MotionState.Hidden, cd.DebugDiffPeekMotionState);
        var afterCtx = Render(cd);
        Assert.DoesNotContain(
            afterCtx.Rects,
            r => r.Op == "FillRoundedRectWithBorder" && r.Color == ThemeManager.Current.SurfaceOverlay
        );
    }

    [Fact]
    public void DiffPeek_ReopenOnSameLine_WhileLeaving_ResumesInsteadOfRestarting()
    {
        var cd = Editor("a\nX\nc", readOnly: true);
        cd.SetBaseline("a\nb\nc");
        cd.DebugTogglePeek(1);
        Tick(cd, EnterMs(cd)); // -> Shown
        cd.DebugTogglePeek(1); // close -> Leaving
        Tick(cd, ExitMs(cd) / 2f); // partway through the leave
        Assert.Equal(PopupMotion.MotionState.Leaving, cd.DebugDiffPeekMotionState);

        cd.DebugTogglePeek(1); // reopen mid-fade
        Assert.Equal(PopupMotion.MotionState.Entering, cd.DebugDiffPeekMotionState);
        Assert.True(cd.DebugPeekActive);
    }
}
