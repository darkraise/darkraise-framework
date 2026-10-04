namespace Darkraise.Tests.Win32UI;

using System.Collections.Generic;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Controls.CodeLenses;
using Darkraise.Win32UI.Controls.InlayHints;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

/// <summary>Inlay hints (inline annotations) and code lens (above-line clickable rows).</summary>
[Collection("ThemeManager")]
public class CodeDisplayInlayHintTests
{
    private const int End = 0x23,
        Down = 0x28;

    public CodeDisplayInlayHintTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static CodeDisplay Editor(string code = "") =>
        new()
        {
            Code = code,
            Language = CodeLanguage.CSharp,
            Width = 600,
            Height = 400,
            ReadOnly = false,
        };

    private sealed class TypeHintProvider : IInlayHintProvider
    {
        public IEnumerable<InlayHint> GetInlayHints(InlayHintContext context)
        {
            yield return new InlayHint
            {
                Line = 0,
                Column = 5,
                Text = ": int",
                Kind = InlayHintKind.Type,
            };
        }
    }

    private sealed class RefLensProvider : ICodeLensProvider
    {
        public int Clicks;

        public IEnumerable<CodeLens> GetCodeLenses(CodeLensContext context)
        {
            yield return new CodeLens
            {
                Line = 1,
                Text = "2 references",
                Command = () => Clicks++,
            };
        }
    }

    [Fact]
    public void InlayHints_ReportedPerLine()
    {
        var cd = Editor("var x = 5;");
        cd.AddInlayHintProvider(new TypeHintProvider());
        var hints = cd.DebugInlayHints(0);
        Assert.Single(hints);
        Assert.Equal(": int", hints[0].Text);
        Assert.Empty(cd.DebugInlayHints(1));
    }

    [Fact]
    public void InlayHints_DoNotChangeDocumentText()
    {
        var cd = Editor("var x = 5;");
        cd.AddInlayHintProvider(new TypeHintProvider());
        _ = cd.DebugInlayHints(0);
        Assert.Equal("var x = 5;", cd.Code);
        Assert.Equal((0, 0), (cd.CaretLine, cd.CaretColumn));
    }

    [Fact]
    public void InlayHints_RecomputeAfterEdit()
    {
        var cd = Editor("var x = 5;");
        var provider = new CountingHintProvider();
        cd.AddInlayHintProvider(provider);
        _ = cd.DebugInlayHints(0);
        int firstCount = provider.Queries;
        cd.HandleKey(End, false, false);
        cd.OnChar(' '); // an edit dirties the cache
        _ = cd.DebugInlayHints(0);
        Assert.True(provider.Queries > firstCount);
    }

    [Fact]
    public void CodeLens_ReportedPerLine()
    {
        var cd = Editor("class C\n{\n}");
        cd.AddCodeLensProvider(new RefLensProvider());
        Assert.Equal(["2 references"], cd.DebugCodeLenses(1).ToArray());
        Assert.Empty(cd.DebugCodeLenses(0));
    }

    [Fact]
    public void CodeLens_ReservesAnnotationRow()
    {
        var cd = Editor("class C\n{\n}");
        Assert.Equal(3, cd.DebugVisibleLines().Count); // one row per line
        cd.AddCodeLensProvider(new RefLensProvider());
        Assert.Equal(4, cd.DebugVisibleLines().Count); // plus the reserved lens row above line 1
    }

    [Fact]
    public void CodeLens_DoesNotShiftCaretNavigation()
    {
        var cd = Editor("class C\n{\n}");
        cd.AddCodeLensProvider(new RefLensProvider());
        cd.HandleKey(End, ctrl: true, shift: false); // Ctrl+End → last line
        Assert.Equal((2, 1), (cd.CaretLine, cd.CaretColumn));
    }

    [Fact]
    public void CodeLens_VerticalMoveSkipsLensRow()
    {
        var cd = Editor("aaa\nbbb\nccc");
        cd.AddCodeLensProvider(new RefLensProvider()); // lens reserved above line 1
        cd.HandleKey(Down, false, false); // (0,0) → line 1 (must not land on the lens row at col -1)
        Assert.Equal(1, cd.CaretLine);
        Assert.True(cd.CaretColumn >= 0);
        cd.HandleKey(0x26, false, false); // Up → back to line 0, again skipping the lens row
        Assert.Equal(0, cd.CaretLine);
        Assert.True(cd.CaretColumn >= 0);
    }

