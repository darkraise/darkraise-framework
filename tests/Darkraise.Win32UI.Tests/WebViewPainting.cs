using System.Numerics;
using Darkraise.Css;
using Darkraise.Imaging.Testing;
using Darkraise.Layout.Painting;
using Darkraise.Layout.Text;
using Darkraise.Text.Fonts;
using Darkraise.Web;
using Darkraise.Win32UI.Controls.Web;
using Darkraise.Win32UI.Graphics;
using Color = Darkraise.Win32UI.Graphics.Color;
using CornerRadius = Darkraise.Layout.Painting.CornerRadius;

namespace Darkraise.Win32UI.Tests;

// What the painter's tests share: a page painted into a recorder, and items painted without one.
internal static class WebViewPainting
{
    internal const string Sheet = "<style>* { font-family: WebBox; } body { margin: 0; }</style>";

    internal const string RedPixels =
        "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAYAAABytg0kAAAAEUlEQVR4nGP4z8DwH4QZYAwAR8oH+WdZbrcAAAAASUVORK5CYII=";

    internal static readonly Color Blue = new(0, 0, 255);
    internal static readonly Color Red = new(255, 0, 0);
    internal static readonly Color ChromeAccent = new(0, 117, 255);

    internal static readonly Lazy<FontFace> BoxFont = new(() =>
        FontFile.Load(File.ReadAllBytes(VerificationAssets.Path("webview/WebBox.ttf"))).Faces[0]
    );

    // A page loaded through a manual host and painted once, with the measurer the painter draws through.
    internal sealed class Page : IDisposable
    {
        internal Page(string html, float width = 400, float height = 300)
        {
            Measurer = WebTextMeasurers.Wrap(new FontFileTextMeasurer(BoxFont.Value));
            Web = WebPage.Create(
                new WebPageOptions
                {
                    TextMeasurer = Measurer,
                    Media = new CssMedia { ViewportWidth = width, ViewportHeight = height },
                },
                Host
            );
            Task<WebLoadResult> load = Web.LoadHtml(Sheet + html, AppContext.BaseDirectory);
            Host.RunUntilIdle();
            Assert.True(load.IsCompletedSuccessfully);
            Assert.NotNull(Web.Update());
            Painter = new DisplayListPainter(Measurer);
        }

        internal ManualWebHost Host { get; } = new();

        internal WebPage Web { get; }

        internal IWebTextMeasurer Measurer { get; }

        internal DisplayListPainter Painter { get; }

        internal DisplayList List => Web.Frame!;

        // Runs background work (decodes) and paints the next frame of the page.
        internal void Settle()
        {
            Host.RunUntilIdle();
            Web.Update();
        }

        internal RecordingDrawingContext Paint(WebPaintOptions? options = null)
        {
            var context = new RecordingDrawingContext();
            Painter.Paint(context, List, Web.Images, options ?? new WebPaintOptions());
            return context;
        }

        internal T Item<T>(string id)
            where T : DisplayItem => List.Items.OfType<T>().First(item => item.Element?.Id == id);

        public void Dispose()
        {
            Painter.Dispose();
            Web.Dispose();
        }
    }

    internal static IWebTextMeasurer Measurer() => WebTextMeasurers.Wrap(new FontFileTextMeasurer(BoxFont.Value));

    // Paints items built by hand, for cases a page does not reach easily.
    internal static RecordingDrawingContext PaintItems(WebPaintOptions? options, params DisplayItem[] items)
    {
        var context = new RecordingDrawingContext();
        using var painter = new DisplayListPainter(Measurer());
        painter.Paint(context, new DisplayList(items, [], 400, 300), null, options ?? new WebPaintOptions());
        return context;
    }

    internal static DisplayColor Rgb(byte r, byte g, byte b, float a = 1) => new(r / 255f, g / 255f, b / 255f, a);

    internal static void Near(float expected, float actual) => Assert.InRange(actual, expected - 0.01f, expected + 0.01f);

    internal static void NearRect(DisplayRect expected, RecordingDrawingContext.RecordedRect actual)
    {
        Near(expected.X, actual.X);
        Near(expected.Y, actual.Y);
        Near(expected.Width, actual.W);
        Near(expected.Height, actual.H);
    }
}

internal static class RecordedRectExtensions
{
    internal static float Right(this RecordingDrawingContext.RecordedRect rect) => rect.X + rect.W;

    internal static float Bottom(this RecordingDrawingContext.RecordedRect rect) => rect.Y + rect.H;
}
