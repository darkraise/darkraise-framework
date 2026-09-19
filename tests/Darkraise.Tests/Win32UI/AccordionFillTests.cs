namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class AccordionFillTests
{
    private const int Header = 40; // Accordion panes use Tokens.CellLg.
    private const int InnerH = 400;

    public AccordionFillTests() => ThemeManager.Initialize();

    private sealed class Probe(int desiredHeight) : Control
    {
        public Rectangle ArrangedBounds { get; private set; }

        public override Size MeasureOverride(Size available) => new(200, desiredHeight);

        public override void ArrangeOverride(Rectangle bounds) => ArrangedBounds = bounds;

        protected override string GetWindowClassName() => "AccordionFillProbe";
    }

    private static Window WireWindow()
    {
        var window = new Window { Width = 800, Height = 600 };
        window.SetFrameSchedulerForTest(new FrameScheduler(window));
        return window;
    }

    private static Accordion NewAccordion()
    {
        var acc = new Accordion
        {
            IsVisualNode = true,
            SingleExpansion = false,
            Width = 300,
            Height = InnerH,
        };
        return acc;
    }

    private static Collapsible Pane(Accordion acc, int index) => (Collapsible)acc.Children[index];

    private static void Tick(Collapsible pane, float ms) => ((IFrameTickable)pane).OnFrameTick(ms);

    [Fact]
    public void ClosedFillingPane_IsItsHeaderAlone()
    {
        var acc = NewAccordion();
        acc.AddPane("Fixed", new Probe(60), startOpen: true);
        acc.AddPane("Fills", new Probe(40), startOpen: false, fill: true);

        acc.PerformLayout();

        Assert.Equal(Header, Pane(acc, 1).Height);
    }

    [Fact]
    public void LoneFillingPane_ShrinksWithItsFraction_WhileClosing()
    {
        var acc = NewAccordion();
        acc.AddPane("Fixed", new Probe(60), startOpen: true);
        acc.AddPane("Fills", new Probe(40), startOpen: true, fill: true);
        acc.PerformLayout();
        var filler = Pane(acc, 1);
        int openHeight = filler.Height;
        filler.IsVisualNode = true;
        filler.OwnerWindow = WireWindow();

        filler.IsOpen = false;
        Tick(filler, ThemeManager.Current.MotionOpenMs * ThemeManager.Current.MotionExitFactor / 2f);
        acc.PerformLayout();

        int gap = ThemeManager.Current.SpacingXs;
        int pool = InnerH - gap - (Header + 60) - Header;
        int expected =
            Header
            + (int)
                MathF.Round(
                    MathF.Max(pool * filler.OpenFraction, (ThemeManager.Current.Cell * 2 - Header) * filler.OpenFraction)
                );
        Assert.InRange(filler.Height, Header + 1, openHeight - 1);
        Assert.InRange(filler.Height, expected - 1, expected + 1);
    }

    [Fact]
    public void TwoFillers_TradeHeight_AndAlwaysFillThePanel()
    {
        var acc = NewAccordion();
        acc.AddPane("A", new Probe(40), startOpen: true, fill: true);
        acc.AddPane("B", new Probe(40), startOpen: true, fill: true);
        acc.PerformLayout();
        var a = Pane(acc, 0);
        var b = Pane(acc, 1);
        b.IsVisualNode = true;
        b.OwnerWindow = WireWindow();
        int gap = ThemeManager.Current.SpacingXs;

        b.IsOpen = false;
        float step = ThemeManager.Current.MotionOpenMs * ThemeManager.Current.MotionExitFactor / 5f;
        for (int i = 0; i < 5; i++)
        {
            Tick(b, step);
            acc.PerformLayout();
            Assert.Equal(InnerH, a.Height + b.Height + gap);
        }
        Assert.Equal(Header, b.Height);
    }

    [Fact]
    public void ClosingFiller_KeepsItsContentHeight_ForTheWholeTween()
    {
        var acc = NewAccordion();
        acc.AddPane("Fixed", new Probe(60), startOpen: true);
        var content = new Probe(40);
        acc.AddPane("Fills", content, startOpen: true, fill: true);
        acc.PerformLayout();
        var filler = Pane(acc, 1);
        int settledContent = content.ArrangedBounds.Height;
        filler.IsVisualNode = true;
        filler.OwnerWindow = WireWindow();

        filler.IsOpen = false;
        float step = ThemeManager.Current.MotionOpenMs * ThemeManager.Current.MotionExitFactor / 4f;
        for (int i = 0; i < 3; i++)
        {
            Tick(filler, step);
            acc.PerformLayout();
            Assert.Equal(settledContent, content.ArrangedBounds.Height);
        }
    }
}
