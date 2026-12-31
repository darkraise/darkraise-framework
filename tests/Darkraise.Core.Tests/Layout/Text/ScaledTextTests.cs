using System.Globalization;
using Darkraise.Css;
using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Layout.Text;
using Darkraise.Tests.Web.Page;
using Darkraise.Text.Html.Core;
using Darkraise.Web;

namespace Darkraise.Tests.Layout.Text;

// Text on a scaled display: Chrome counts a font's heights, a bullet and a field's width in whole device pixels.
[Trait("Category", "Webview")]
public sealed class ScaledTextTests
{
    // Arial's line metrics, whose fractions of a pixel the box font lacks.
    private sealed class ArialMeasurer : ITextMeasurer
    {
        private readonly List<float> _sizes = [];

        public FontHandle ResolveFont(FontQuery query)
        {
            _sizes.Add(query.Size);
            return new FontHandle(_sizes.Count - 1);
        }

        public FontLineMetrics GetMetrics(FontHandle font)
        {
            float unit = _sizes[font.Value] / 2048;
            return new FontLineMetrics
            {
                Ascent = 1854 * unit,
                Descent = 434 * unit,
                LineGap = 67 * unit,
                XHeight = 1062 * unit,
                ZeroAdvance = 1139 * unit,
            };
        }

        public void MeasureRun(FontHandle font, ReadOnlySpan<char> text, Span<float> caretOffsets, out FontLineMetrics metrics)
        {
            metrics = GetMetrics(font);
            for (int i = 0; i <= text.Length; i++)
                caretOffsets[i] = i * metrics.ZeroAdvance;
        }
    }

    private static (HtmlDocument Document, DocumentLayout Layout) Load(string html, double ratio) =>
        WebUnitLayout.Load($"<body style='margin:0'>{html}", devicePixelRatio: ratio, measurer: new ArialMeasurer());

    // Heights in device pixels, from Chrome 150.
    [Theory]
    [InlineData(16, 1, 18)]
    [InlineData(16, 1.25, 23)]
    [InlineData(16, 1.5, 28)]
    [InlineData(16, 2, 37)]
    [InlineData(20, 1.25, 29)]
    [InlineData(13.3333, 1, 15)]
    [InlineData(13.3333, 1.25, 20)]
    [InlineData(13.3333, 1.5, 23)]
    public void A_normal_line_is_whole_device_pixels_high(double size, double ratio, float pixels)
    {
        (HtmlDocument document, DocumentLayout layout) = Load(
            string.Create(CultureInfo.InvariantCulture, $"<div id=d style='font-size:{size}px'>text</div>"),
            ratio
        );
        Assert.Equal(pixels, layout.BorderBox(document.GetElementById("d")!)!.Value.Height * ratio, 0.01);
    }

    // Baselines in device pixels, from Chrome 150.
    [Theory]
    [InlineData(16, "30px", 1, 20)]
    [InlineData(16, "30px", 2, 41)]
    [InlineData(16, "10px", 2, 21)]
    [InlineData(24, "30px", 1.5, 35)]
    [InlineData(13.3333, "1.4", 1.25, 17)]
    [InlineData(13.3333, "1.4", 2, 27)]
    public void A_baseline_is_on_a_whole_device_pixel(double size, string lineHeight, double ratio, float pixels)
    {
        (_, DocumentLayout layout) = Load(
            string.Create(CultureInfo.InvariantCulture, $"<div style='font-size:{size}px;line-height:{lineHeight}'>text</div>"),
            ratio
        );
        Assert.Equal(pixels, Assert.Single(layout.Paint().Items.OfType<TextRunItem>()).Baseline * ratio, 0.01);
    }

    // Left, top and size in device pixels, from Chrome 150.
    [Theory]
    [InlineData(16, 1, 24, 13, 5)]
    [InlineData(24, 1, 19, 13, 7)]
    [InlineData(24, 1.5, 31, 18, 11)]
    [InlineData(16, 2, 54, 27, 10)]
    public void A_bullet_is_whole_device_pixels(int size, double ratio, float left, float top, float side)
    {
        (_, DocumentLayout layout) = Load(
            $"<ul style='margin:0;padding:0 0 0 40px;line-height:30px;font-size:{size}px'><li>x</ul>",
            ratio
        );
        DisplayRect bounds = Assert.Single(layout.Paint().Items.OfType<MarkerItem>()).Bounds;
        Assert.Equal(left, bounds.X * ratio, 0.01);
        Assert.Equal(top, bounds.Y * ratio, 0.01);
        Assert.Equal(side, bounds.Width * ratio, 0.01);
        Assert.Equal(side, bounds.Height * ratio, 0.01);
    }

