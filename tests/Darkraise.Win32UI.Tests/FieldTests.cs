namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class FieldTests
{
    private const int W = 400;
    private const int H = 120;

    public FieldTests() => ThemeManager.Initialize();

    private static Field Hosted(Field field)
    {
        var host = new Panel();
        host.Add(field);
        host.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(host);
        host.ArrangeOverride(new Rectangle(0, 0, W, H));
        return field;
    }

    private static System.Collections.Generic.List<RecordingDrawingContext.RecordedText> Paint(Field field)
    {
        var host = (Panel)field.Parent!;
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(host, ctx, W, H);
        return ctx.Texts;
    }

    // ── Defaults ──

    [Fact]
    public void Default_Orientation_IsVertical() => Assert.Equal(Orientation.Vertical, new Field().Orientation);

    [Fact]
    public void Default_LabelWidth_IsZero() => Assert.Equal(0, new Field().LabelWidth);

    [Fact]
    public void Default_LabelAlign_IsStart() => Assert.Equal(LabelAlign.Start, new Field().LabelAlign);

    [Fact]
    public void Default_LabelTextAlign_IsLeft() => Assert.Equal(LabelTextAlign.Left, new Field().LabelTextAlign);

    // ── Vertical strip reservation (today's byte-for-byte numbers: 22px top label strip,
    // 20px bottom footer strip). Pins the pre-orientation Field exactly. ──

    [Fact]
    public void Vertical_LabelAndFooter_ReservesTopAndBottomStrips()
    {
        var field = Hosted(new Field { Label = "Label", Hint = "Hint text" });
        Assert.Equal(new Padding(0, 22, 0, 20), field.Padding);
    }

    [Fact]
    public void Vertical_LabelOnly_ReservesTopStripOnly()
    {
        var field = Hosted(new Field { Label = "Label" });
        Assert.Equal(new Padding(0, 22, 0, 0), field.Padding);
    }

    [Fact]
    public void Vertical_HintOnly_ReservesBottomStripOnly()
    {
        var field = Hosted(new Field { Hint = "Hint text" });
        Assert.Equal(new Padding(0, 0, 0, 20), field.Padding);
    }

    [Fact]
    public void Vertical_NoLabelNoFooter_ReservesNothing()
    {
        var field = Hosted(new Field());
        Assert.Equal(Padding.Zero, field.Padding);
    }

    // ── Vertical paint positions ──

    [Fact]
    public void Vertical_Label_PaintsInTopStrip()
    {
        var field = Hosted(new Field { Label = "Label", Hint = "Hint text" });
        var t = ThemeManager.Current;
        var label = Assert.Single(Paint(field), x => x.Text == "Label");

        Assert.Equal(0f, label.X);
        Assert.Equal(0f, label.Y);
        Assert.Equal(400f, label.W);
        Assert.Equal(18f, label.H);
        Assert.Equal(0, label.HAlign);
        Assert.Equal(1, label.VAlign);
        Assert.Equal(1, label.FontStyle);
        Assert.Equal(t.FontSizeSm, label.FontSize);
        Assert.Equal(t.FontFamily, label.FontFamily);
        Assert.Equal(t.Foreground, label.Color);
    }

    // ── Vertical LabelTextAlign (Finding: the top strip spans contentArea.Width — the SAME width as
    // the input below it, not a narrower column — so Center/Right are just as meaningful here as in
    // Horizontal mode; the property is deliberately applied to Vertical too, not ignored). ──

    [Fact]
    public void Vertical_Label_TextAlignCenter_PaintsHAlignCenter()
    {
        var field = Hosted(
            new Field
            {
                LabelTextAlign = LabelTextAlign.Center,
                Label = "Label",
                Hint = "Hint text",
            }
        );
        var label = Assert.Single(Paint(field), x => x.Text == "Label");

        // IDrawingContext.DrawText hAlign convention: 0 = near, 1 = center, 2 = far.
        Assert.Equal(1, label.HAlign);
    }

    [Fact]
    public void Vertical_Label_TextAlignRight_PaintsHAlignRight()
    {
        var field = Hosted(
            new Field
            {
                LabelTextAlign = LabelTextAlign.Right,
                Label = "Label",
                Hint = "Hint text",
            }
        );
        var label = Assert.Single(Paint(field), x => x.Text == "Label");

        Assert.Equal(2, label.HAlign);
    }

    // ── Vertical LabelTextAlign vs. a narrower explicit-width Input (Critical review finding): Field
    // has no explicit width of its own, so a Stretch-aligned outer container (the framework default —
    // Control.StretchesCrossAxis, StackAlign.Stretch) stretches it to the full host width. But
    // StackLayout does NOT stretch a child with an explicit Width (HasExplicitWidth wins over Stretch),
    // so the Input can render narrower than Field's own content box — exactly the case below (Field
    // stretched to the 400px host, Input pinned at its own 320px). "The vertical strip already spans
    // the same width as the input" is therefore false in general: it only holds when the input has no
    // explicit width of its own. Left keeps the historical full-box width (byte-identical default,
    // since it always paints from the near edge regardless of box width); Center/Right instead track
    // the Input's own arranged width, or they would visually detach from the input they label. ──

    [Fact]
    public void Vertical_Label_TextAlignLeft_WithNarrowerInput_StaysAtFieldWidth()
    {
        var field = Hosted(
            new Field
            {
                Label = "Label",
                Input = new TextBox { Width = 320 },
            }
        );
        var label = Assert.Single(Paint(field), x => x.Text == "Label");

        // W = the host width (400) = Field's own stretched content-box, unaffected by the Input's
        // narrower 320px — exactly as before this property existed.
        Assert.Equal(400f, label.W);
    }

    [Fact]
    public void Vertical_Label_TextAlignCenter_WithNarrowerInput_TracksInputWidth()
    {
        var field = Hosted(
            new Field
            {
                LabelTextAlign = LabelTextAlign.Center,
                Label = "Label",
                Input = new TextBox { Width = 320 },
            }
        );
        var label = Assert.Single(Paint(field), x => x.Text == "Label");

        // W = the Input's own 320px, NOT Field's stretched 400px content box.
        Assert.Equal(320f, label.W);
    }

    [Fact]
    public void Vertical_Label_TextAlignRight_WithNarrowerInput_TracksInputWidth()
    {
        var field = Hosted(
            new Field
            {
                LabelTextAlign = LabelTextAlign.Right,
                Label = "Label",
                Input = new TextBox { Width = 320 },
            }
        );
        var label = Assert.Single(Paint(field), x => x.Text == "Label");

        Assert.Equal(320f, label.W);
    }

    [Fact]
    public void Vertical_Hint_PaintsUnderInput_Muted()
    {
        var field = Hosted(new Field { Label = "Label", Hint = "Hint text" });
        var t = ThemeManager.Current;
        var footer = Assert.Single(Paint(field), x => x.Text == "Hint text");

        Assert.Equal(0f, footer.X);
        Assert.Equal(102f, footer.Y);
        Assert.Equal(400f, footer.W);
        Assert.Equal(16f, footer.H);
        Assert.Equal(1, footer.VAlign);
        Assert.Equal(0, footer.FontStyle);
        Assert.Equal(t.ForegroundMuted, footer.Color);
    }

    [Fact]
    public void Vertical_Error_ReplacesHint_InDestructive()
    {
        var field = Hosted(
            new Field
            {
                Label = "Label",
                Hint = "Hint text",
                Error = "Error text",
            }
        );
        var t = ThemeManager.Current;
        var texts = Paint(field);

        Assert.DoesNotContain(texts, x => x.Text == "Hint text");
        var footer = Assert.Single(texts, x => x.Text == "Error text");
        Assert.Equal(102f, footer.Y);
        Assert.Equal(t.Destructive.Base, footer.Color);
    }

    [Fact]
    public void Vertical_Required_AppendsAsterisk()
    {
        var field = Hosted(new Field { Label = "Label", Required = true });
        Assert.Single(Paint(field), x => x.Text == "Label *");
    }

    // ── Horizontal strip reservation: a LEFT column of width LabelWidth, footer still under
    // the input column. ──

    [Fact]
    public void Horizontal_LabelAndFooter_ReservesLeftAndBottomStrips()
    {
        var field = Hosted(
            new Field
            {
                Orientation = Orientation.Horizontal,
                LabelWidth = 120,
                Label = "Label",
                Hint = "Hint text",
            }
        );
        Assert.Equal(new Padding(120, 0, 0, 20), field.Padding);
    }

    [Fact]
    public void Horizontal_LabelOnly_ReservesLeftStripOnly()
    {
        var field = Hosted(
            new Field
            {
                Orientation = Orientation.Horizontal,
                LabelWidth = 100,
                Label = "Label",
            }
        );
        Assert.Equal(new Padding(100, 0, 0, 0), field.Padding);
    }

    // ── Horizontal paint positions ──

    [Fact]
    public void Horizontal_Label_PaintsInLeftStrip_StartAligned()
    {
        var field = Hosted(
            new Field
            {
                Orientation = Orientation.Horizontal,
                LabelWidth = 120,
                LabelAlign = LabelAlign.Start,
                Label = "Label",
                Hint = "Hint text",
            }
        );
        var t = ThemeManager.Current;
        var label = Assert.Single(Paint(field), x => x.Text == "Label");

        Assert.Equal(0f, label.X);
        Assert.Equal(0f, label.Y);
        Assert.Equal(120f, label.W); // the left column
        Assert.Equal(100f, label.H); // spans the input column height (H - footer)
        Assert.Equal(0, label.HAlign);
        Assert.Equal(0, label.VAlign); // Start = top-aligned
        Assert.Equal(1, label.FontStyle);
        Assert.Equal(t.Foreground, label.Color);
    }

    [Fact]
    public void Horizontal_Label_CenterAligned_UsesVerticalCenter()
    {
        var field = Hosted(
            new Field
            {
                Orientation = Orientation.Horizontal,
                LabelWidth = 120,
                LabelAlign = LabelAlign.Center,
                Label = "Label",
                Hint = "Hint text",
            }
        );
        var label = Assert.Single(Paint(field), x => x.Text == "Label");

        Assert.Equal(0f, label.X);
        Assert.Equal(0f, label.Y);
        Assert.Equal(120f, label.W);
        Assert.Equal(100f, label.H);
        Assert.Equal(1, label.VAlign); // Center = middle of the input column
    }

    // ── Horizontal LabelTextAlign (Field-1: the label was always hAlign 0 — this is the new axis). ──

    [Fact]
    public void Horizontal_Label_TextAlignCenter_PaintsHAlignCenter()
    {
        var field = Hosted(
            new Field
            {
                Orientation = Orientation.Horizontal,
                LabelWidth = 120,
                LabelTextAlign = LabelTextAlign.Center,
                Label = "Label",
                Hint = "Hint text",
            }
        );
        var label = Assert.Single(Paint(field), x => x.Text == "Label");

        // IDrawingContext.DrawText hAlign convention: 0 = near, 1 = center, 2 = far.
        Assert.Equal(1, label.HAlign);
    }

    [Fact]
    public void Horizontal_Label_TextAlignRight_PaintsHAlignRight()
    {
        var field = Hosted(
            new Field
            {
                Orientation = Orientation.Horizontal,
                LabelWidth = 120,
                LabelTextAlign = LabelTextAlign.Right,
                Label = "Label",
                Hint = "Hint text",
            }
        );
        var label = Assert.Single(Paint(field), x => x.Text == "Label");

        Assert.Equal(2, label.HAlign);
    }

    [Fact]
    public void Horizontal_Label_TextAlignRight_StopsOneGapShortOfTheInput()
    {
        // Right-aligned text painted across the whole column would end flush against the input.
        var field = Hosted(
            new Field
            {
                Orientation = Orientation.Horizontal,
                LabelWidth = 120,
                LabelTextAlign = LabelTextAlign.Right,
                Label = "Label",
                Hint = "Hint text",
            }
        );
        var label = Assert.Single(Paint(field), x => x.Text == "Label");

        Assert.Equal(120f - ThemeTokens.FormLabelGap, label.W);
    }

    [Fact]
    public void Horizontal_Footer_StaysUnderInputColumn()
    {
        var field = Hosted(
            new Field
            {
                Orientation = Orientation.Horizontal,
                LabelWidth = 120,
                Label = "Label",
                Hint = "Hint text",
            }
        );
        var t = ThemeManager.Current;
        var footer = Assert.Single(Paint(field), x => x.Text == "Hint text");

        Assert.Equal(120f, footer.X); // starts at the input column, not the label column
        Assert.Equal(102f, footer.Y);
        Assert.Equal(280f, footer.W); // W - LabelWidth
        Assert.Equal(16f, footer.H);
        Assert.Equal(t.ForegroundMuted, footer.Color);
    }

    [Fact]
    public void Horizontal_Required_AppendsAsterisk()
    {
        var field = Hosted(
            new Field
            {
                Orientation = Orientation.Horizontal,
                LabelWidth = 120,
                Label = "Label",
                Required = true,
            }
        );
        Assert.Single(Paint(field), x => x.Text == "Label *");
    }

    [Fact]
    public void Horizontal_AutoLabelWidth_MeasuresLabelPlusGap()
    {
        var field = Hosted(new Field { Orientation = Orientation.Horizontal, Label = "Name" });
        var t = ThemeManager.Current;
        // The label paints at FontWeightBold (fontStyle: 1 in OnPaintContent), so the auto-measure
        // must reserve the column at that same weight — not the narrower regular weight.
        int expected =
            (int)MathF.Ceiling(ThemeRenderer.MeasureText("Name", t.FontSizeSm, t.FontWeightBold).Width)
            + ThemeTokens.FormLabelGap;

        Assert.Equal(new Padding(expected, 0, 0, 0), field.Padding);

        var label = Assert.Single(Paint(field), x => x.Text == "Name");
        Assert.Equal(0f, label.X);
        Assert.Equal((float)expected, label.W);
    }

    // ── Auto-measure weight (Finding 1): the label PAINTS bold (fontStyle: 1) but a naive auto-measure
    // at regular weight under-reserves the column for long labels, crowding/clipping the bold glyphs
    // against the input column. ──

    [Fact]
    public void Horizontal_AutoLabelWidth_ForLongLabel_ReservesEnoughForBoldRender()
    {
        const string longLabel = "Full Shipping Address Line";
        var field = Hosted(new Field { Orientation = Orientation.Horizontal, Label = longLabel });
        var t = ThemeManager.Current;

        float boldWidth = ThemeRenderer.MeasureText(longLabel, t.FontSizeSm, t.FontWeightBold).Width;
        float normalWidth = ThemeRenderer.MeasureText(longLabel, t.FontSizeSm).Width;
        // Sanity: bold must actually measure wider than normal for this label, otherwise the
        // assertion below would pass trivially regardless of which weight was used to measure.
        Assert.True(boldWidth > normalWidth, "test label must be wide enough for bold/normal widths to differ");

        // The reserved column (minus the FormLabelGap breathing room) must be at least as wide as
        // the label actually renders at (bold) — this fails against a normal-weight measure for a
        // sufficiently long label, and passes once the measure weight matches the paint weight.
        float reservedForLabel = field.Padding.Left - ThemeTokens.FormLabelGap;
        Assert.True(
            reservedForLabel >= boldWidth,
            $"reserved column ({reservedForLabel}px) must fit the bold-rendered label ({boldWidth}px)"
        );
    }

    // ── Theme-font resync (Finding 2): a runtime theme change (Density swap here) shifts FontSizeSm,
    // so a cached auto-measured column must re-resolve on OnThemeChanged — the hook the framework
    // already drives on every visual-tree control during a live theme switch (Window.RefreshThemeTree
    // et al.), simulated directly here per the existing convention (see e.g. BoxTests, ColorPickerTests). ──

    [Fact]
    public void Horizontal_AutoLabelWidth_ResyncsOnThemeChanged_AfterFontSizeChange()
    {
        var field = Hosted(new Field { Orientation = Orientation.Horizontal, Label = "Shipping Address" });
        int before = field.Padding.Left;

        ThemeManager.SetDensity(Density.Spacious); // widens FontSizeSm (12 -> 13)
        field.OnThemeChanged();

        var t = ThemeManager.Current;
        int expected =
            (int)MathF.Ceiling(ThemeRenderer.MeasureText("Shipping Address", t.FontSizeSm, t.FontWeightBold).Width)
            + ThemeTokens.FormLabelGap;

        Assert.Equal(expected, field.Padding.Left);
        Assert.NotEqual(before, field.Padding.Left);
    }

    [Fact]
    public void Vertical_Padding_StaysByteIdentical_AfterThemeChanged()
    {
        var field = Hosted(new Field { Label = "Label", Hint = "Hint text" });
        var before = field.Padding;

        ThemeManager.SetDensity(Density.Spacious);
        field.OnThemeChanged();

        Assert.Equal(before, field.Padding);
    }

    [Fact]
    public void Horizontal_FixedLabelWidth_Padding_StaysByteIdentical_AfterThemeChanged()
    {
        var field = Hosted(
            new Field
            {
                Orientation = Orientation.Horizontal,
                LabelWidth = 120,
                Label = "Label",
                Hint = "Hint text",
            }
        );
        var before = field.Padding;

        ThemeManager.SetDensity(Density.Spacious);
        field.OnThemeChanged();

        Assert.Equal(before, field.Padding);
    }

    // ── Trailing slot (P3 row 38: a per-row help glyph) ──

    private static Icon HelpGlyph() =>
        new()
        {
            Kind = IconKind.CircleHelp,
            Width = 22,
            Height = 16,
        };

    [Fact]
    public void Trailing_Null_LeavesTheInputAsTheOnlyChild()
    {
        var input = new TextBox();
        var field = Hosted(
            new Field
            {
                Orientation = Orientation.Horizontal,
                Label = "Speed",
                Input = input,
            }
        );

        Assert.Same(input, Assert.Single(field.Children));
        Assert.Same(input, field.Input);
    }

    [Fact]
    public void Trailing_Set_PutsTheGlyphRightOfTheInputOnOneRow()
    {
        var input = new TextBox();
        var glyph = HelpGlyph();
        var field = Hosted(
            new Field
            {
                Orientation = Orientation.Horizontal,
                Label = "Speed",
                Input = input,
                Trailing = glyph,
            }
        );

        // One row host, holding both — and Input still hands back the input, not the host.
        var row = Assert.Single(field.Children);
        Assert.NotSame(input, row);
        Assert.Same(input, field.Input);
        Assert.Contains(input, ((ContainerControl)row).Children);
        Assert.Contains(glyph, ((ContainerControl)row).Children);

        // The glyph sits at the right edge and the input stops short of it.
        Assert.True(glyph.X > input.X, $"glyph at {glyph.X}, input at {input.X}");
        Assert.True(input.X + input.Width <= glyph.X, $"input ends at {input.X + input.Width}, glyph starts at {glyph.X}");
    }

    [Fact]
    public void Trailing_ClearedAgain_RestoresTheBareInput()
    {
        // The slot must not be a one-way door: a row rebuilt without a glyph has to arrange exactly
        // as it did before the property existed, and the input must NOT have been disposed with the
        // host it was moved out of.
        var input = new TextBox();
        var field = Hosted(
            new Field
            {
                Orientation = Orientation.Horizontal,
                Label = "Speed",
                Input = input,
                Trailing = HelpGlyph(),
            }
        );

        field.Trailing = null;

        Assert.Same(input, Assert.Single(field.Children));
        Assert.Same(input, field.Input);
        Assert.False(input.IsDisposed);
    }

    [Fact]
    public void Trailing_DoesNotChangeTheLabelColumnOrTheFooterStrip()
    {
        var bare = Hosted(
            new Field
            {
                Orientation = Orientation.Horizontal,
                Label = "Speed",
                Hint = "px",
                Input = new TextBox(),
            }
        );
        var withGlyph = Hosted(
            new Field
            {
                Orientation = Orientation.Horizontal,
                Label = "Speed",
                Hint = "px",
                Input = new TextBox(),
                Trailing = HelpGlyph(),
            }
        );

        Assert.Equal(bare.Padding, withGlyph.Padding);
    }

    [Fact]
    public void Horizontal_EmptyLabelWithAnExplicitWidth_StillReservesTheColumn()
    {
        // A self-labelling control (a checkbox) carries no label text, but it still belongs in the
        // input column of the form it sits in. Before this, an empty label reserved nothing whatever
        // LabelWidth said, and the box sat flush with the labels of every row above it.
        var field = Hosted(
            new Field
            {
                Orientation = Orientation.Horizontal,
                Label = "",
                LabelWidth = 120,
                Input = new CheckBox { Text = "Is Player" },
            }
        );

        Assert.Equal(120, field.Padding.Left);

        // Paired positive: an empty label with no explicit width still reserves nothing, so the
        // change is opt-in and every existing unlabelled Field is untouched.
        var bare = Hosted(
            new Field
            {
                Orientation = Orientation.Horizontal,
                Label = "",
                Input = new CheckBox(),
            }
        );
        Assert.Equal(0, bare.Padding.Left);
    }

    // ── Ownership ──

    private sealed class DisposeProbe : Panel
    {
        public int DisposeCount { get; private set; }

        public bool Disposed => DisposeCount > 0;

        protected override void OnDisposing() => DisposeCount++;
    }

    [Fact]
    public void ReplacingAComposite_Input_DisposesItsDescendants()
    {
        var grandchild = new DisposeProbe();
        var composite = new Panel { Layout = new StackLayout(Orientation.Horizontal, 4) };
        composite.Add(grandchild);

        var field = Hosted(new Field { Label = "Bounds", Input = composite });
        field.Input = new TextBox();

        Assert.True(grandchild.Disposed);
    }

    /// <summary>
    /// Both setters express one ownership rule, so they have to agree that assigning what is already
    /// there is a no-op: disposing the subtree and letting RebuildRow re-add it would put a disposed
    /// control back in the visual tree.
    /// </summary>
    [Fact]
    public void AssigningTheSameInputAgain_LeavesItAlive()
    {
        var probe = new DisposeProbe();
        var field = Hosted(new Field { Label = "Name", Input = probe });

        field.Input = probe;

        Assert.Equal(0, probe.DisposeCount);
        Assert.Same(probe, field.Input);
        Assert.Same(probe, Assert.Single(field.Children));
    }

    [Fact]
    public void ReplacingTrailing_DisposesTheOutgoingControl()
    {
        var first = new DisposeProbe();
        var field = Hosted(
            new Field
            {
                Label = "Name",
                Input = new TextBox(),
                Trailing = first,
            }
        );

        field.Trailing = new Button { Text = "?" };

        Assert.True(first.Disposed);
    }

    [Fact]
    public void ReplacingTrailing_LeavesOnlyOneTrailingControlInTheRow()
    {
        var field = Hosted(
            new Field
            {
                Label = "Name",
                Input = new TextBox(),
                Trailing = new Button { Text = "a" },
            }
        );

        field.Trailing = new Button { Text = "b" };

        var row = Assert.IsType<Panel>(Assert.Single(field.Children));
        Assert.Equal(2, row.Children.Count);
    }

    [Fact]
    public void ClearingTrailing_DisposesTheOutgoingControlExactlyOnce()
    {
        var probe = new DisposeProbe();
        var field = Hosted(
            new Field
            {
                Label = "Name",
                Input = new TextBox(),
                Trailing = probe,
            }
        );

        field.Trailing = null;

        Assert.Equal(1, probe.DisposeCount);
        var input = Assert.Single(field.Children);
        Assert.IsType<TextBox>(input);
    }

    // ── Opt-in label trimming and tooltip ──

    [Fact]
    public void Default_ToolTip_IsNull_AndTrimLabel_IsFalse()
    {
        var field = new Field();

        Assert.Null(field.ToolTip);
        Assert.False(field.TrimLabel);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Horizontal_Label_PaintsWithTrim_OnlyWhenTrimLabelIsSet(bool trim)
    {
        var field = Hosted(
            new Field
            {
                Orientation = Orientation.Horizontal,
                LabelWidth = 40,
                Label = "Label",
                TrimLabel = trim,
            }
        );
        var label = Assert.Single(Paint(field), x => x.Text == "Label");

        Assert.Equal(trim, label.Trim);
    }

    [Fact]
    public void ToolTip_SetThenCleared_IsNull()
    {
        var field = new Field { ToolTip = "Full label" };
        Assert.Equal("Full label", field.ToolTip);

        field.ToolTip = null;

        Assert.Null(field.ToolTip);
    }
}
