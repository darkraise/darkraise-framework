namespace Darkraise.Win32UI.Tests;

using System.Diagnostics;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Graphics.Direct2D;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class RendererWorkloadTests
{
    public RendererWorkloadTests() => D2DFactoryManager.Initialize();

    // Explicit positions separate painting from the layout manager's own timing.
    private sealed class Surface : Panel
    {
        public override void PerformLayout() { }
    }

    private static Surface Build(int count)
    {
        var root = new Surface
        {
            IsVisualNode = true,
            Width = 960,
            Height = 640,
        };
        for (int i = 0; i < count; ++i)
        {
            var group = new Surface
            {
                X = i % 4 * 240,
                Y = i / 4 * 80,
                Width = 240,
                Height = 80,
                Overflow = Overflow.Hidden,
            };
            group.Add(
                new Label
                {
                    Text = $"Workspace {i} · 日本語",
                    Width = 158,
                    Height = 28,
                }
            );
            group.Add(
                new Button
                {
                    Text = "Open",
                    X = 160,
                    Width = 76,
                    Height = 30,
                }
            );
            group.Add(
                new CheckBox
                {
                    Text = "Enabled",
                    Y = 32,
                    Width = 128,
                    Height = 28,
                }
            );
            group.Add(
                new ProgressBar
                {
                    Value = i % 100,
                    Y = 64,
                    Width = 220,
                    Height = 8,
                }
            );
            root.Add(group);
        }
        return root;
    }

    [Fact(Explicit = true)]
    public void ReportRendererWorkloads()
    {
        ThemeManager.Initialize();
        using var root = Build(1000);
        using var target = new OffscreenRenderer(960, 640);
        using var traversal = new MeasuringDrawingContext();
        var dirty = new Rectangle(0, 0, 20, 20);
        Report("mixed-software", () => target.Render(root));
        Report("sparse-traversal", () => VisualTreeRenderer.Render(root, traversal, 960, 640, dirty));
        Assert.True(VisualTreeRenderer.CulledNodeCountForTest >= 4900);
        using var text = new Surface
        {
            IsVisualNode = true,
            Width = 960,
            Height = 640,
        };
        for (int i = 0; i < 240; i++)
            text.Add(
                new Label
                {
                    Text = $"Row {i} · αβ",
                    X = i % 8 * 120,
                    Y = i / 8 * 21,
                    Width = 120,
                    Height = 21,
                }
            );
        Report("text-software", () => target.Render(text));
        using var editor = new CodeDisplay
        {
            ReadOnly = false,
            Width = 960,
            Height = 640,
            IsVisualNode = true,
            Code = string.Concat(Enumerable.Repeat("var total = Sum(items[0]);\n", 80_000)),
        };
        editor.GoToLine(40_000);
        Report(
            "edit-and-draw",
            () =>
            {
                editor.TypeText("x");
                target.Render(editor);
            }
        );
        using var mixed = Build(32);
        var cursor = new Spinner
        {
            Width = 22,
            Height = 22,
            X = 180,
            Y = 34,
            PaintOnTop = true,
        };
        mixed.Add(cursor);
        int step = 0;
        Report(
            "mixed-motion",
            () =>
            {
                cursor.X = 180 + step++ % 48;
                ((IFrameTickable)cursor).OnFrameTick(16);
                target.Render(mixed);
            }
        );
        mixed.DisposeChildren();
        root.DisposeChildren();
        text.DisposeChildren();
    }

    [Fact]
    public void CachedTraversalTracksNestedMutationsAndPaintOrder()
    {
        ThemeManager.Initialize();
        using var root = new Surface { IsVisualNode = true };
        var group = new Surface
        {
            X = 400,
            Width = 120,
            Height = 80,
            Overflow = Overflow.Hidden,
        };
        root.Add(group);
        var a = new Label
        {
            Text = "a",
            Width = 40,
            Height = 20,
        };
        group.Add(a);
        void Check(int expected)
        {
            using var context = new MeasuringDrawingContext();
            VisualTreeRenderer.Render(root, context, 200, 100);
            Assert.Equal(expected, VisualTreeRenderer.CulledNodeCountForTest);
        }
        Check(2);
        var b = new Label
        {
            Text = "b",
            Width = 40,
            Height = 20,
        };
        group.Add(b);
        Check(3);
        a.Visible = false;
        Check(2);
        a.Visible = true;
        Check(3);
        group.Detach(b);
        Check(2);
        group.Add(b);
        group.X = 0;
        void CheckOrder(string first, string second)
        {
            using var context = new RecordingDrawingContext();
            VisualTreeRenderer.Render(root, context, 200, 100);
            Assert.Equal([first, second], context.Texts.Select(t => t.Text));
        }
        CheckOrder("a", "b");
        a.PaintOnTop = true;
        CheckOrder("b", "a");
        a.PaintOnTop = false;
        CheckOrder("a", "b");
        Assert.False(root.ChildPaintSummary.HasOverlay);
        var modal = new ModalDialog { Visible = true };
        group.Add(modal);
        Assert.True(root.ChildPaintSummary.HasOverlay);
        modal.Visible = false;
        Assert.False(root.ChildPaintSummary.HasOverlay);
        modal.Visible = true;
        group.Remove(modal);
        Assert.False(root.ChildPaintSummary.HasOverlay);
        root.DisposeChildren();
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(1.25f)]
    [InlineData(1.5f)]
    [InlineData(2f)]
    public void CachedTextMatchesFirstDrawAtFractionalOrigins(float scale)
    {
        ThemeManager.Initialize();
        byte[] Draw(bool warm)
        {
            var pixels = ControlRasterizer.Render(
                300,
                180,
                (context, _, _) =>
                {
                    var ctx = Assert.IsType<Direct2DDrawingContext>(context);
                    for (int i = 0; i < 4; ++i)
                    {
                        void Line(float x, Color color) =>
                            ctx.DrawText(
                                "Résumé אבג αβ · 長い文章 012345",
                                "Segoe UI",
                                14f,
                                i,
                                color,
                                x,
                                40 * i + 0.5f,
                                151.25f,
                                38,
                                i % 3,
                                i % 3,
                                i == 1,
                                i == 2
                            );
                        if (warm)
                        {
                            Line(-250.25f, new Color(255, 0, 0));
                            Line(-250.25f, new Color(255, 0, 0));
                        }
                        Line(12.75f, new Color(30, 120, 240));
                    }
                    Assert.Equal(warm ? 4 : 0, ctx.LayoutCacheHitsForTest);
                },
                scale
            );
            Assert.True(pixels.HasValue);
            Assert.Contains(pixels.Value.Bgra, b => b != 0);
            return pixels.Value.Bgra;
        }
        Assert.Equal(Draw(false), Draw(true));
    }

    [Fact]
    public void RoundedMasksSurviveEvictionWhileClipped()
    {
        ThemeManager.Initialize();
        var output = ControlRasterizer.Render(
            80,
            80,
            (context, _, _) =>
            {
                var ctx = Assert.IsType<Direct2DDrawingContext>(context);
                ctx.SetClipRoundedRect(4, 4, 72, 72, new CornerRadius(12));
                for (int i = 0; i <= Direct2DDrawingContext.MaxRoundedMasks; i++)
                {
                    var corners = new CornerRadius(1, 2, 3, 4);
                    for (int j = 0; j < 2; j++)
                    {
                        ctx.SetClipRoundedRect(0, 0, 8 + i, 72, corners);
                        ctx.ResetClip();
                    }
                }
                Assert.Equal(Direct2DDrawingContext.MaxRoundedMasks, ctx.RoundedMaskCountForTest);
                Assert.Equal(Direct2DDrawingContext.MaxRoundedMasks + 1, ctx.RoundedMaskHitsForTest);
                ctx.FillRectangle(0, 0, 80, 80, new Color(255, 0, 0));
                ctx.ResetClip();
            }
        );
        Assert.True(output.HasValue);
        Assert.Equal(0, output.Value.Bgra[(4 * 80 + 4) * 4 + 3]);
        Assert.Equal(255, output.Value.Bgra[(40 * 80 + 40) * 4 + 3]);
    }

    [Fact]
    public void TextLayoutsStayBoundedAndRespectFormatAndBox()
    {
        ThemeManager.Initialize();
        Assert.NotNull(
            ControlRasterizer.Render(
                128,
                64,
                (context, _, _) =>
                {
                    var ctx = Assert.IsType<Direct2DDrawingContext>(context);
                    void Line(string value, int style = 0, int width = 100) =>
                        ctx.DrawText(value, "Segoe UI", 14, style, new Color(10, 30, 40), 0, 0, width, 20);
                    Line("fixed");
                    Line("fixed");
                    Line("fixed");
                    Assert.Equal(1, ctx.LayoutCacheHitsForTest);
                    Line("fixed", 1);
                    Line("fixed", 0, 101);
                    Line("fixed", Direct2DDrawingContext.UnderlineStyleBit);
                    Assert.Equal(1, ctx.LayoutCacheHitsForTest);
                    for (int i = 0; i < Direct2DDrawingContext.MaxLayoutCacheEntries + 10; i++)
                    {
                        string value = $"item {i}";
                        Line(value);
                        Line(value);
                    }
                    Assert.Equal(Direct2DDrawingContext.MaxLayoutCacheEntries, ctx.LayoutCacheCountForTest);
                    ctx.ClearBrushCache();
                    Assert.Equal(0, ctx.LayoutCacheCountForTest);
                    Line("fixed");
                    Assert.Equal(0, ctx.LayoutCacheCountForTest);
                }
            )
        );
    }

    [Fact(Explicit = true)]
    public async Task ReportBackgroundRendering()
    {
        ThemeManager.Initialize();
        using var root = Build(1000);
        using var target = new OffscreenRenderer(960, 640);
        var label = (Label)((Panel)root.Children[0]).Children[0];
        for (int i = 0; i < 256; i++)
        {
            label.Text = $"Page {i:D3}";
            target.Render(root);
        }

        static ValueTask<int> Hash(int value, CancellationToken token)
        {
            for (int j = 0; j < 512; j++)
                value = unchecked((value ^ (value >>> 13)) * 16777619 + j);
            return ValueTask.FromResult(value);
        }

        const int batchSize = 4096,
            count = batchSize * 256;
        foreach (int workers in new[] { 0, 1, 4, 0 })
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            var ui = new UiDataPipelineTests.Pump();
            int rows = 0,
                checksum = 0;
            var samples = new List<double>(1024);
            long before = Stopwatch.GetTimestamp();
            var task =
                workers == 0
                    ? Task.CompletedTask
                    : ui.ProcessBatchesAsync(
                        UiDataPipelineTests.Numbers(count),
                        Hash,
                        page =>
                        {
                            rows += page.Length;
                            checksum ^= page.Span[^1];
                            label.Text = $"Page {rows / batchSize:D3}";
                        },
                        batchSize,
                        workers,
                        timeout.Token
                    );
            do
            {
                timeout.Token.ThrowIfCancellationRequested();
                long start = Stopwatch.GetTimestamp();
                if (workers == 0)
                    label.Text = $"Page {samples.Count + 1:D3}";
                else if (ui.Queue.Reader.TryRead(out var action))
                    ui.Run(action);
                target.Render(root);
                samples.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            } while (workers == 0 ? samples.Count < 256 : !task.IsCompleted);
            await task;
            double ms = Stopwatch.GetElapsedTime(before).TotalMilliseconds;
            Assert.Equal(workers == 0 ? 0 : count, rows);
            samples.Sort();
            Console.WriteLine(
                $"workers={workers} rows={rows} checksum={checksum} frames={samples.Count} totalMs={ms:F2} medianMs={samples[samples.Count / 2]:F3} p95Ms={samples[samples.Count * 95 / 100]:F3} p99Ms={samples[samples.Count * 99 / 100]:F3}"
            );
            label.Text = "Page 000";
        }
        root.DisposeChildren();
    }

    private static void Report(string name, Action draw)
    {
        for (int i = 0; i < 30; ++i)
            draw();
        var samples = new double[200];
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < samples.Length; ++i)
        {
            long before = Stopwatch.GetTimestamp();
            draw();
            samples[i] = Stopwatch.GetElapsedTime(before).TotalMilliseconds;
        }
        long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        Array.Sort(samples);
        Console.WriteLine(
            $"{name} medianMs={(samples[99] + samples[100]) / 2:F5} p95Ms={samples[189]:F5} p99Ms={samples[197]:F5} bytesPerFrame={bytes / samples.Length}"
        );
    }
}