    // The field's height and the painted baseline of its text and of the label before it, from its top, from Chrome 150. A text
    // field takes the font's own line where its height is larger than the line height, or the font is no smaller.
    [Theory]
    [InlineData("<input value=H style='font: 16px Arial'>", 18, 14)]
    [InlineData("<input value=H style='font: 16px/24px Arial'>", 24, 17)]
    [InlineData("<input value=H style='font: 16px/22.5px Arial'>", 22.5f, 16)]
    [InlineData("<input value=H style='font: 15px/20.25px Arial'>", 20.25f, 15)]
    [InlineData("<input value=H style='font: 16px/16px Arial'>", 18, 14)]
    [InlineData("<input value=H style='font: 16px/16.99px Arial'>", 18, 14)]
    [InlineData("<input value=H style='font: 16px/17px Arial'>", 17, 14)]
    [InlineData("<input value=H style='font: 16px/19px Arial; height: 30px'>", 30, 20)]
    [InlineData("<input value=H style='font: 16px/20.25px Arial; height: 31px'>", 31, 21)]
    [InlineData("<input value=H style='font: 16px/20.25px Arial; min-height: 33px'>", 33, 21)]
    [InlineData("<input value=H style='font: 16px/19px Arial; height: 100%'>", 40, 25)]
    [InlineData("<input value=H style='font: 15px Arial; height: 30px'>", 30, 21)]
    [InlineData("<input value=H style='font: 14px Arial; height: 33px'>", 33, 22)]
    [InlineData("<input type=number value=1 style='font: 16px/20.25px Arial; height: 31px'>", 31, 21)]
    [InlineData("<input type=date value=2026-01-11 style='font: 16px/19px Arial'>", 21, 16)]
    [InlineData("<input type=date value=2026-01-11 style='font: 16px/20.25px Arial; height: 31px'>", 31, 20)]
    [InlineData("<select style='font: 16px/24px Arial'><option>H</select>", 19, 15)]
    [InlineData("<select style='font: 16px/24px Arial; height: 30px'><option>H</select>", 30, 21)]
    [InlineData("<select style='font: 16px/24px Arial; appearance: none'><option>H</select>", 24, 17)]
    [InlineData("<select style='font: 16px/22.5px Arial; appearance: none; height: 31px'><option>H</select>", 31, 20)]
    [InlineData("<select style='font: 16px/12px Arial; appearance: none'><option>H</select>", 12, 11)]
    public void A_field_and_its_label_stand_on_one_baseline(string field, float height, float baseline)
    {
        (WebPage page, _) = WebInteraction.Open(
            "<style>input, select { margin: 0; border: 0; padding: 0; width: 70px }</style>"
                + $"<div style='height: 40px; font: 16px Arial; white-space: nowrap'>H{field}</div>",
            new WebPageOptions { TextMeasurer = new ArialMeasurer() }
        );
        using (page)
        {
            HtmlDocument document = page.Document!;
            HtmlElement element = (document.QuerySelector("input") ?? document.QuerySelector("select"))!;
            LayoutRect box = page.Layout!.BorderBox(element)!.Value;
            Assert.Equal(height, box.Height, 0.01);
            List<TextRunItem> runs = [.. page.Frame!.Items.OfType<TextRunItem>()];
            Assert.Contains(runs, run => ReferenceEquals(run.Element, element));
            Assert.All(runs, run => Assert.Equal(baseline, MathF.Floor(run.Baseline + 0.5f) - box.Y));
        }
    }

    [Theory]
    [InlineData(1, 60)]
    [InlineData(1.5, 89)]
    public void A_field_is_whole_device_pixels_wide(double ratio, float pixels)
    {
        (HtmlDocument document, DocumentLayout layout) = Load(
            "<input id=i size=8 style='border:0;padding:0;font-size:13.3333px'>",
            ratio
        );
        Assert.Equal(pixels, layout.BorderBox(document.GetElementById("i")!)!.Value.Width * ratio, 0.01);
    }
}
