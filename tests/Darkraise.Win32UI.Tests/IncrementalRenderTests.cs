namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Graphics.Direct2D;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class IncrementalRenderTests
{
    public IncrementalRenderTests() => D2DFactoryManager.Initialize();

    private sealed class Item : Control { }

    [Fact]
    public void OffscreenRowsOnlyTransformWhenOverflowCanReachTheViewport()
    {
        ThemeManager.Initialize();
        using var root = new Panel { IsVisualNode = true };
        var row = new Panel { Overflow = Overflow.Visible };
        var text = new Label { Text = "overflow" };
        root.Add(row);
        row.Add(text);
        row.ArrangeOverride(new Rectangle(0, 400, 100, 50));
        text.ArrangeOverride(new Rectangle(0, 0, 90, 24));
        using var outside = new RecordingDrawingContext();
        VisualTreeRenderer.Render(root, outside, 200, 100);
        Assert.Empty(outside.Texts);
        Assert.Equal(2, VisualTreeRenderer.CulledNodeCountForTest);
        Assert.Equal(0, outside.Translations);
        text.ArrangeOverride(new Rectangle(0, -390, 90, 24));
        using var visible = new RecordingDrawingContext();
        VisualTreeRenderer.Render(root, visible, 200, 100);
        Assert.Equal("overflow", Assert.Single(visible.Texts).Text);
        Assert.Equal(1, VisualTreeRenderer.CulledNodeCountForTest);
        root.DisposeChildren();
    }

    [Theory]
    [InlineData(6)]
    [InlineData(1024)]
    public void StackLayoutReusesTemporaryMeasurements(int count)
    {
        var children = Enumerable.Range(0, count).Select(_ => new Item { Width = 32, Height = 8 }).ToList();
        var layout = new StackLayout(Orientation.Vertical, 2);
        void Layout()
        {
            layout.Measure(children, new Size(120, 240), default);
            layout.Arrange(children, new Rectangle(0, 0, 120, 240), default);
        }
        for (int i = 0; i < 4; i++)
            Layout();
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 32; i++)
            Layout();
        long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        Assert.Equal((count - 1) * 10, children[^1].Y);
        Assert.True(bytes < 1024, $"Allocated {bytes} bytes in 32 layouts.");
        foreach (var child in children)
            child.Dispose();
    }

    [Fact]
    public void HighlightingRepeatedWordsDoesNotStoreEveryOffscreenOccurrence()
    {
        ThemeManager.Initialize();
        using var editor = new CodeDisplay
        {
            Code = string.Concat(Enumerable.Repeat("alpha\n", 20_000)),
            Width = 300,
            Height = 140,
            IsFocused = true,
            HighlightOccurrences = false,
        };
        var rect = new Rectangle(0, 0, 300, 140);
        using var measuring = new MeasuringDrawingContext();
        editor.OnPaintContent(measuring, rect);
        editor.HighlightOccurrences = true;
        long start = GC.GetAllocatedBytesForCurrentThread();
        editor.OnPaintContent(measuring, rect);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        Assert.True(bytes < 32_768, $"Allocated {bytes} bytes highlighting visible rows.");
        Assert.Equal(20_000, editor.DebugOccurrences().Count);
    }

    [Fact]
    public void ScrollingDoesNotSearchTheDocumentAgainForTheSameWord()
    {
        ThemeManager.Initialize();
        var lines = Enumerable.Repeat("alpha", 20_000).ToArray();
        lines[3] = "lone";
        lines[5] = "twin";
        lines[15_000] = "twin";
        using var editor = new CodeDisplay { Code = string.Join('\n', lines), ReadOnly = false };

        // A word that occurs once is never highlighted, and one search settles that.
        editor.SetCaretForTest(3, 2);
        Assert.Empty(editor.DebugOccurrences(0, 6));
        int scanned = editor.OccurrenceLinesScannedForTest;
        Assert.True(scanned >= lines.Length);
        Assert.Empty(editor.DebugOccurrences(1, 7));
        Assert.Empty(editor.DebugOccurrences(2, 8));
        Assert.Equal(scanned, editor.OccurrenceLinesScannedForTest);

        // A second occurrence far outside the view keeps the visible one highlighted while scrolling.
        editor.SetCaretForTest(5, 2);
        Assert.Equal([(5, 0, 4)], editor.DebugOccurrences(0, 6));
        scanned = editor.OccurrenceLinesScannedForTest;
        Assert.Equal([(5, 0, 4)], editor.DebugOccurrences(1, 7));
        Assert.Equal([(5, 0, 4)], editor.DebugOccurrences(2, 8));
        Assert.Equal(scanned + 14, editor.OccurrenceLinesScannedForTest);

        // An edit starts over: the lone word gains a twin.
        editor.SetCaretForTest(3, 2);
        Assert.Empty(editor.DebugOccurrences(0, 6));
        editor.SetCaretForTest(4, 5);
        editor.TypeText(" lone");
        editor.SetCaretForTest(3, 2);
        Assert.Equal([(3, 0, 4), (4, 6, 4)], editor.DebugOccurrences(0, 6));
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(1.5f)]
    public void DistantChangesLeaveTheCleanMiddleUntouched(float scale)
    {
        ThemeManager.Initialize();
        using var window = WindowTreeFixture.Create(480, 480);
        var a = new Label { Text = "a" };
        var b = new Label { Text = "b" };
        var middle = new Label { Text = "middle" };
        window.Add(a);
        window.Add(b);
        window.Add(middle);
        a.ArrangeOverride(new Rectangle(24, 24, 50, 24));
        b.ArrangeOverride(new Rectangle(404, 404, 50, 24));
        middle.ArrangeOverride(new Rectangle(210, 210, 70, 24));
        int pixels = (int)(480 * scale);
        using var canvas = D2DOffscreenHarness.CreateStandaloneRenderTarget(pixels);
        canvas.RenderTarget.SetDpi(96 * scale, 96 * scale);
        var first = canvas.Capture(ctx => window.RenderRegionForTest(ctx, 480, 480, null));
        a.Text = "aaa";
        b.Text = "bbb";
        var record = new RecordingDrawingContext();
        var region = ReadPair(pixels, (int)(100 * scale));
        Assert.True(region.CanSplit(new RECT(0, 0, pixels, pixels)));
        Assert.False(region.CanSplit(new RECT(0, 0, pixels + 1, pixels)));
        Assert.False(ReadPair(pixels, pixels / 2).CanSplit(new RECT(0, 0, pixels, pixels)));
        void Repaint(IDrawingContext context) => window.RenderSeparatedRegions(context, 480, 480, region, scale);
        Repaint(record);
        Assert.Equal(["aaa", "bbb"], record.Texts.Select(t => t.Text));
        var partial = canvas.Capture(Repaint);
        var full = canvas.Capture(ctx => window.RenderRegionForTest(ctx, 480, 480, null));
        Assert.NotEqual(first.Bgra, full.Bgra);
        Assert.Equal(full.Bgra, partial.Bgra);
    }

    private static UpdateRegion ReadPair(int size, int edge)
    {
        var one = NativeMethods.CreateRectRgn(0, 0, edge, edge);
        var two = NativeMethods.CreateRectRgn(size - edge, size - edge, size, size);
        try
        {
            const int union = 2;
            Assert.Equal(3, NativeMethods.CombineRgn(one, one, two, union));
            return UpdateRegion.Read(one);
        }
        finally
        {
            NativeMethods.DeleteObject(one);
            NativeMethods.DeleteObject(two);
        }
    }

    [Fact]
    public void RepeatedShortLabelsDoNotCompeteForOneAdmissionSlot()
    {
        ThemeManager.Initialize();
        int hits = 0;
        int admitted = 0;
        Assert.NotNull(
            ControlRasterizer.Render(
                120,
                30,
                (context, _, _) =>
                {
                    var ctx = Assert.IsType<Direct2DDrawingContext>(context);
                    string[] rows = Enumerable.Range(0, 320).Select(i => $"label {i}").ToArray();
                    void Draw()
                    {
                        foreach (var text in rows)
                            ctx.DrawText(text, "Segoe UI", 12, 0, new Color(32, 130, 240), 0, 0, 115, 24);
                    }
                    Draw();
                    admitted = ctx.LayoutCacheCountForTest;
                    Draw();
                    int previousHits = ctx.LayoutCacheHitsForTest;
                    Draw();
                    hits = ctx.LayoutCacheHitsForTest - previousHits;
                }
            )
        );
        Assert.True(admitted < 4);
        Assert.Equal(320, hits);
    }

    [Fact]
    public void MoreRecurringTextsThanTheCacheHoldsKeepItFullWithoutRebuilding()
    {
        ThemeManager.Initialize();
        const int capacity = Direct2DDrawingContext.MaxLayoutCacheEntries;
        Assert.NotNull(
            ControlRasterizer.Render(
                120,
                30,
                (context, _, _) =>
                {
                    var ctx = Assert.IsType<Direct2DDrawingContext>(context);
                    string[] Page(string name, int count) => Enumerable.Range(0, count).Select(i => $"{name} {i}").ToArray();
                    (int Hits, int Created) Draw(string[] rows)
                    {
                        int hits = ctx.LayoutCacheHitsForTest,
                            created = ctx.LayoutsCreatedForTest;
                        foreach (var text in rows)
                            ctx.DrawText(text, "Segoe UI", 12, 0, new Color(32, 130, 240), 0, 0, 115, 24);
                        return (ctx.LayoutCacheHitsForTest - hits, ctx.LayoutsCreatedForTest - created);
                    }

                    // Sixteen more recurring texts than fit: the cache fills once, and the rest draw directly.
                    var crowded = Page("crowded", capacity + 16);
                    Draw(crowded);
                    Assert.Equal((0, capacity), Draw(crowded));
                    for (int frame = 0; frame < 3; frame++)
                        Assert.Equal((capacity, 0), Draw(crowded));

                    // Layouts nobody draws any more still give way to a new page and to the old one coming back.
                    foreach (var page in new[] { Page("next", 300), crowded[..300] })
                    {
                        Draw(page);
                        Draw(page);
                        Assert.Equal((300, 0), Draw(page));
                    }
                    Assert.Equal(capacity, ctx.LayoutCacheCountForTest);
                }
            )
        );
    }

    [Fact]
    public void ReusedShapesMatchFreshPathsWhenMovedRecoloredAndRotated()
    {
        ThemeManager.Initialize();
        byte[] Paint(bool reuse)
        {
            var surface = ControlRasterizer.Render(
                280,
                90,
                (ctx, _, _) =>
                {
                    for (int i = 0; i < 5; i++)
                    {
                        var color = i % 2 == 0 ? new Color(200, 60, 30) : new Color(20, 60, 210);
                        float angle = i % 3 * 60 - 90;
                        var state = ctx.SaveState();
                        ctx.Translate(i * 54, 0);
                        if (reuse)
                        {
                            SpinnerArc.Draw(ctx, 6, 6, 36, 3, angle, color);
                            ShapePath.ClipRoundedRect(ctx, 4, 56, 42, 14, 5);
                        }
                        else
                        {
                            using var track = ctx.CreatePath();
                            track.AddEllipse(6, 6, 36, 36);
                            ctx.StrokePath(track, color.WithAlpha(48), 3, lineCap: 2);
                            float radians = angle * MathF.PI / 180f;
                            using var arc = ctx.CreatePath();
                            arc.MoveTo(24 + 18 * MathF.Cos(radians), 24 + 18 * MathF.Sin(radians));
                            arc.AddArc(6, 6, 36, 36, angle, 270);
                            ctx.StrokePath(arc, color, 3, lineCap: 2);
                            using var clip = ctx.CreatePath();
                            clip.AddRoundedRect(4, 56, 42, 14, 5);
                            ctx.SetClipPath(clip);
                        }
                        ctx.FillRectangle(0, 50, 50, 30, color);
                        ctx.RestoreState(state);
                    }
                },
                1.5f
            );
            Assert.True(surface.HasValue);
            Assert.Contains(surface.Value.Bgra, b => b != 0);
            return surface.Value.Bgra;
        }
        Assert.Equal(Paint(false), Paint(true));
    }

    [Fact]
    public void RepeatedAnimationShapesAvoidRecreatingNativePaths()
    {
        ThemeManager.Initialize();
        using var bar = new ProgressBar { Value = 60 };
        using var spinner = new Spinner();
        long allocated = 0;
        var image = ControlRasterizer.Render(
            180,
            60,
            (ctx, _, _) =>
            {
                var native = Assert.IsType<Direct2DDrawingContext>(ctx);
                void Bar() => bar.PaintContentForTest(ctx, new Rectangle(4, 4, 120, 12));
                void Spin()
                {
                    // 37 ms of a one second turn: a new start angle on every frame.
                    ((IFrameTickable)spinner).OnFrameTick(37);
                    spinner.PaintContentForTest(ctx, new Rectangle(130, 4, 40, 40));
                }
                for (int i = 0; i < 4; i++)
                {
                    Bar();
                    Spin();
                }
                int cached = native.ShapePathCountForTest;
                Assert.InRange(cached, 1, 4);
                long start = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 32; i++)
                    Bar();
                allocated = GC.GetAllocatedBytesForCurrentThread() - start;
                for (int i = 0; i < 100; i++)
                    Spin();
                // The track is reused; the turning arc is drawn once per angle and leaves nothing cached.
                Assert.Equal(cached, native.ShapePathCountForTest);
            }
        );
        Assert.True(image.HasValue);
        Assert.Contains(image.Value.Bgra, b => b != 0);
        Assert.True(allocated < 4096, $"Allocated {allocated} bytes for the same shapes.");
    }

    [Fact]
    public void WidthAndSegmentsFollowAnEditToTheWidestRow()
    {
        ThemeManager.Initialize();
        using var editor = new CodeDisplay { Code = "hello\nabc", ReadOnly = false };
        var offer = new Size(4096, 2048);
        var original = editor.Measure(offer);
        editor.TypeText("1234567");
        Assert.True(editor.Measure(offer).Width > original.Width);
        Assert.Equal([(0, 0, 12), (1, 0, 3)], editor.DebugVisualRows());
        editor.Undo();
        Assert.Equal(original, editor.Measure(offer));
        Assert.Equal([(0, 0, 5), (1, 0, 3)], editor.DebugVisualRows());
        editor.DebugForceWrap(4);
        editor.TypeText("123456");
        Assert.Equal([(0, 0, 4), (0, 4, 8), (0, 8, 11), (1, 0, 3)], editor.DebugVisualRows());
    }

    [Fact]
    public void TypingDoesNotAllocateTheEntireBufferBeforeAnyoneAsksForText()
    {
        var doc = new CodeDocument { Text = new string('s', 500_000) + "\r\nend" };
        doc.ReplaceRange(1, 0, 1, 0, "a");
        long before = GC.GetAllocatedBytesForCurrentThread();
        doc.ReplaceRange(1, 1, 1, 1, "b");
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(bytes < 8192, $"Allocated {bytes} bytes editing the short final line.");
        Assert.EndsWith("\nabend", doc.Text, StringComparison.Ordinal);
        Assert.Same(doc.Text, doc.Text);
        string? readOnChange = null;
        doc.Changed += _ => readOnChange = doc.Text;
        doc.ReplaceRange(1, 1, 1, 2, "X\r\nY");
        Assert.EndsWith("\naX\nYend", readOnChange, StringComparison.Ordinal);
        Assert.Same(doc.Text, readOnChange);
    }

    [Fact]
    public void DeferredEditsKeepBracketDepthsAlignedAcrossMultilineTokens()
    {
        ThemeManager.Initialize();
        using var editor = new CodeDisplay
        {
            Code = "x\n{\n*/\n[\n]\n}",
            Language = CodeLanguage.CSharp,
            ReadOnly = false,
            Width = 640,
            Height = 320,
        };
        Assert.Equal([0, 0, 1, 1, 2, 1], editor.DebugLineStartDepths());
        editor.TypeText("/");
        editor.TypeText("*");
        Assert.Equal([0, 0, 0, 0, 1, 0], editor.DebugLineStartDepths());
        editor.TypeText("\n");
        editor.TypeText("}");
        Assert.Equal([0, 0, 0, 0, 0, 1, 0], editor.DebugLineStartDepths());
        editor.Code = "{\nabc\n}";
        Assert.Equal([0, 1, 1], editor.DebugLineStartDepths());
    }
}
