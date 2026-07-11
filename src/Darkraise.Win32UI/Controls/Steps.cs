namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Horizontal numbered progress indicator — mirrors the web template's
/// <c>&lt;Steps&gt;</c>. Renders N numbered circles connected by lines;
/// completed steps fill with the primary accent, the active step gets
/// a ring, and upcoming steps are outlined in the muted foreground.
/// </summary>
public class Steps : Control
{
    public Steps()
    {
        UsesBoxModel = true;
    }

    private string[] _labels = [];
    private int _currentStep;

    public string[] Labels
    {
        get => _labels;
        set
        {
            if (_labels == value)
                return;
            _labels = value;
            Invalidate();
        }
    }

    public int CurrentStep
    {
        get => _currentStep;
        set
        {
            if (_currentStep == value)
                return;
            _currentStep = value;
            Invalidate();
        }
    }

    protected override BoxStyle ComputeBoxStyle() => BoxStyle.Default;

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        if (Labels.Length == 0)
            return;
        int n = Labels.Length;
        int circleSize = 28;
        int labelOverhang = 30;
        int trackLeft = contentArea.X + labelOverhang;
        int trackWidth = contentArea.Width - labelOverhang * 2;
        int gap = (trackWidth - circleSize * n) / System.Math.Max(n - 1, 1);

        for (int i = 0; i < n; i++)
        {
            int cx = trackLeft + i * (circleSize + gap);
            int cy = contentArea.Y + (contentArea.Height - circleSize) / 2 - 12;
            bool isCompleted = i < CurrentStep;
            bool isActive = i == CurrentStep;

            // §2 current-item marker (design-system.md §2 / status.md "Steps" anatomy): the
            // CURRENT disc is bordered, not solid — solid Primary is reserved for the committed
            // DONE state. Three mutually exclusive recipes, each its own fill/border/glyph combo.
            if (isCompleted)
            {
                // Done: solid Primary disc; the number is replaced by a check glyph.
                ctx.FillRoundedRect(cx, cy, circleSize, circleSize, 9999, Tokens.Primary.Base);
                DrawCheck(ctx, cx + circleSize / 2f, cy + circleSize / 2f, Tokens.Primary.Foreground);
            }
            else if (isActive)
            {
                // Current: SurfaceRaised fill + 1px Primary border + Primary number (the §2 marker).
                ctx.FillRoundedRect(cx, cy, circleSize, circleSize, 9999, Tokens.SurfaceRaised);
                ctx.DrawRoundedRect(cx, cy, circleSize, circleSize, 9999, Tokens.Primary.Base, 1f);
                DrawNumber(ctx, i, cx, cy, circleSize, Tokens.Primary.Base, fontStyle: 1);
            }
            else
            {
                // Todo: transparent fill (border stroke only) + muted number.
                ctx.DrawRoundedRect(cx, cy, circleSize, circleSize, 9999, Tokens.Border, 1f);
                DrawNumber(ctx, i, cx, cy, circleSize, Tokens.ForegroundMuted, fontStyle: 0);
            }

            // Connector to the next step: a 1px pixel-snapped hairline inset SpacingSm off each
            // disc edge — the disc, not the line, marks the current step (status.md "Steps").
            if (i < n - 1)
            {
                int inset = Tokens.SpacingSm;
                float lineY = MathF.Round(cy + circleSize / 2f);
                var lineColor = isCompleted ? Tokens.Primary.Base : Tokens.Border;
                ctx.FillRectangle(cx + circleSize + inset, lineY, Math.Max(0, gap - inset * 2), 1f, lineColor);
            }

            // Label below
            ctx.DrawText(
                Labels[i],
                Tokens.FontFamily,
                Tokens.FontSizeSm,
                fontStyle: isActive ? 1 : 0,
                isActive ? Tokens.Foreground : Tokens.ForegroundMuted,
                cx - 30,
                cy + circleSize + 6,
                circleSize + 60,
                18,
                hAlign: 1,
                vAlign: 1
            );
        }
    }

    public override Layout.Size MeasureOverride(Layout.Size available)
    {
        return new Layout.Size(HasExplicitWidth ? Width : available.Width, HasExplicitHeight ? Height : 60);
    }

    private void DrawNumber(IDrawingContext ctx, int index, int cx, int cy, int circleSize, Color color, int fontStyle) =>
        ctx.DrawText(
            (index + 1).ToString(),
            Tokens.FontFamily,
            Tokens.FontSizeSm,
            fontStyle,
            color,
            cx,
            cy,
            circleSize,
            circleSize,
            hAlign: 1,
            vAlign: 1
        );

    // 12px check glyph (status.md "Steps" anatomy: "12px check glyph"), drawn from the same
    // 18-unit reference box as CircularProgressBar.DrawCheck / CheckGlyphPainter.DrawCheckmark.
    // Re-derived rather than called directly: both source methods are private/internal to their
    // own class and this task's scope is Steps.cs only.
    private static void DrawCheck(IDrawingContext ctx, float cx, float cy, Color color)
    {
        const float size = 12f;
        float x = cx - size / 2f;
        float y = cy - size / 2f;
        float scale = size / 18f;
        ctx.DrawLine(x + 4 * scale, y + 9 * scale, x + 7 * scale, y + 12 * scale, color, 2f);
        ctx.DrawLine(x + 7 * scale, y + 12 * scale, x + 13 * scale, y + 6 * scale, color, 2f);
    }
}
