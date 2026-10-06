using System.Collections.Immutable;
using Darkraise.Imaging.Editor;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Clipboard;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Selections.Commands;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

/// <summary>
/// Every assertion here drives <see cref="CommandDispatcher"/> rather than <see cref="ClipboardService"/>,
/// for the reason <see cref="SelectionCommandTests"/> states: the defect being guarded is a MISSING
/// REGISTRATION, and a test that called the service directly would pass with nothing registered at all.
/// </summary>
public sealed class ClipboardCommandTests
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    private sealed record Harness(
        CommandDispatcher Dispatcher,
        FakeClipboardTransport Transport,
        FakeClipboardPort Port,
        FakeLayerEditPort Edit,
        FakeDocumentSurface Document,
        List<string> Reported,
        List<LayerId> Selected,
        List<Exception> Faults,
        FakePlaceSourcePort Places
    );

    private static Harness NewRegistrar(
        bool withDocument = true,
        LayerId? activeLayer = null,
        bool withImage = true,
        ImmutableArray<string> paths = default,
        bool decodesToSurface = true,
        // Wired by default, because the shipped shell always wires it: a test harness whose DEFAULT is
        // the degraded configuration would leave the interesting path covered only where someone
        // remembered to opt in.
        bool withPasteFiles = true,
        Func<bool>? isTransformLive = null
    )
    {
        var transport = new FakeClipboardTransport { Paths = paths };
        if (withImage)
            transport.Offer(ClipboardSourceFormat.Png, 1, 2, 3);

        var port = new FakeClipboardPort();
        if (withImage && decodesToSurface)
            port.DecodedSurface = FakeClipboardPort.Surface(4, 4);

        var document = new FakeDocumentSurface();
        var reported = new List<string>();
        var selected = new List<LayerId>();
        // CommandDispatcher.InvokeAsync SWALLOWS a handler exception when no onError is supplied, so
        // without this every assertion below could pass vacuously on a handler that threw.
        var faults = new List<Exception>();
        var dispatcher = new CommandDispatcher((_, ex) => faults.Add(ex));

        var places = new FakePlaceSourcePort();
        new ClipboardCommandRegistrar(
            dispatcher,
            // No real delay: the busy-retry tests would otherwise pay ClipboardService.RetryDelay per attempt.
            new ClipboardService(transport, port, (_, _) => Task.CompletedTask),
            () => withDocument ? document : null,
            () => activeLayer ?? new LayerId(7),
            selected.Add,
            reported.Add,
            withPasteFiles ? new PasteFilesCommand(places) : null,
            isTransformLive
        ).Attach();

        return new Harness(
            dispatcher,
            transport,
            port,
            document.EditPort,
            document,
            reported,
            selected,
            faults,
            places
        );
    }

    private static async Task InvokeAsync(Harness h, CommandId id)
    {
        await h.Dispatcher.InvokeAsync(id);
        Assert.Empty(h.Faults);
    }

    // Copy Merged composites the current revision, which carries the transform's draft while a gesture
    // is live; Copy reads the layer's own pixels, which the draft never touches.
    [Fact]
    public void CopyMergedGreysWhileATransformIsLiveAndCopyDoesNot()
    {
        bool live = true;
        var h = NewRegistrar(isTransformLive: () => live);

        Assert.False(h.Dispatcher.CanExecute(CommandId.CopyMerged));
        Assert.True(h.Dispatcher.CanExecute(CommandId.Copy));

        live = false;
        Assert.True(h.Dispatcher.CanExecute(CommandId.CopyMerged));
    }

    [Fact]
    public void EveryIdTheRegistrarClaimsIsActuallyRegistered()
    {
        var h = NewRegistrar();

        foreach (var id in ClipboardCommandRegistrar.Registered)
            Assert.True(
                h.Dispatcher.IsRegistered(id),
                $"{id} is listed as registered but IsRegistered is false — a dead key and a dead menu row"
            );
    }

    [Fact]
    public void EveryChordBoundToAClipboardCommandResolvesToARegisteredId()
    {
        var h = NewRegistrar();

        foreach (var id in ClipboardCommandRegistrar.Registered)
        {
            Assert.Contains(ShortcutTable.Defaults, b => b.Command == id);
            Assert.True(h.Dispatcher.CanExecute(id), $"{id} has a chord but cannot execute");
        }
    }

    [Fact]
    public async Task CopyEncodesTheActiveLayerInTheActiveLayerScope()
    {
        var layer = new LayerId(42);
        var h = NewRegistrar(activeLayer: layer);

        await InvokeAsync(h, CommandId.Copy);

        var encoded = Assert.Single(h.Port.Encoded);
        Assert.Equal(h.Document.Id, encoded.Document);
        Assert.Equal(ClipboardScope.ActiveLayerInSelection, encoded.Scope);
        Assert.Equal(layer, encoded.ActiveLayer);
        Assert.Equal(1, h.Transport.WriteCalls);
    }

    [Fact]
    public async Task CopyMergedEncodesTheMergedScope()
    {
        var h = NewRegistrar();

        await InvokeAsync(h, CommandId.CopyMerged);

        Assert.Equal(ClipboardScope.MergedInSelection, Assert.Single(h.Port.Encoded).Scope);
    }

    [Fact]
    public async Task CutCopiesThenClearsAsASingleHistoryEntry()
    {
        var layer = new LayerId(9);
        var h = NewRegistrar(activeLayer: layer);

        await InvokeAsync(h, CommandId.Cut);

        Assert.Equal(layer, Assert.Single(h.Port.Encoded).ActiveLayer);
        // One command, no group: one DocumentCommand is one history entry. Two would be two.
        Assert.Equal(["cmd:ClearSelectionCommand"], h.Edit.Log);
        Assert.Empty(h.Reported);
    }

    [Fact]
    public async Task CutDoesNotClearWhenTheCopyIsRefused()
    {
        var h = NewRegistrar();
        h.Port.EncodeFailure = new InvalidLayerOperationException(
            LayerOperationError.RasterizeUnsupported,
            "Copying the active layer requires a raster source layer."
        );

        await InvokeAsync(h, CommandId.Cut);

        // The whole point of copying first: a refused copy must never destroy the pixels it failed to take.
        Assert.Empty(h.Edit.Commands);
        Assert.Equal(
            "Copying the active layer requires a raster source layer.",
            Assert.Single(h.Reported)
        );
    }

    [Fact]
    public async Task CutDoesNotClearWhenTheClipboardStaysBusy()
    {
        var h = NewRegistrar();
        h.Transport.BusyFailuresRemaining = ClipboardService.MaxAttempts + 1;

        await InvokeAsync(h, CommandId.Cut);

        Assert.Empty(h.Edit.Commands);
        Assert.Single(h.Reported);
    }

    [Fact]
    public async Task CopyReportsARefusedLayerRatherThanWritingABlankImage()
    {
        var h = NewRegistrar();
        h.Port.EncodeFailure = new InvalidLayerOperationException(
            LayerOperationError.RasterizeUnsupported,
            "Copying the active layer requires a raster source layer."
        );

        await InvokeAsync(h, CommandId.Copy);

        Assert.Equal(0, h.Transport.WriteCalls);
        Assert.Equal(
            "Copying the active layer requires a raster source layer.",
            Assert.Single(h.Reported)
        );
    }

    [Fact]
    public async Task CutRefusesALockedLayerBeforeTheClipboardIsWritten()
    {
        var layer = new LayerId(9);
        var h = NewRegistrar(activeLayer: layer);
        h.Document.LayerTree.Publish([Row(layer, LayerLocks.Pixels)]);

        await InvokeAsync(h, CommandId.Cut);

        // Not merely "the clear was refused": the clipboard must be untouched, or the person asked for
        // a Cut and silently got a Copy.
        Assert.Equal(0, h.Transport.WriteCalls);
        Assert.Empty(h.Port.Encoded);
        Assert.Empty(h.Edit.Commands);
        Assert.Equal(
            "This layer's pixels are locked. Unlock the layer to cut from it.",
            Assert.Single(h.Reported)
        );
    }

    /// <summary>
    /// The other half of the check above: it must read the LOCK, not merely the row's presence. A guard
    /// written as "is there a row" would pass the locked test and fail this one.
    /// </summary>
    [Fact]
    public async Task CutProceedsWhenTheLayerRowIsPresentAndUnlocked()
    {
        var layer = new LayerId(9);
        var h = NewRegistrar(activeLayer: layer);
        h.Document.LayerTree.Publish([Row(layer, LayerLocks.None)]);

        await InvokeAsync(h, CommandId.Cut);

        Assert.Equal(1, h.Transport.WriteCalls);
        Assert.Equal(["cmd:ClearSelectionCommand"], h.Edit.Log);
        Assert.Empty(h.Reported);
    }

    private static LayerRowInfo Row(LayerId id, LayerLocks locks) =>
        new(
            id,
            new LayerId(0),
            0,
            "Layer",
            true,
            1f,
            BlendMode.Normal,
            locks,
            false,
            false,
            0,
            false
        );

    [Fact]
    public async Task CutReportsAFailedClear()
    {
        var h = NewRegistrar();
        h.Edit.Result = CommandResult.Fail(
            new CommandFailure("LayerLockedException", "The layer's pixels are locked.")
        );

        await InvokeAsync(h, CommandId.Cut);

        Assert.Equal("The layer's pixels are locked.", Assert.Single(h.Reported));
    }

    [Fact]
    public async Task CopyWithNoLayerSelectedSaysSoAndTouchesNothing()
    {
        var transport = new FakeClipboardTransport();
        var port = new FakeClipboardPort();
        var reported = new List<string>();
        var dispatcher = new CommandDispatcher();
        new ClipboardCommandRegistrar(
            dispatcher,
            new ClipboardService(transport, port, (_, _) => Task.CompletedTask),
            () => new FakeDocumentSurface(),
            () => null,
            _ => { },
            reported.Add
        ).Attach();

        await dispatcher.InvokeAsync(CommandId.Copy);

        // ClipboardCodec.EncodeAsync throws ArgumentException for a null layer in this scope, so the
        // guard has to be here rather than left to surface as an unhandled bug.
        Assert.Empty(port.Encoded);
        Assert.Equal("Select a layer first.", Assert.Single(reported));
    }

    [Fact]
    public async Task WithNoDocumentOpenEachCommandSaysSoAndTouchesNothing()
    {
        foreach (var id in ClipboardCommandRegistrar.Registered)
        {
            var h = NewRegistrar(withDocument: false);

            await InvokeAsync(h, id);

            Assert.Empty(h.Port.Encoded);
            Assert.Empty(h.Edit.Commands);
            Assert.Equal("Open a picture first.", Assert.Single(h.Reported));
        }
    }

    [Fact]
    public async Task PasteIssuesThePasteCommandForTheDecodedSurface()
    {
        var h = NewRegistrar();

        await InvokeAsync(h, CommandId.Paste);

        Assert.IsType<PasteLayerCommand>(Assert.Single(h.Edit.Commands));
        Assert.Empty(h.Reported);
    }

    /// <summary>
    /// The whole three-state table Paste's gate has to get right. Greying on copied FILES would be the
    /// wrong answer — the person would read a greyed row as their copy having failed — and greying on
    /// nothing at all is the only state where a greyed row is honest.
    /// </summary>
    [Fact]
    public void PasteIsGreyedOnlyWhenTheClipboardHoldsNothingAtAll()
    {
        Assert.False(NewRegistrar(withImage: false).Dispatcher.CanExecute(CommandId.Paste));
        Assert.True(NewRegistrar().Dispatcher.CanExecute(CommandId.Paste));
        Assert.True(
            NewRegistrar(withImage: false, paths: ["C:/pictures/a.png"])
                .Dispatcher.CanExecute(CommandId.Paste)
        );
    }

    [Fact]
    public async Task PasteReportsABusyClipboardRatherThanClaimingItIsEmpty()
    {
        var h = NewRegistrar();
        h.Transport.BusyReadFailuresRemaining = ClipboardService.MaxAttempts + 1;

        await InvokeAsync(h, CommandId.Paste);

        // TryReadAsync answers null for "busy" and for "nothing there" alike, and the gate has already
        // established there WAS something — so "nothing to paste" here would be a false statement.
        Assert.Empty(h.Edit.Commands);
        Assert.Equal(
            "The clipboard is in use by another program. Try again.",
            Assert.Single(h.Reported)
        );
    }

    [Fact]
    public async Task PasteWithAReadThatCarriesNothingSaysThereIsNothingToPaste()
    {
        var h = NewRegistrar(decodesToSurface: false);

        await InvokeAsync(h, CommandId.Paste);

        Assert.Empty(h.Edit.Commands);
        Assert.Equal("There is nothing to paste.", Assert.Single(h.Reported));
    }

    /// <summary>
    /// FR-INT-01's files clause, closed in v0.10b. Reports NOTHING on a clean paste, the way an image
    /// paste does: the new layers are the answer, and a line confirming what the person can already see
    /// is noise.
    /// </summary>
    [Fact]
    public async Task PasteWithCopiedFilesImportsEachOneAsALayer()
    {
        var h = NewRegistrar(withImage: false, paths: ["C:/pictures/a.png", "C:/pictures/b.png"]);

        await InvokeAsync(h, CommandId.Paste);

        Assert.Equal(["C:/pictures/a.png", "C:/pictures/b.png"], h.Places.LoadedPaths);
        Assert.Equal(2, h.Edit.Commands.Count);
        Assert.All(h.Edit.Commands, c => Assert.IsType<PasteLayerCommand>(c, exactMatch: false));
        Assert.Empty(h.Reported);
    }

    /// <summary>
    /// One sentence for the whole batch, not one per file: a status line holds a single message, so a
    /// message per failure would overwrite itself before anyone read it.
    /// </summary>
    [Fact]
    public async Task PasteWithSomeUnreadableFilesLandsTheRestAndSaysSoOnce()
    {
        var h = NewRegistrar(withImage: false, paths: ["C:/a.png", "C:/notes.txt"]);
        h.Places.AsyncLoadFactory = (path, _, _) =>
            path.EndsWith(".txt", StringComparison.Ordinal)
                ? throw new FileFormatException("notes.txt is not an image darkfoto can read.")
                : Task.FromResult(
                    new PlacedSourceResult(
                        TileSurface.CreateUniform(new SizeI(8, 8), TileFormat.Bgra8, 0ul),
                        []
                    )
                );

        await InvokeAsync(h, CommandId.Paste);

        Assert.Single(h.Edit.Commands);
        Assert.Equal(
            "Pasted 1 of 2 files. notes.txt is not an image darkfoto can read.",
            Assert.Single(h.Reported)
        );
    }

    /// <summary>
    /// The degraded configuration, pinned so the sentence stays honest and reachable. The shipped shell
    /// always passes the command; a registrar built without it still owes the person a true answer,
    /// and "there is nothing to paste" is not one when the clipboard holds a file they copied.
    /// </summary>
    [Fact]
    public async Task PasteWithCopiedFilesAndNoPasteFilesCommandNamesTheLimitation()
    {
        var h = NewRegistrar(withImage: false, paths: ["C:/pictures/a.png"], withPasteFiles: false);

        await InvokeAsync(h, CommandId.Paste);

        Assert.Empty(h.Edit.Commands);
        Assert.Equal(
            "Pasting files from the clipboard isn't supported yet. Open them instead.",
            Assert.Single(h.Reported)
        );
    }

    [Fact]
    public async Task PasteReportsARejectedPayloadRatherThanThrowing()
    {
        var h = NewRegistrar();
        h.Port.DecodeFailure = new FileFormatException("The clipboard image could not be read.");

        await InvokeAsync(h, CommandId.Paste);

        Assert.Empty(h.Edit.Commands);
        Assert.Equal("The clipboard image could not be read.", Assert.Single(h.Reported));
    }

    [Fact]
    public async Task PasteReportsAFailedCommand()
    {
        var h = NewRegistrar();
        h.Edit.Result = CommandResult.Fail(
            new CommandFailure("DocumentLimitException", "This picture already has 100 layers.")
        );

        await InvokeAsync(h, CommandId.Paste);

        Assert.Equal("This picture already has 100 layers.", Assert.Single(h.Reported));
        Assert.Empty(h.Selected);
    }

    [Fact]
    public void AttachingTwiceDoesNotThrowOnTheDuplicateRegistration()
    {
        var dispatcher = new CommandDispatcher();
        var registrar = new ClipboardCommandRegistrar(
            dispatcher,
            new ClipboardService(new FakeClipboardTransport(), new FakeClipboardPort()),
            () => new FakeDocumentSurface(),
            () => new LayerId(1),
            _ => { },
            _ => { }
        );

        registrar.Attach();
        registrar.Attach();

        Assert.True(dispatcher.IsRegistered(CommandId.Copy));
    }

    [Fact]
    public void DetachReleasesEveryIdItClaims()
    {
        var h = NewRegistrar();

        new ClipboardCommandRegistrar(
            h.Dispatcher,
            new ClipboardService(h.Transport, h.Port),
            () => null,
            () => null,
            _ => { },
            _ => { }
        ).Detach();

        foreach (var id in ClipboardCommandRegistrar.Registered)
            Assert.False(h.Dispatcher.IsRegistered(id));
    }

    /// <summary>
    /// The paste path end to end on a REAL document: a real PNG decoded by the real codec, adopted by a
    /// real <see cref="PasteLayerCommand"/>. This is the only way to observe
    /// <see cref="PasteLayerCommand.PastedLayerId"/>, which <c>Apply</c> assigns — a fake edit port never
    /// runs <c>Apply</c>, so it can only ever report null. It also pins the ownership contract: resident
    /// bytes return to their pre-paste baseline once the document closes, which they cannot do if the
    /// decode result were disposed before the adopting command ran, or never disposed at all.
    /// </summary>
    [Fact]
    public async Task PasteAdoptsTheSurfaceAndMakesTheNewLayerActive()
    {
        await using var engine = EngineRuntime.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var transport = await PngOnTheClipboardAsync(engine, new SizeI(8, 8));
        long baseline = engine.Memory.Status.ResidentBytes;

        var document = await engine.Documents.CreateAsync(
            new SizeI(32, 32),
            72.0,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );
        using var surface = new DocumentSurface(engine.Documents, engine, document, a => a());
        var selected = new List<LayerId>();
        var reported = new List<string>();
        var faults = new List<Exception>();
        var dispatcher = new CommandDispatcher((_, ex) => faults.Add(ex));
        new ClipboardCommandRegistrar(
            dispatcher,
            new ClipboardService(transport, new ClipboardCodecAdapter(engine)),
            () => surface,
            () => null,
            selected.Add,
            reported.Add
        ).Attach();

        await dispatcher.InvokeAsync(CommandId.Paste);

        Assert.Empty(faults);
        Assert.Empty(reported);
        var pasted = Assert.Single(selected);
        Assert.Equal(2, document.CurrentRevision.Root.Children.Length);
        Assert.Equal(pasted, document.CurrentRevision.Root.Children[^1].Id);

        await engine.Documents.CloseAsync(document.Id);
        Assert.Equal(baseline, engine.Memory.Status.ResidentBytes);
    }

    /// <summary>Real PNG bytes on a fake transport, encoded by the engine's own clipboard codec.</summary>
    private static async Task<FakeClipboardTransport> PngOnTheClipboardAsync(
        EngineRuntime engine,
        SizeI size
    )
    {
        var seed = await engine.Documents.CreateAsync(
            size,
            72.0,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );
        var payload = await new ClipboardCodecAdapter(engine).EncodeAsync(
            seed.Id,
            ClipboardScope.MergedInSelection,
            null,
            Ct
        );
        var transport = new FakeClipboardTransport().Offer(
            ClipboardSourceFormat.Png,
            payload.Png.ToArray()
        );
        await engine.Documents.CloseAsync(seed.Id);
        return transport;
    }

    [Fact]
    public async Task CutIsNamedCut()
    {
        var h = NewRegistrar(activeLayer: new LayerId(7));

        await InvokeAsync(h, CommandId.Cut);

        var command = Assert.IsType<ClearSelectionCommand>(Assert.Single(h.Edit.Commands));
        Assert.Equal("Cut", command.DisplayName);
    }

    [Theory]
    [InlineData(CommandId.Cut)]
    [InlineData(CommandId.Copy)]
    [InlineData(CommandId.CopyMerged)]
    [InlineData(CommandId.Paste)]
    public void InQuickMask_TheRowGreys(CommandId id)
    {
        var dispatcher = new CommandDispatcher();
        var transport = new FakeClipboardTransport();
        transport.Offer(ClipboardSourceFormat.Png, 1, 2, 3);
        bool quickMask = true;
        new ClipboardCommandRegistrar(
            dispatcher,
            new ClipboardService(transport, new FakeClipboardPort(), (_, _) => Task.CompletedTask),
            () => new FakeDocumentSurface(),
            () => new LayerId(7),
            _ => { },
            _ => { },
            isQuickMask: () => quickMask
        ).Attach();

        Assert.False(dispatcher.CanExecute(id));
        quickMask = false;
        Assert.True(dispatcher.CanExecute(id));
    }
}
