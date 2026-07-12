using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Color = Darkraise.Win32UI.Graphics.Color;

namespace Darkraise.Tests.Win32UI;

[Collection("ThemeManager")]
public class BoxModelRendererTests
{
    public BoxModelRendererTests() => ThemeManager.Initialize();

    private sealed class BoxModelControl : Control
    {
        public Color BgColor { get; set; } = new(100, 100, 100);
        public bool ContentPainted { get; private set; }
        public Rectangle? ContentArea { get; private set; }

        public BoxModelControl()
        {
            UsesBoxModel = true;
        }

        protected override BoxStyle ComputeBoxStyle() =>
            new()
            {
                Background = BgColor,
                Radius = new CornerRadius(8f),
                BorderColor = new Color(200, 200, 200),
                BorderWidth = 1f,
            };

        protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
        {
            ContentPainted = true;
            ContentArea = contentArea;
        }

        public override Size MeasureOverride(Size available) => new(100, 40);

        public override void ArrangeOverride(Rectangle bounds) { }

        protected override string GetWindowClassName() => "BoxModelTestControl";
    }

    private sealed class LegacyControl : Control
    {
        public bool LegacyPainted { get; private set; }

        protected internal override void OnPaint(PaintEventArgs e)
        {
            LegacyPainted = true;
        }

        public override Size MeasureOverride(Size available) => new(100, 40);

        public override void ArrangeOverride(Rectangle bounds) { }

        protected override string GetWindowClassName() => "LegacyTestControl";
    }

    [Fact]
    public void BoxModelControl_UsesBoxModel_IsTrue()
    {
        var ctrl = new BoxModelControl();
        Assert.True(ctrl.UsesBoxModel);
    }

    [Fact]
    public void LegacyControl_UsesBoxModel_IsFalse()
    {
        var ctrl = new LegacyControl();
        Assert.False(ctrl.UsesBoxModel);
    }

    [Fact]
    public void ComputeBoxStyle_ReturnsConfiguredStyle()
    {
        var ctrl = new BoxModelControl { BgColor = new Color(255, 0, 0) };
        // Force style computation via reflection (InvalidateBoxStyle is protected)
        typeof(Control)
            .GetMethod("InvalidateBoxStyle", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(ctrl, [true, StateChangeKind.Toggle]);

        var style = ctrl.CurrentBoxStyle;
        Assert.Equal(new Color(255, 0, 0), style.Background);
        Assert.Equal(8f, style.Radius.Uniform);
        Assert.Equal(1f, style.BorderWidth);
    }
}
