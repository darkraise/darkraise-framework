// tests/Darkraise.Imaging.Editor.Tests/Ports/DocumentTextPortTests.cs
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Text;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Ports;

/// <summary>
/// The app's seam onto <c>Document.BeginTextEdit</c>, which had no caller in <c>src/</c> at all before
/// the type tool. Driven against a REAL engine document rather than a fake, because the claims that
/// matter here — a committed session becomes a TextLayer, a cancelled one leaves nothing, re-entry on a
/// non-text layer refuses — are claims about the engine's behaviour through this adapter, and a fake
/// would only restate the adapter's own code back to itself.
/// </summary>
public sealed class DocumentTextPortTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        global::Darkraise.Imaging.Testing.TestEngines.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static Task<Document> NewDocAsync(EngineRuntime engine) =>
        engine.Documents.CreateAsync(new SizeI(400, 200), 72.0, ColorDepth.Bpc8, ColorProfileId.SRgb, BackgroundFill.White, Ct);

    private static TextStyle Style() =>
        new()
        {
            FontFamily = "Segoe UI",
            Weight = new FontWeight(400),
            Style = FontStyle.Normal,
            SizePt = 24,
            Color = new ColorRgba(0, 0, 0, 255),
            Alignment = TextAlignment.Left,
        };

    [Fact]
    public async Task ACommittedPointSession_LeavesARealTextLayer_CarryingWhatWasTyped()
    {
        await using var engine = NewEngine();
        var doc = await NewDocAsync(engine);
        var port = new DocumentTextPort(doc);

        using (var handle = port.BeginPointText(new PointD(20, 80), Style()))
        {
            handle.InsertText("hello");
            var result = await handle.CommitAsync(Ct);
            Assert.True(result.Succeeded);
        }

        var layer = Assert.IsType<TextLayer>(doc.CurrentRevision.Root.Children[^1]);
        Assert.Equal("hello", layer.Content.Text);
        Assert.Equal(TextKind.Point, layer.Content.Kind);
    }

    [Fact]
    public async Task AParagraphSession_CarriesTheDraggedBox_AndWrapsInsideIt()
    {
        await using var engine = NewEngine();
        var doc = await NewDocAsync(engine);
        var port = new DocumentTextPort(doc);

        using (var handle = port.BeginParagraphText(new RectD(10, 20, 120, 90), Style()))
        {
            handle.InsertText("a wrapping paragraph of several words");
            await handle.CommitAsync(Ct);
        }

        var layer = Assert.IsType<TextLayer>(doc.CurrentRevision.Root.Children[^1]);
        Assert.Equal(TextKind.Paragraph, layer.Content.Kind);
        Assert.Equal(new PointD(10, 20), layer.Content.Anchor);
        Assert.Equal(new SizeD(120, 90), layer.Content.BoxSize);
    }

    [Fact]
    public async Task ACancelledSession_LeavesNoLayer_AndNoHistoryEntry()
    {
        await using var engine = NewEngine();
        var doc = await NewDocAsync(engine);
        var port = new DocumentTextPort(doc);
        int layersBefore = doc.CurrentRevision.Root.Children.Length;
        int historyBefore = doc.History.Snapshot.Entries.Length;

        using (var handle = port.BeginPointText(new PointD(20, 80), Style()))
        {
            handle.InsertText("discard me");
            handle.Cancel();
        }

        Assert.Equal(layersBefore, doc.CurrentRevision.Root.Children.Length);
        Assert.Equal(historyBefore, doc.History.Snapshot.Entries.Length);
    }

    [Fact]
    public async Task AWholeSession_FoldsIntoExactlyOneHistoryEntry()
    {
        // Spec 2.3: everything between BeginTextEdit and commit is preview against a pinned baseline,
        // so a paragraph typed, restyled and re-typed is ONE undo. The app must not wrap this in a
        // history group of its own, which would add a node describing nothing.
        await using var engine = NewEngine();
        var doc = await NewDocAsync(engine);
        var port = new DocumentTextPort(doc);
        int before = doc.History.Snapshot.Entries.Length;

        using (var handle = port.BeginPointText(new PointD(20, 80), Style()))
        {
            handle.InsertText("one");
            handle.SetLayerStyle(Style() with { SizePt = 48 });
            handle.InsertText(" two");
            await handle.CommitAsync(Ct);
        }

        Assert.Equal(before + 1, doc.History.Snapshot.Entries.Length);
    }

    [Fact]
    public async Task ReEnteringACommittedLayer_ResumesItsText_RatherThanStartingAfresh()
    {
        await using var engine = NewEngine();
        var doc = await NewDocAsync(engine);
        var port = new DocumentTextPort(doc);
        using (var first = port.BeginPointText(new PointD(20, 80), Style()))
        {
            first.InsertText("hello");
            await first.CommitAsync(Ct);
        }
        var id = doc.CurrentRevision.Root.Children[^1].Id;
        int layersAfterFirst = doc.CurrentRevision.Root.Children.Length;

        var start = port.BeginExistingLayer(id, new PointD(25, 80));
        Assert.Null(start.RefusalReason);
        using (var again = start.Handle!)
        {
            Assert.True(again.HasInk); // it resumed real content, it did not open empty
            again.InsertText("!");
            await again.CommitAsync(Ct);
        }

        var layer = Assert.IsType<TextLayer>(doc.CurrentRevision.Root.Children[^1]);
        Assert.Contains("hello", layer.Content.Text, StringComparison.Ordinal);
        Assert.Equal(layersAfterFirst, doc.CurrentRevision.Root.Children.Length); // edited, not added
    }

    [Fact]
    public async Task ReEnteringANonTextLayer_IsRefused_RatherThanThrown()
    {
        // Double-clicking the background with the Type tool is a routine thing to do, not an
        // exceptional one — the same reasoning that makes BeginStroke return StrokeStart.Refused for a
        // group layer. The engine throws InvalidLayerOperationException(NotAText) from the session
        // constructor; a refusal is what the status bar can say out loud.
        await using var engine = NewEngine();
        var doc = await NewDocAsync(engine);
        var port = new DocumentTextPort(doc);
        var background = doc.CurrentRevision.Root.Children[0].Id;

        var start = port.BeginExistingLayer(background, hitPoint: null);

        Assert.Null(start.Handle);
        Assert.False(string.IsNullOrWhiteSpace(start.RefusalReason));
    }

    [Fact]
    public async Task ReEnteringALayerThatIsNotThere_IsRefusedToo()
    {
        await using var engine = NewEngine();
        var doc = await NewDocAsync(engine);
        var port = new DocumentTextPort(doc);

        var start = port.BeginExistingLayer(new LayerId(99999), hitPoint: null);

        Assert.Null(start.Handle);
        Assert.False(string.IsNullOrWhiteSpace(start.RefusalReason));
    }

    [Fact]
    public async Task HasInk_ReachesTheAppThroughTheHandle()
    {
        // What the tool-switch rule reads (spec 2.2). The port must not answer this itself: the engine
        // owns the live text, and a second copy on this side would have to reproduce grapheme-aware
        // deletion to stay right.
        await using var engine = NewEngine();
        var doc = await NewDocAsync(engine);
        var port = new DocumentTextPort(doc);

        using var handle = port.BeginPointText(new PointD(20, 80), Style());
        Assert.False(handle.HasInk);

        handle.InsertText("x");
        Assert.True(handle.HasInk);

        handle.DeleteBackward();
        Assert.False(handle.HasInk);

        handle.Cancel();
    }

    [Fact]
    public async Task GeometryChanged_ReachesTheApp_OnTheUiThreadMarshaller()
    {
        // The overlay's whole input, and the one seam that could silently deliver nothing. It is also
        // ASYNCHRONOUS and off-thread: TextEditSession.NotifyGeometry enqueues onto the engine's
        // interactive worker lane, so an overlay subscribing to the raw session would be painting caret
        // rectangles from an engine thread. The port's post is what puts it back on the UI thread.
        await using var engine = NewEngine();
        var doc = await NewDocAsync(engine);
        int posted = 0;
        var port = new DocumentTextPort(
            doc,
            post: action =>
            {
                Interlocked.Increment(ref posted);
                action();
            }
        );
        var arrived = new TaskCompletionSource<TextEditGeometry>(TaskCreationOptions.RunContinuationsAsynchronously);

        using var handle = port.BeginPointText(new PointD(20, 80), Style());
        handle.GeometryChanged += g => arrived.TrySetResult(g);
        handle.InsertText("hi");

        var geometry = await arrived.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        Assert.True(geometry.CaretRectDoc.Height > 0);
        Assert.True(Volatile.Read(ref posted) > 0); // it went through the marshaller, not straight through

        handle.Cancel();
    }

    [Fact]
    public async Task AReEnteredLayerReportsTheKindItWasCreatedAs()
    {
        // The overlay draws a paragraph's box edges and draws none for point text. On re-entry
        // the app never saw the gesture that created the layer, so this is the only source of
        // the answer - and the reason Kind is on the session at all.
        await using var engine = NewEngine();
        var doc = await NewDocAsync(engine);
        var port = new DocumentTextPort(doc);
        using (var made = port.BeginParagraphText(new RectD(10, 20, 120, 90), Style()))
        {
            made.InsertText("wrapped");
            await made.CommitAsync(Ct);
        }
        var id = doc.CurrentRevision.Root.Children[^1].Id;

        using var again = port.BeginExistingLayer(id).Handle!;

        Assert.Equal(TextKind.Paragraph, again.Kind);
        again.Cancel();
    }

    [Fact]
    public async Task ReEntry_WithoutATextBackend_IsRefused_NotThrown()
    {
        await using var bare = EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });
        var doc = await NewDocAsync(bare);
        var port = new DocumentTextPort(doc, post: a => a());

        var start = port.BeginExistingLayer(doc.CurrentRevision.Root.Children[0].Id);

        Assert.Equal("Text editing needs a text backend; set EngineOptions.Text.", start.RefusalReason);
    }

    [Fact]
    public void AFakeTextPort_IsConstructibleFromTheAppSuite()
    {
        // H2-01: no type in this port's signature names Document, so a tool-controller test never needs
        // an engine runtime.
        var fake = new FakeDocumentTextPort();

        Assert.IsAssignableFrom<IDocumentTextPort>(fake);

        var handle = fake.BeginPointText(new PointD(1, 2), Style());
        handle.InsertText("hi");

        Assert.Equal("hi", fake.LastHandle!.Inserted);
        Assert.Equal(new PointD(1, 2), fake.LastPointAnchor);
    }
}
