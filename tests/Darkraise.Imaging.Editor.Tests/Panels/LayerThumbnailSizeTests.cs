using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Panels;

public sealed class LayerThumbnailSizeTests
{
    private sealed class SizeRecordingRenderer : ILayerThumbnailRenderer
    {
        public List<(LayerId Id, int MaxSize, bool Mask)> Calls { get; } = [];

        public ValueTask<ThumbnailBitmap> RenderLayerThumbnailAsync(LayerId id, int maxSize, CancellationToken ct)
        {
            Calls.Add((id, maxSize, false));
            return new ValueTask<ThumbnailBitmap>(FakeThumbnailRenderer.Bitmap(id, mask: false));
        }

        public ValueTask<ThumbnailBitmap> RenderMaskThumbnailAsync(LayerId id, int maxSize, CancellationToken ct)
        {
            Calls.Add((id, maxSize, true));
            return new ValueTask<ThumbnailBitmap>(FakeThumbnailRenderer.Bitmap(id, mask: true));
        }
    }

    // Ignores its token, as the engine renderer's cache hit does: only the queue can drop a superseded result.
    private sealed class GatedSizeRenderer : ILayerThumbnailRenderer
    {
        private readonly List<(int MaxSize, TaskCompletionSource<ThumbnailBitmap> Done)> _pending = [];

        public List<int> Sizes { get; } = [];

        public ValueTask<ThumbnailBitmap> RenderLayerThumbnailAsync(LayerId id, int maxSize, CancellationToken ct)
        {
            var done = new TaskCompletionSource<ThumbnailBitmap>();
            Sizes.Add(maxSize);
            _pending.Add((maxSize, done));
            return new ValueTask<ThumbnailBitmap>(done.Task);
        }

        public ValueTask<ThumbnailBitmap> RenderMaskThumbnailAsync(LayerId id, int maxSize, CancellationToken ct) =>
            new(ThumbnailBitmap.Glyph);

        public void Complete(int maxSize) =>
            _pending
                .First(p => p.MaxSize == maxSize)
                .Done.SetResult(
                    new ThumbnailBitmap
                    {
                        Width = maxSize,
                        Height = maxSize,
                        Bgra = new byte[maxSize * maxSize * 4],
                        HasContent = true,
                    }
                );
    }

    private sealed class NoArm : IDisposable
    {
        public void Dispose() { }
    }

    private static LayerRowInfo Row(uint id, bool hasMask = false) =>
        new(
            new LayerId(id),
            new LayerId(0u),
            0,
            $"layer {id}",
            true,
            1f,
            BlendMode.Normal,
            LayerLocks.None,
            hasMask,
            false,
            0,
            false
        );

    private sealed record Rig(LayersPanelViewModel Model, SizeRecordingRenderer Renderer, FakeLayerTreeSource Tree) : IDisposable
    {
        public void Dispose() => Model.Dispose();
    }

    // The debounce arm runs its flush at once and the UI hop is inline, so every request renders before the call
    // that made it returns.
    private static Rig Build()
    {
        var tree = new FakeLayerTreeSource();
        var renderer = new SizeRecordingRenderer();
        var model = new LayersPanelViewModel(
            tree,
            new FakeLayerEditPort(),
            renderer,
            thumbnailSchedule: flush =>
            {
                flush();
                return new NoArm();
            },
            thumbnailPost: action => action()
        );
        return new Rig(model, renderer, tree);
    }

    [Theory]
    [InlineData(LayerThumbnailSize.Small, 32)]
    [InlineData(LayerThumbnailSize.Medium, 32)]
    [InlineData(LayerThumbnailSize.Large, 64)]
    public void EachSizeRendersAtItsLongEdge(LayerThumbnailSize size, int expected)
    {
        Assert.Equal(expected, LayersPanelViewModel.ThumbnailMaxSizeFor(size));
    }

    [Fact]
    public void ByDefault_ThumbnailsRenderAtThirtyTwo()
    {
        using var rig = Build();

        rig.Tree.Publish([Row(1u)]);

        Assert.Equal(EditorMetrics.ThumbRenderSmall, rig.Model.ThumbnailMaxSize);
        Assert.NotEmpty(rig.Renderer.Calls);
        Assert.All(rig.Renderer.Calls, call => Assert.Equal(32, call.MaxSize));
    }

    [Fact]
    public void ChangingTheSize_RerendersEveryRowAndMask_AtTheNewSize()
    {
        using var rig = Build();
        rig.Tree.Publish([Row(1u, hasMask: true), Row(2u)]);
        rig.Renderer.Calls.Clear();

        rig.Model.ThumbnailMaxSize = LayersPanelViewModel.ThumbnailMaxSizeFor(LayerThumbnailSize.Large);

        Assert.Equal(
            [(new LayerId(1u), 64, false), (new LayerId(1u), 64, true), (new LayerId(2u), 64, false)],
            rig.Renderer.Calls.OrderBy(c => c.Id.Value).ThenBy(c => c.Mask).ToList()
        );
    }

    [Fact]
    public async Task ARenderStillAtTheOldSize_IsDroppedWhenItLandsAfterTheNewOne()
    {
        // Off the test's synchronization context, so each render's continuation runs inside Complete.
        await Task.Run(
            () =>
            {
                var tree = new FakeLayerTreeSource();
                var renderer = new GatedSizeRenderer();
                int hops = 0;
                using var model = new LayersPanelViewModel(
                    tree,
                    new FakeLayerEditPort(),
                    renderer,
                    thumbnailSchedule: flush =>
                    {
                        flush();
                        return new NoArm();
                    },
                    thumbnailPost: action =>
                    {
                        hops++;
                        action();
                    }
                );
                tree.Publish([Row(1u)]);

                model.ThumbnailMaxSize = LayersPanelViewModel.ThumbnailMaxSizeFor(LayerThumbnailSize.Large);
                renderer.Complete(64);
                renderer.Complete(32);

                Assert.Equal([32, 64], renderer.Sizes);
                Assert.Equal(2, hops);
                Assert.Equal(64, model.Rows[0].Thumbnail?.Width);
            },
            TestContext.Current.CancellationToken
        );
    }

    [Fact]
    public void SettingTheSameSize_RendersNothing()
    {
        using var rig = Build();
        rig.Tree.Publish([Row(1u)]);
        rig.Renderer.Calls.Clear();

        rig.Model.ThumbnailMaxSize = EditorMetrics.ThumbRenderSmall;

        Assert.Empty(rig.Renderer.Calls);
    }

    [Fact]
    public void WithoutARenderer_ChangingTheSizeIsHarmless()
    {
        var tree = new FakeLayerTreeSource();
        using var model = new LayersPanelViewModel(tree, new FakeLayerEditPort(), null);
        tree.Publish([Row(1u)]);

        model.ThumbnailMaxSize = 64;

        Assert.Equal(64, model.ThumbnailMaxSize);
        Assert.False(model.Rows[0].HasThumbnail);
    }

    [Fact]
    public void ASizeBelowOneIsRefused()
    {
        using var rig = Build();

        Assert.Throws<ArgumentOutOfRangeException>(() => rig.Model.ThumbnailMaxSize = 0);
    }
}
