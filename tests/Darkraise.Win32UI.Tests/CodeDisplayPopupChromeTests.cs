namespace Darkraise.Win32UI.Tests;

using System.Collections.Generic;
using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeActions;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Controls.Completion;
using Darkraise.Win32UI.Controls.Diagnostics;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

/// <summary>
/// code.md's intelligence-popup anatomy (C-5 visual half): completion, hover, signature help, the
/// code-action menu, the Go-to-Symbol picker, diff peek, and the inline rename box all share one
/// chrome recipe — <c>SurfaceOverlay</c> fill, 1px <c>Border</c>, a Raise 2 shadow, and a per-popup
/// radius (code.md's own anatomy row, or <c>RadiusMd</c> where code.md is silent). No two of the seven
/// may diverge on fill/border/shadow-presence; only the radius varies.
/// </summary>
[Collection("ThemeManager")]
public class CodeDisplayPopupChromeTests
{
    private const int F2 = 0x71;
    private const int End = 0x23;

    public CodeDisplayPopupChromeTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static CodeDisplay Editor(string code, bool readOnly = false) =>
        new()
        {
            Code = code,
            Language = CodeLanguage.CSharp,
            Width = 600,
            Height = 400,
            ReadOnly = readOnly,
        };

    private static RecordingDrawingContext Render(CodeDisplay cd)
    {
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(cd, ctx, cd.Width, cd.Height);
        return ctx;
    }

    // Isolates the popup's own chrome fill from any other FillRoundedRectWithBorder in the same render
    // (e.g. the copy button) — SurfaceOverlay is exclusive to popup chrome per code.md.
    private static void AssertPopupChrome(RecordingDrawingContext ctx, float expectedRadius, string what)
    {
        var tokens = ThemeManager.Current;
        var chrome = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRectWithBorder" && r.Color == tokens.SurfaceOverlay);
        Assert.True(chrome.Color == tokens.SurfaceOverlay, $"{what}: fill must be SurfaceOverlay");
        Assert.True(chrome.BorderColor == tokens.Border, $"{what}: border must be Border");
        Assert.True(chrome.Thickness == 1f, $"{what}: border width must be 1px");
        Assert.True(chrome.Radius == expectedRadius, $"{what}: radius {chrome.Radius} != expected {expectedRadius}");
        Assert.True(ctx.Shadows.Count > 0, $"{what}: expected a Raise 2 shadow, found none");
    }

    // ── Completion popup: RadiusLg ──

    [Fact]
    public void Completion_UsesOverlayChrome_RadiusLg()
    {
        var cd = Editor("foobar\nfo");
        cd.HandleKey(End, false, false); // caret to end of the second line (Down not needed: caret starts line 0)
        cd.HandleKey(0x28, false, false); // Down -> line 1
        cd.HandleKey(End, false, false);
        cd.TriggerCompletion();
        Assert.True(cd.IsCompletionActive);
        var ctx = Render(cd);
        AssertPopupChrome(ctx, ThemeManager.Current.RadiusLg, "completion");
    }

    // ── Hover tooltip: RadiusMd ──

    private sealed class WordHoverProvider(Dictionary<string, string> docs) : IHoverProvider
    {
        public HoverInfo? GetHover(HoverContext c) =>
            docs.TryGetValue(c.Word, out var d) ? new HoverInfo { Title = c.Word, Content = d } : null;
    }

    [Fact]
    public void Hover_UsesOverlayChrome_RadiusMd()
    {
        var cd = Editor("foo bar");
        cd.AddHoverProvider(new WordHoverProvider(new() { ["foo"] = "the foo symbol" }));
        cd.DebugShowHover(0, 1);
        Assert.True(cd.DebugHoverActive);
        var ctx = Render(cd);
        AssertPopupChrome(ctx, ThemeManager.Current.RadiusMd, "hover");
    }

    private sealed class FixedHoverProvider(HoverInfo info) : IHoverProvider
    {
        public HoverInfo? GetHover(HoverContext c) => info;
    }

    [Fact]
    public void Hover_ProseContent_DrawsTheUiFont_WithBoldSpans_AndNoMarkers()
    {
        var cd = Editor("foo bar");
        cd.AddHoverProvider(
            new FixedHoverProvider(
                new HoverInfo
                {
                    Title = "string? FlowVars.FileName",
                    Content = "Flow variable **fileName** (text).",
                    ProseContent = true,
                }
            )
        );
        cd.DebugShowHover(0, 1);
        var ctx = Render(cd);
        var tokens = ThemeManager.Current;

        var title = Assert.Single(ctx.Texts, t => t.Text == "string? FlowVars.FileName");
        Assert.Equal(cd.FontFamily, title.FontFamily);
        var name = Assert.Single(ctx.Texts, t => t.Text == "fileName");
        Assert.Equal(1, name.FontStyle & 1);
        Assert.Equal(tokens.FontFamily, name.FontFamily);
        var before = Assert.Single(ctx.Texts, t => t.Text == "Flow variable ");
        Assert.Equal(0, before.FontStyle & 1);
        Assert.Equal(tokens.ForegroundMuted, before.Color);
        Assert.True(name.X > before.X);
        Assert.DoesNotContain(ctx.Texts, t => t.Text.Contains("**"));
    }

