namespace Darkraise.Win32UI.Tests.Layout;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class BoxInsetsTests
{
    public BoxInsetsTests() => ThemeManager.Initialize();

    private sealed class Probe : Control
    {
        private readonly BoxStyle _style;

        public Probe(BoxStyle style, bool boxModel = true)
        {
            _style = style;
            UsesBoxModel = boxModel;
        }

        public int StyleBuilds { get; private set; }

        public Rectangle PaintedContent { get; private set; }

        public Size Inflate(Size content) => InflateByBoxInsets(content);

        protected override BoxStyle ComputeBoxStyle()
        {
            StyleBuilds++;
            return _style;
        }

        protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea) =>
            PaintedContent = contentArea;

        protected override string GetWindowClassName() => "BoxInsetsProbe";
    }

    private static readonly Size Content = new(10, 20);

    [Fact]
    public void Padding_AddsItsEdges() =>
        Assert.Equal(new Size(14, 26), new Probe(BoxStyle.Default) { Padding = new Padding(1, 2, 3, 4) }.Inflate(Content));

    [Fact]
    public void AFractionalBorder_RoundsUpOnEachEdge() =>
        Assert.Equal(new Size(14, 24), new Probe(new BoxStyle { BorderWidth = 1.5f }).Inflate(Content));

    [Fact]
    public void APerEdgeBorder_AddsEachEdge() =>
        Assert.Equal(
            new Size(14, 26),
            new Probe(new BoxStyle { BorderThickness = new BorderThickness(1, 2, 3, 4) }).Inflate(Content)
        );

    [Fact]
    public void AConsumerBorderOverride_Counts()
    {
        var probe = new Probe(BoxStyle.Default) { BorderThickness = new BorderThickness(2f), Padding = new Padding(1) };

        Assert.Equal(new Size(16, 26), probe.Inflate(Content));
    }

    [Fact]
    public void AControlOffTheBoxModel_AddsOnlyItsPadding() =>
        Assert.Equal(
            new Size(12, 22),
            new Probe(new BoxStyle { BorderWidth = 3f }, boxModel: false) { Padding = new Padding(1) }.Inflate(Content)
        );

    [Fact]
    public void TheEmptyContent_IsTheInsetsAlone() =>
        Assert.Equal(
            new Size(6, 8),
            new Probe(new BoxStyle { BorderWidth = 1f }) { Padding = new Padding(2, 3) }.Inflate(Size.Empty)
        );

    [Fact]
    public void TheInflatedBox_HoldsExactlyTheContentBoxTheRendererPaints()
    {
        var probe = new Probe(new BoxStyle { BorderWidth = 1.5f }) { Padding = new Padding(1, 2, 3, 4) };

        var size = probe.Inflate(new Size(40, 30));
        VisualTreeRenderer.Render(probe, new RecordingDrawingContext(), size.Width, size.Height);

        Assert.Equal(new Rectangle(3, 4, 40, 30), probe.PaintedContent);
    }

    [Fact]
    public void RepeatedMeasures_ReuseTheCachedStyle()
    {
        var probe = new Probe(new BoxStyle { BorderWidth = 1f });

        probe.Inflate(Content);
        probe.Inflate(Content);
        probe.Inflate(Content);

        Assert.Equal(1, probe.StyleBuilds);
    }
}
