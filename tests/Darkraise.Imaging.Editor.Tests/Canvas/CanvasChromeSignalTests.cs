using System.Numerics;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Selections;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Canvas;

/// <summary>
/// Spec §7.6: what tells the floating chrome over the canvas to look again — a drag starting or ending, a frame that
/// changes the selection, a resize — and the document-to-DIP mapping it places itself with.
/// </summary>
public sealed class CanvasChromeSignalTests
{
    private sealed class OutlinePayload(SelectionOutline outline) : IFramePayload
    {
        private readonly byte[] _pixels = new byte[4];

        public ReadOnlySpan<byte> PixelsBgra => _pixels;
        public int Stride => 4;
        public RectI DirtyRect => new(0, 0, 1, 1);
        public bool IsPreviewQuality => false;
        public SelectionOutline? Selection => outline;

        public void Dispose() { }
    }

    private static SelectionOutline Square(ulong version) =>
        new(
            version,
            [new SelectionPolyline(new Vector2[] { new(0, 0), new(10, 0), new(10, 10), new(0, 10) }, IsClosed: true)],
            isTruncated: false
        );

    private static CanvasControl NewCanvas() => new(post: action => action()) { Width = 800, Height = 600 };

    [Fact]
    public async Task TakingAndReleasingTheCapture_RaisesChromeInvalidated()
    {
        using var canvas = NewCanvas();
        await using var document = new EditorDocument(new FakeDocumentSurface(), "a.png", post: action => action());
        canvas.Workspace = document;
        int raised = 0;
        canvas.ChromeInvalidated += (_, _) => raised++;

        canvas.HandleMouseDown(MouseButton.Left, 10, 10);
        Assert.True(canvas.HasMouseCapture);
        Assert.Equal(1, raised);

        canvas.HandleMouseUp(MouseButton.Left, 10, 10);
        Assert.False(canvas.HasMouseCapture);
        Assert.Equal(2, raised);
    }

    [Fact]
    public async Task LosingFocusMidDrag_RaisesChromeInvalidated()
    {
        using var canvas = NewCanvas();
        await using var document = new EditorDocument(new FakeDocumentSurface(), "a.png", post: action => action());
        canvas.Workspace = document;
        canvas.HandleMouseDown(MouseButton.Left, 10, 10);
        int raised = 0;
        canvas.ChromeInvalidated += (_, _) => raised++;

        canvas.HandleLostFocus();

        Assert.False(canvas.HasMouseCapture);
        Assert.Equal(1, raised);
    }

    [Fact]
    public async Task AFrameThatChangesTheSelection_RaisesChromeInvalidated_AndTheSameOneAgainDoesNot()
    {
        var surface = new FakeDocumentSurface();
        using var canvas = NewCanvas();
        await using var document = new EditorDocument(surface, "a.png", post: action => action());
        canvas.Workspace = document;
        int raised = 0;
        canvas.ChromeInvalidated += (_, _) => raised++;

        surface.Frames!.Emit(new OutlinePayload(Square(1)));
        Assert.Equal(1, raised);

        surface.Frames!.Emit(new OutlinePayload(Square(1)));
        Assert.Equal(1, raised);

        surface.Frames!.Emit(new OutlinePayload(Square(2)));
        Assert.Equal(2, raised);
    }

    [Fact]
    public async Task AResize_RaisesChromeInvalidated()
    {
        using var canvas = NewCanvas();
        await using var document = new EditorDocument(new FakeDocumentSurface(), "a.png", post: action => action());
        canvas.Workspace = document;
        int raised = 0;
        canvas.ChromeInvalidated += (_, _) => raised++;

        canvas.ArrangeOverride(new Rectangle(0, 0, 1024, 768));

        Assert.Equal(1, raised);
    }

    [Fact]
    public async Task ADocumentRectMapsThroughTheView_IntoDips()
    {
        using var canvas = NewCanvas();
        Assert.Null(canvas.DocumentRectToLocal(new RectI(0, 0, 10, 10)));

        await using var document = new EditorDocument(
            new FakeDocumentSurface { CanvasSize = new SizeI(800, 600) },
            "a.png",
            post: action => action()
        );
        canvas.Workspace = document;
        canvas.ApplyView(new CanvasViewState(2.0, new PointD(10, 20)));

        Assert.Equal(new RectD(0, 0, 10, 10), canvas.DocumentRectToLocal(new RectI(10, 20, 5, 5)));
        Assert.Equal(new RectD(20, 20, 40, 20), canvas.DocumentRectToLocal(new RectI(20, 30, 20, 10)));
    }
}