    [Fact]
    public void CodeLens_ClickInvokesCommand()
    {
        var cd = Editor("class C\n{\n}");
        var provider = new RefLensProvider();
        cd.AddCodeLensProvider(provider);
        cd.DebugInvokeCodeLens(1);
        Assert.Equal(1, provider.Clicks);
    }

    private sealed class CountingHintProvider : IInlayHintProvider
    {
        public int Queries;

        public IEnumerable<InlayHint> GetInlayHints(InlayHintContext context)
        {
            Queries++;
            yield return new InlayHint
            {
                Line = 0,
                Column = 0,
                Text = "x",
            };
        }
    }

    private sealed class ToneHintProvider(InlayHintTone tone) : IInlayHintProvider
    {
        public string Label = "ok";

        public IEnumerable<InlayHint> GetInlayHints(InlayHintContext context)
        {
            yield return new InlayHint
            {
                Line = 0,
                Column = 0,
                Text = Label,
                Tone = tone,
            };
        }
    }

    private static RecordingDrawingContext Render(CodeDisplay cd)
    {
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(cd, ctx, cd.Width, cd.Height);
        return ctx;
    }

    [Fact]
    public void InlayHint_DefaultTone_KeepsTheMutedChip()
    {
        var cd = Editor("abc");
        cd.AddInlayHintProvider(new ToneHintProvider(InlayHintTone.Default));
        var ctx = Render(cd);
        var t = ThemeManager.Current;
        Assert.Contains(ctx.Texts, x => x.Text == "ok" && x.Color == t.ForegroundMuted);
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color == t.Surface3);
    }

    [Theory]
    [InlineData(InlayHintTone.Success)]
    [InlineData(InlayHintTone.Warning)]
    [InlineData(InlayHintTone.Destructive)]
    public void InlayHint_Tone_TintsTextAndWash(InlayHintTone tone)
    {
        var cd = Editor("abc");
        cd.AddInlayHintProvider(new ToneHintProvider(tone));
        var ctx = Render(cd);
        var t = ThemeManager.Current;
        var set = tone switch
        {
            InlayHintTone.Success => t.Success,
            InlayHintTone.Warning => t.Warning,
            _ => t.Destructive,
        };
        Assert.Contains(ctx.Texts, x => x.Text == "ok" && x.Color == set.Base);
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color == set.Base.WithAlpha(36));
    }

    [Fact]
    public void InvalidateInlayHints_RequeriesProviders()
    {
        var cd = Editor("abc");
        var provider = new ToneHintProvider(InlayHintTone.Default);
        cd.AddInlayHintProvider(provider);
        Assert.Equal("ok", cd.DebugInlayHints(0)[0].Text);
        provider.Label = "changed";
        Assert.Equal("ok", cd.DebugInlayHints(0)[0].Text);
        cd.InvalidateInlayHints();
        Assert.Equal("changed", cd.DebugInlayHints(0)[0].Text);
    }

    private sealed class ClickHintProvider : IInlayHintProvider
    {
        public int Clicks;
        public string? Tooltip = "Translated\nHello";
        public bool Clickable = true;
        public bool Present = true;

        public IEnumerable<InlayHint> GetInlayHints(InlayHintContext context)
        {
            if (!Present)
                yield break;
            yield return new InlayHint
            {
                Line = 0,
                Column = 4,
                Text = "tr",
                Tooltip = Tooltip,
                Click = Clickable ? () => Clicks++ : null,
            };
        }
    }

    private static (int X, int Y) HintCenter(CodeDisplay cd)
    {
        var (left, width, row) = cd.DebugInlayHintBounds(0)[0];
        return ((int)(left + width / 2), cd.DebugRowY(row) + 2);
    }

    [Fact]
    public void Click_OnHint_RunsItsAction_AndKeepsTheCaret()
    {
        var cd = Editor("Msg(\"hello\");");
        var provider = new ClickHintProvider();
        cd.AddInlayHintProvider(provider);
        Render(cd);
        var (x, y) = HintCenter(cd);
        cd.OnMouseDown(MouseButton.Left, x, y);
        Assert.Equal(1, provider.Clicks);
        Assert.Equal((0, 0), (cd.CaretLine, cd.CaretColumn));
    }

    [Fact]
    public void Click_BesideTheHint_PlacesTheCaret()
    {
        var cd = Editor("Msg(\"hello\");");
        var provider = new ClickHintProvider();
        cd.AddInlayHintProvider(provider);
        Render(cd);
        var (left, width, row) = cd.DebugInlayHintBounds(0)[0];
        cd.OnMouseDown(MouseButton.Left, (int)(left + width + 40), cd.DebugRowY(row) + 2);
        cd.OnMouseUp(MouseButton.Left, (int)(left + width + 40), cd.DebugRowY(row) + 2);
        Assert.Equal(0, provider.Clicks);
        Assert.True(cd.CaretColumn > 4);
    }

    [Fact]
    public void Cursor_OverAClickableHint_IsAHand()
    {
        var cd = Editor("Msg(\"hello\");");
        var provider = new ClickHintProvider();
        cd.AddInlayHintProvider(provider);
        Render(cd);
        var (x, y) = HintCenter(cd);
        cd.OnMouseMove(x, y);
        Assert.Equal(CursorType.Hand, cd.Cursor);
        provider.Clickable = false;
        cd.InvalidateInlayHints();
        cd.OnMouseMove(x, y);
        Assert.Equal(CursorType.IBeam, cd.Cursor);
    }

    [Fact]
    public void Hover_OverAHint_ShowsItsTooltip()
    {
        var cd = Editor("Msg(\"hello\");");
        cd.AddInlayHintProvider(new ClickHintProvider());
        Render(cd);
        var (x, y) = HintCenter(cd);
        cd.OnMouseMove(x, y);
        cd.DebugHoverTick();
        Assert.True(cd.DebugHoverActive);
        Assert.Equal("Translated\nHello", cd.DebugHoverInfo!.Content);
    }

    [Fact]
    public void Hover_LeavingAHintBeforeTheDwell_ShowsNothing()
    {
        var cd = Editor("Msg(\"hello\");");
        cd.AddInlayHintProvider(new ClickHintProvider());
        Render(cd);
        var (x, y) = HintCenter(cd);
        cd.OnMouseMove(x, y);
        cd.OnMouseMove(0, y);
        cd.DebugHoverTick();
        Assert.False(cd.DebugHoverActive);
    }

    [Fact]
    public void Hover_OverAHintWithoutTooltip_ShowsNothing()
    {
        var cd = Editor("Msg(\"hello\");");
        cd.AddInlayHintProvider(new ClickHintProvider { Tooltip = null });
        Render(cd);
        var (x, y) = HintCenter(cd);
        cd.OnMouseMove(x, y);
        cd.DebugHoverTick();
        Assert.False(cd.DebugHoverActive);
    }

    [Fact]
    public void Hover_ARefreshUnderAShownTooltip_ShowsTheNewText()
    {
        var cd = Editor("Msg(\"hello\");");
        var provider = new ClickHintProvider();
        cd.AddInlayHintProvider(provider);
        Render(cd);
        var (x, y) = HintCenter(cd);
        cd.OnMouseMove(x, y);
        cd.DebugHoverTick();
        provider.Tooltip = "Approved\nBye";
        cd.InvalidateInlayHints();
        Render(cd);
        Assert.True(cd.DebugHoverActive);
        Assert.Equal("Approved\nBye", cd.DebugHoverInfo!.Content);
    }

    [Fact]
    public void ClearInlayHintProviders_DismissesAChipHover()
    {
        var cd = Editor("Msg(\"hello\");");
        cd.AddInlayHintProvider(new ClickHintProvider());
        Render(cd);
        var (x, y) = HintCenter(cd);
        cd.OnMouseMove(x, y);
        cd.DebugHoverTick();
        Assert.True(cd.DebugHoverActive);
        cd.ClearInlayHintProviders();
        Assert.False(cd.DebugHoverActive);
    }

    [Fact]
    public void Hover_ARefreshThatRemovesTheChip_ClosesTheTooltip()
    {
        var cd = Editor("Msg(\"hello\");");
        var provider = new ClickHintProvider();
        cd.AddInlayHintProvider(provider);
        Render(cd);
        var (x, y) = HintCenter(cd);
        cd.OnMouseMove(x, y);
        cd.DebugHoverTick();
        provider.Present = false;
        cd.InvalidateInlayHints();
        Render(cd);
        Assert.False(cd.DebugHoverActive);
    }

    [Fact]
    public void HoverTick_AfterTheChipWentAway_ShowsNothing()
    {
        var cd = Editor("Msg(\"hello\");");
        var provider = new ClickHintProvider();
        cd.AddInlayHintProvider(provider);
        Render(cd);
        var (x, y) = HintCenter(cd);
        cd.OnMouseMove(x, y);
        provider.Present = false;
        cd.InvalidateInlayHints();
        cd.DebugHoverTick();
        Assert.False(cd.DebugHoverActive);
    }

    [Fact]
    public void InlayHintsOn_ReadsTheEditorsOwnHints()
    {
        var cd = Editor("var x = 5;");
        Assert.Empty(cd.InlayHintsOn(0));
        cd.AddInlayHintProvider(new TypeHintProvider());
        Assert.Equal([": int"], cd.InlayHintsOn(0).Select(h => h.Text).ToArray());
        Assert.Empty(cd.InlayHintsOn(1));
    }

    [Fact]
    public void Hover_PaintsItsPopupAtTheChipsLeftEdge()
    {
        var cd = Editor("Msg(\"hello\");");
        cd.AddInlayHintProvider(new ClickHintProvider());
        Render(cd);
        var (x, y) = HintCenter(cd);
        cd.OnMouseMove(x, y);
        cd.DebugHoverTick();
        var (left, _, _) = cd.DebugInlayHintBounds(0)[0];
        var ctx = Render(cd);
        float textX = ctx.Texts.Single(t => t.Text == "Translated").X;
        // The popup's text sits 8 px inside its left edge; the pop-in scale (0.98 at least) pulls it in by under 0.2 px.
        // PaintHover truncates the anchor to whole pixels (CodeDisplay.Completion.cs:496), so allow for up to one pixel below.
        Assert.InRange(textX, left + 6f, left + 8.5f);
    }

    private sealed class SameColumnProvider : IInlayHintProvider
    {
        public string First = "One";
        public string Second = "Two";

        public IEnumerable<InlayHint> GetInlayHints(InlayHintContext context)
        {
            yield return new InlayHint
            {
                Line = 0,
                Column = 4,
                Text = "a",
                Tooltip = First,
            };
            yield return new InlayHint
            {
                Line = 0,
                Column = 4,
                Text = "b",
                Tooltip = Second,
            };
        }
    }

    [Fact]
    public void Hover_ARefreshUnderTheSecondOfTwoChipsOnAColumn_StaysOnTheSecond()
    {
        var cd = Editor("Msg(\"hello\");");
        var provider = new SameColumnProvider();
        cd.AddInlayHintProvider(provider);
        Render(cd);
        var (left, width, row) = cd.DebugInlayHintBounds(0)[1];
        cd.OnMouseMove((int)(left + width / 2), cd.DebugRowY(row) + 2);
        cd.DebugHoverTick();
        Assert.Equal("Two", cd.DebugHoverInfo!.Content);
        provider.First = "One again";
        provider.Second = "Two again";
        cd.InvalidateInlayHints();
        Render(cd);
        Assert.Equal("Two again", cd.DebugHoverInfo!.Content);
    }

    [Fact]
    public void HintBounds_FollowEarlierHintsOnTheLine()
    {
        var cd = Editor("Msg(\"a\"); Msg(\"b\");");
        cd.AddInlayHintProvider(new TwoHintProvider());
        Render(cd);
        var bounds = cd.DebugInlayHintBounds(0);
        Assert.Equal(2, bounds.Count);
        Assert.True(bounds[1].Left >= bounds[0].Left + bounds[0].Width);
    }

    private sealed class TwoHintProvider : IInlayHintProvider
    {
        public IEnumerable<InlayHint> GetInlayHints(InlayHintContext context)
        {
            yield return new InlayHint
            {
                Line = 0,
                Column = 4,
                Text = "tr",
            };
            yield return new InlayHint
            {
                Line = 0,
                Column = 14,
                Text = "tr",
            };
        }
    }
}