    [Fact]
    public void Hover_WithAnErrorSeverity_DrawsADestructiveBorder_AndForegroundText()
    {
        var cd = Editor("foo bar");
        cd.AddHoverProvider(
            new FixedHoverProvider(
                new HoverInfo
                {
                    Content = "**CS0103** bad",
                    ProseContent = true,
                    Severity = DiagnosticSeverity.Error,
                }
            )
        );
        cd.DebugShowHover(0, 1);
        var ctx = Render(cd);
        var tokens = ThemeManager.Current;

        var chrome = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRectWithBorder" && r.Color == tokens.SurfaceOverlay);
        Assert.Equal(tokens.Destructive.Base, chrome.BorderColor);
        Assert.Equal(tokens.Foreground, Assert.Single(ctx.Texts, t => t.Text == " bad").Color);
    }

    // ── Signature help: RadiusMd ──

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

    [Fact]
    public void Signature_UsesOverlayChrome_RadiusMd()
    {
        var cd = Editor("Substring");
        cd.AddSignatureHelpProvider(new SubstringSigProvider());
        cd.HandleKey(End, false, false);
        cd.OnChar('(');
        Assert.True(cd.DebugSignatureActive);
        var ctx = Render(cd);
        AssertPopupChrome(ctx, ThemeManager.Current.RadiusMd, "signature help");
    }

    // Register row 62 (v0.5 row 42): the active parameter is bold as well as in the keyword colour; bit 1 of
    // DrawText's fontStyle is bold (Direct2DDrawingContext reads (fontStyle & 1) != 0).
    [Fact]
    public void Signature_DrawsTheActiveParameterBold()
    {
        var cd = Editor("Substring");
        cd.AddSignatureHelpProvider(new SubstringSigProvider());
        cd.HandleKey(End, false, false);
        cd.OnChar('(');
        Assert.True(cd.DebugSignatureActive);
        var ctx = Render(cd);
        var active = Assert.Single(ctx.Texts, text => text.Text == "int start");
        Assert.NotEqual(0, active.FontStyle & 1);
        var label = Assert.Single(ctx.Texts, text => text.Text == "Substring(int start, int length)");
        Assert.Equal(0, label.FontStyle & 1);
    }

    // ── Code-action menu: code.md is silent on this popup's radius -> RadiusMd ──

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
            yield return new CodeAction { Title = "Fix it", Kind = CodeActionKind.QuickFix };
        }
    }

    [Fact]
    public void CodeActionMenu_UsesOverlayChrome_RadiusMd()
    {
        var cd = Editor("x = 1;");
        cd.SetDiagnostics([D(0, 0, 1, "bad")]);
        cd.AddCodeActionProvider(new FixLineProvider());
        cd.ShowCodeActions();
        Assert.True(cd.DebugCodeActionMenuActive);
        var ctx = Render(cd);
        AssertPopupChrome(ctx, ThemeManager.Current.RadiusMd, "code-action menu");
    }

    // ── Go-to-Symbol picker: RadiusLg ──

    private const string NestedSample = "class Foo\n{\n    void Bar()\n    {\n        x();\n    }\n}";

    [Fact]
    public void SymbolPicker_UsesOverlayChrome_RadiusLg()
    {
        var cd = Editor(NestedSample);
        cd.HandleKey(0x4F, ctrl: true, shift: true); // Ctrl+Shift+O
        Assert.True(cd.DebugSymbolPickerActive);
        var ctx = Render(cd);
        AssertPopupChrome(ctx, ThemeManager.Current.RadiusLg, "symbol picker");
    }

    // ── Diff peek: RadiusMd ──

    [Fact]
    public void DiffPeek_UsesOverlayChrome_RadiusMd()
    {
        var cd = Editor("a\nX\nc", readOnly: true);
        cd.SetBaseline("a\nb\nc");
        cd.DebugTogglePeek(1);
        Assert.True(cd.DebugPeekActive);
        var ctx = Render(cd);
        AssertPopupChrome(ctx, ThemeManager.Current.RadiusMd, "diff peek");
    }

    // ── Inline rename box: code.md is silent on this popup's radius -> RadiusMd ──

    [Fact]
    public void RenameBox_UsesOverlayChrome_RadiusMd()
    {
        var cd = Editor("foo = 1");
        cd.HandleKey(F2, false, false);
        Assert.True(cd.DebugRenameActive);
        var ctx = Render(cd);
        AssertPopupChrome(ctx, ThemeManager.Current.RadiusMd, "rename box");
    }

    [Fact]
    public void RenameBox_NeverPaintsTheOldPrimaryBorderedTreatment()
    {
        var cd = Editor("foo = 1");
        cd.HandleKey(F2, false, false);
        var ctx = Render(cd);
        var tokens = ThemeManager.Current;
        // The old recipe: Surface2 fill + 1.5px Primary border — replaced by the shared overlay chrome.
        Assert.DoesNotContain(
            ctx.Rects,
            r => r.Op == "FillRoundedRectWithBorder" && r.Color == tokens.Surface2 && r.BorderColor == tokens.Primary.Base
        );
    }
}
