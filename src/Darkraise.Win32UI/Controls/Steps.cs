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
            var bg = isCompleted || isActive ? Tokens.Primary.Base : Tokens.SurfaceRaised;
            var border = isActive ? Tokens.Primary.Base : (isCompleted ? Tokens.Primary.Base : Tokens.Border);
            ctx.FillRoundedRectWithBorder(cx, cy, circleSize, circleSize, 9999, bg, border, isActive ? 2f : 1f);

            // Step number
            var numColor = (isCompleted || isActive) ? Tokens.Primary.Foreground : Tokens.ForegroundMuted;
            ctx.DrawText(
                (i + 1).ToString(),
                Tokens.FontFamily,
                Tokens.FontSizeSm,
                fontStyle: 1,
                numColor,
                cx,
                cy,
                circleSize,
                circleSize,
                hAlign: 1,
                vAlign: 1
            );

            // Connector line to next step
            if (i < n - 1)
            {
                int lineY = cy + circleSize / 2;
                var lineColor = isCompleted ? Tokens.Primary.Base : Tokens.Border;
                ctx.FillRectangle(cx + circleSize, lineY - 1, gap, 2, lineColor);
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
}
