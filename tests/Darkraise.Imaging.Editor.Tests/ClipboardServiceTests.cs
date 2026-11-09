using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Clipboard;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

public sealed class ClipboardServiceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static ClipboardService Create(
        FakeClipboardTransport transport,
        FakeClipboardPort port,
        List<TimeSpan>? delays = null
    ) =>
        new(
            transport,
            port,
            (d, _) =>
            {
                delays?.Add(d);
                return Task.CompletedTask;
            }
        );

    /// <summary>A distinct payload per source format, so a failure names which one the service reached for.</summary>
    private static byte Marker(ClipboardSourceFormat format) => (byte)(0xA0 + (byte)format);

    [Fact]
    public async Task TryRead_PrefersPngOverEveryDibForm()
    {
        var transport = new FakeClipboardTransport()
            .Offer(ClipboardSourceFormat.Dib, 3)
            .Offer(ClipboardSourceFormat.DibV5, 2)
            .Offer(ClipboardSourceFormat.Png, 1);
        var port = new FakeClipboardPort();

        using var result = await Create(transport, port).TryReadAsync(Ct);

        Assert.NotNull(result);
        var decoded = Assert.Single(port.Decoded);
        Assert.Equal(ClipboardFormat.Png, decoded.Format);
        Assert.Equal([1], decoded.Bytes.ToArray());
        Assert.Empty(decoded.Paths);
    }

    [Theory]
    [InlineData(ClipboardSourceFormat.Png, ClipboardSourceFormat.DibV5, ClipboardFormat.Png)]
    [InlineData(ClipboardSourceFormat.DibV5, ClipboardSourceFormat.Dib, ClipboardFormat.DibV5)]
    [InlineData(ClipboardSourceFormat.Dib, ClipboardSourceFormat.Bitmap, ClipboardFormat.Dib)]
    public async Task TryRead_PrefersTheEarlierFormat_OfEveryAdjacentPair(
        ClipboardSourceFormat preferred,
        ClipboardSourceFormat alsoOffered,
        ClipboardFormat expected
    )
    {
        var transport = new FakeClipboardTransport().Offer(alsoOffered, Marker(alsoOffered)).Offer(preferred, Marker(preferred));
        var port = new FakeClipboardPort();

        using var result = await Create(transport, port).TryReadAsync(Ct);

        Assert.NotNull(result);
        var decoded = Assert.Single(port.Decoded);
        Assert.Equal(expected, decoded.Format);
        Assert.Equal([Marker(preferred)], decoded.Bytes.ToArray());
    }

    [Theory]
    [InlineData(ClipboardSourceFormat.DibV5, ClipboardFormat.DibV5)]
    [InlineData(ClipboardSourceFormat.Dib, ClipboardFormat.Dib)]
    [InlineData(ClipboardSourceFormat.Bitmap, ClipboardFormat.DibV5)]
    public async Task TryRead_FallsBackInOrder_AndNormalizesCfBitmapToDibV5(
        ClipboardSourceFormat offered,
        ClipboardFormat expected
    )
    {
        var transport = new FakeClipboardTransport().Offer(offered, 42);
        var port = new FakeClipboardPort();

        using var result = await Create(transport, port).TryReadAsync(Ct);

        Assert.NotNull(result);
        var decoded = Assert.Single(port.Decoded);
        Assert.Equal(expected, decoded.Format); // Bitmap->Dib or a dropped Bitmap fails here
        Assert.Equal([42], decoded.Bytes.ToArray());
    }

    [Fact]
    public async Task TryRead_PrefersAnImageOverDroppedFiles()
    {
        var transport = new FakeClipboardTransport { Paths = ["dropped.png"] }.Offer(ClipboardSourceFormat.Dib, 9);
        var port = new FakeClipboardPort();

        using var result = await Create(transport, port).TryReadAsync(Ct);

        Assert.NotNull(result);
        var decoded = Assert.Single(port.Decoded);
        Assert.Equal(ClipboardFormat.Dib, decoded.Format);
        Assert.Empty(decoded.Paths); // the dropped files must not ride along on an image decode
        Assert.Empty(result.FilePaths);
    }

    [Fact]
    public async Task TryRead_SurfacesTheDecodedSize()
    {
        var transport = new FakeClipboardTransport().Offer(ClipboardSourceFormat.Png, 1);
        var port = new FakeClipboardPort { DecodedSurface = FakeClipboardPort.Surface(320, 200) };

        using var result = await Create(transport, port).TryReadAsync(Ct);

        Assert.NotNull(result);
        Assert.Equal(new SizeI(320, 200), result.Size);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TryRead_CarriesHasAlphaFromTheDecoder(bool hasAlpha)
    {
        var transport = new FakeClipboardTransport().Offer(ClipboardSourceFormat.Png, 1);
        var port = new FakeClipboardPort { DecodedHasAlpha = hasAlpha };

        using var result = await Create(transport, port).TryReadAsync(Ct);

        Assert.NotNull(result);
        Assert.Equal(hasAlpha, result.HasAlpha);
    }

    [Fact]
    public async Task TryRead_CarriesTheDecodersFilePaths_OnTheImageBranch()
    {
        var transport = new FakeClipboardTransport().Offer(ClipboardSourceFormat.Png, 1);
        var port = new FakeClipboardPort { DecodedPaths = ["resolved.tif"] };

        using var result = await Create(transport, port).TryReadAsync(Ct);

        Assert.NotNull(result);
        Assert.Equal(["resolved.tif"], result.FilePaths.ToArray());
    }

    [Fact]
    public async Task TryRead_HdropOnly_ReturnsPathsWithNoSize()
    {
        var transport = new FakeClipboardTransport { Paths = ["a.png", "b.tif"] };
        // A surface the decoder would never return for CF_HDROP, so a size forwarded from it is visible here.
        var port = new FakeClipboardPort { DecodedSurface = FakeClipboardPort.Surface(11, 22) };

        using var result = await Create(transport, port).TryReadAsync(Ct);

        Assert.NotNull(result);
        Assert.Null(result.Size);
        Assert.Equal(["a.png", "b.tif"], result.FilePaths.ToArray());
        var decoded = Assert.Single(port.Decoded);
        Assert.Equal(ClipboardFormat.HdropPaths, decoded.Format);
        Assert.Equal(["a.png", "b.tif"], decoded.Paths.ToArray());
        Assert.True(decoded.Bytes.IsEmpty);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TryRead_Hdrop_CarriesHasAlphaFromTheDecoder(bool hasAlpha)
    {
        var transport = new FakeClipboardTransport { Paths = ["a.png"] };
        var port = new FakeClipboardPort { DecodedHasAlpha = hasAlpha };

        using var result = await Create(transport, port).TryReadAsync(Ct);

        Assert.NotNull(result);
        Assert.Equal(hasAlpha, result.HasAlpha);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TryRead_HandsBackTheDecodersOwnResult(bool dropOnly)
    {
        var transport = new FakeClipboardTransport();
        if (dropOnly)
            transport.Paths = ["a.png"];
        else
            transport.Offer(ClipboardSourceFormat.Png, 1);
        var port = new FakeClipboardPort();

        using var result = await Create(transport, port).TryReadAsync(Ct);

        Assert.NotNull(result);
        Assert.Same(Assert.Single(port.Results), result.Decoded);
    }

    [Fact]
    public async Task TryRead_ReturnsNull_WhenNothingUsableIsOffered()
    {
        var port = new FakeClipboardPort();

        Assert.Null(await Create(new FakeClipboardTransport(), port).TryReadAsync(Ct));
        Assert.Empty(port.Decoded);
    }

    [Fact]
    public async Task TryRead_RetriesABusyClipboard_ThenGivesUpWithoutThrowing()
    {
        var transport = new FakeClipboardTransport { BusyFailuresRemaining = int.MaxValue };
        var delays = new List<TimeSpan>();

        Assert.Null(await Create(transport, new FakeClipboardPort(), delays).TryReadAsync(Ct));

        Assert.Equal(ClipboardService.MaxAttempts, transport.AvailableCalls);
        Assert.Equal(ClipboardService.MaxAttempts - 1, delays.Count);
        Assert.All(delays, d => Assert.Equal(ClipboardService.RetryDelay, d));
    }

    [Fact]
    public async Task TryRead_SucceedsOnTheLastAllowedAttempt()
    {
        var transport = new FakeClipboardTransport { BusyFailuresRemaining = 4 };
        transport.Offer(ClipboardSourceFormat.Png, 7);

        using var result = await Create(transport, new FakeClipboardPort()).TryReadAsync(Ct);

        Assert.NotNull(result); // a four-attempt policy fails here, a six-attempt one is caught above
    }

    [Fact]
    public async Task TryRead_RetriesTheByteReadItself_NotOnlyTheFormatProbe()
    {
        var transport = new FakeClipboardTransport { BusyReadFailuresRemaining = 2 };
        transport.Offer(ClipboardSourceFormat.Png, 5);
        var delays = new List<TimeSpan>();

        using var result = await Create(transport, new FakeClipboardPort(), delays).TryReadAsync(Ct);

        Assert.NotNull(result);
        Assert.Equal(1, transport.AvailableCalls);
        Assert.Equal(3, transport.ReadCalls);
        Assert.Equal(2, delays.Count);
    }

    [Fact]
    public async Task TryRead_RetriesThePathReadItself_NotOnlyTheFormatProbe()
    {
        var transport = new FakeClipboardTransport { Paths = ["a.png"], BusyReadFailuresRemaining = 2 };
        var delays = new List<TimeSpan>();

        using var result = await Create(transport, new FakeClipboardPort(), delays).TryReadAsync(Ct);

        Assert.NotNull(result);
        Assert.Equal(["a.png"], result.FilePaths.ToArray());
        Assert.Equal(1, transport.AvailableCalls);
        Assert.Equal(3, transport.ReadCalls);
        Assert.Equal(2, delays.Count);
    }

    [Fact]
    public void RetryPolicy_MatchesDocTwelve()
    {
        // doc 12 §Clipboard: "bounded retry (5 x 10 ms)".
        Assert.Equal(5, ClipboardService.MaxAttempts);
        Assert.Equal(TimeSpan.FromMilliseconds(10), ClipboardService.RetryDelay);
    }

    [Fact]
    public async Task TryRead_WaitsForReal_WhenNoDelayIsInjected()
    {
        var transport = new FakeClipboardTransport { BusyFailuresRemaining = 1 };
        transport.Offer(ClipboardSourceFormat.Png, 8);

        using var result = await new ClipboardService(transport, new FakeClipboardPort()).TryReadAsync(Ct);

        Assert.NotNull(result);
        Assert.Equal(2, transport.AvailableCalls);
    }

    [Fact]
    public async Task TryRead_PropagatesCancellation()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        var transport = new FakeClipboardTransport().Offer(ClipboardSourceFormat.Png, 1);
        var port = new FakeClipboardPort();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await Create(transport, port).TryReadAsync(cts.Token)
        );
        Assert.Empty(port.Decoded);
    }

    [Theory]
    [InlineData(ClipboardSourceFormat.Png)]
    [InlineData(ClipboardSourceFormat.DibV5)]
    [InlineData(ClipboardSourceFormat.Dib)]
    [InlineData(ClipboardSourceFormat.Bitmap)]
    public void HasImage_IsTrueForEveryImageFormat(ClipboardSourceFormat format)
    {
        var transport = new FakeClipboardTransport().Offer(format, Marker(format));

        Assert.True(Create(transport, new FakeClipboardPort()).HasImage());
    }

    [Fact]
    public void HasImage_IsFalse_ForAnEmptyClipboardOrFilesAlone()
    {
        var port = new FakeClipboardPort();

        Assert.False(Create(new FakeClipboardTransport(), port).HasImage());
        Assert.False(Create(new FakeClipboardTransport { Paths = ["a.png"] }, port).HasImage());
    }

    [Theory]
    [InlineData(ClipboardSourceFormat.Png)]
    [InlineData(ClipboardSourceFormat.DibV5)]
    [InlineData(ClipboardSourceFormat.Dib)]
    [InlineData(ClipboardSourceFormat.Bitmap)]
    public void HasContent_IsTrueForEveryImageFormat(ClipboardSourceFormat format)
    {
        var transport = new FakeClipboardTransport().Offer(format, Marker(format));

        Assert.True(Create(transport, new FakeClipboardPort()).HasContent());
    }

    /// <summary>
    /// The one state where HasContent and HasImage must DISAGREE. Paste gates on this one so a clipboard
    /// holding copied files keeps the row live and gets told files are not supported yet, rather than
    /// being greyed out and read as a failed copy.
    /// </summary>
    [Fact]
    public void HasContent_IsTrueForFilesAlone_WhereHasImageIsFalse()
    {
        var service = Create(new FakeClipboardTransport { Paths = ["a.png"] }, new FakeClipboardPort());

        Assert.True(service.HasContent());
        Assert.False(service.HasImage());
    }

    [Fact]
    public void HasContent_IsFalse_ForAnEmptyClipboard()
    {
        Assert.False(Create(new FakeClipboardTransport(), new FakeClipboardPort()).HasContent());
    }

    [Fact]
    public void HasContent_IsFalse_AndDoesNotRetry_WhenTheClipboardIsLocked()
    {
        var transport = new FakeClipboardTransport { BusyFailuresRemaining = int.MaxValue };
        transport.Offer(ClipboardSourceFormat.Png, 1);

        Assert.False(Create(transport, new FakeClipboardPort()).HasContent());
        Assert.Equal(1, transport.AvailableCalls);
    }

    [Fact]
    public void HasImage_IsFalse_AndDoesNotRetry_WhenTheClipboardIsLocked()
    {
        var transport = new FakeClipboardTransport { BusyFailuresRemaining = int.MaxValue };
        transport.Offer(ClipboardSourceFormat.Png, 1);

        Assert.False(Create(transport, new FakeClipboardPort()).HasImage());
        Assert.Equal(1, transport.AvailableCalls);
    }

    [Fact]
    public async Task TryGetImageSize_ReturnsTheDecodedSize()
    {
        var transport = new FakeClipboardTransport().Offer(ClipboardSourceFormat.Png, 1);
        var port = new FakeClipboardPort { DecodedSurface = FakeClipboardPort.Surface(96, 48) };

        Assert.Equal(new SizeI(96, 48), await Create(transport, port).TryGetImageSizeAsync(Ct));
    }

    [Fact]
    public async Task TryGetImageSize_IsNull_WhenTheClipboardHoldsNoImage()
    {
        var transport = new FakeClipboardTransport { Paths = ["a.png"] };

        Assert.Null(await Create(transport, new FakeClipboardPort()).TryGetImageSizeAsync(Ct));
    }

    [Fact]
    public async Task TryRead_PropagatesADecodeRejection()
    {
        var transport = new FakeClipboardTransport().Offer(ClipboardSourceFormat.Dib, 1, 2, 3);
        var port = new FakeClipboardPort { DecodeFailure = new MalformedFileException("truncated DIB header") };

        await Assert.ThrowsAsync<MalformedFileException>(async () => await Create(transport, port).TryReadAsync(Ct));
    }

    [Fact]
    public async Task TryGetImageSize_IsNull_WhenTheDecodeRejectsThePayload()
    {
        var transport = new FakeClipboardTransport().Offer(ClipboardSourceFormat.Dib, 1, 2, 3);
        var port = new FakeClipboardPort { DecodeFailure = new MalformedFileException("truncated DIB header") };

        Assert.Null(await Create(transport, port).TryGetImageSizeAsync(Ct));
    }

    [Fact]
    public async Task TryGetImageSize_StillPropagatesCancellation()
    {
        var transport = new FakeClipboardTransport().Offer(ClipboardSourceFormat.Png, 1);
        var port = new FakeClipboardPort { DecodeFailure = new OperationCanceledException() };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await Create(transport, port).TryGetImageSizeAsync(Ct)
        );
    }

    [Theory]
    [InlineData(CopyMode.ActiveLayer, ClipboardScope.ActiveLayerInSelection)]
    [InlineData(CopyMode.Merged, ClipboardScope.MergedInSelection)]
    public async Task Copy_MapsModeToScope_AndPublishesTheEncodedPayload(CopyMode mode, ClipboardScope expected)
    {
        var transport = new FakeClipboardTransport();
        var port = new FakeClipboardPort();
        var id = new DocumentId(Guid.NewGuid());

        Assert.True(await Create(transport, port).CopyAsync(id, mode, new LayerId(7), Ct));

        var (document, scope, activeLayer) = Assert.Single(port.Encoded);
        Assert.Equal(id, document);
        Assert.Equal(expected, scope);
        Assert.Equal(new LayerId(7), activeLayer); // the shell's active layer reaches the codec

        Assert.Same(port.Payload, transport.Written);
    }

    [Fact]
    public async Task Copy_RetriesABusyWrite_ThenSucceeds()
    {
        var transport = new FakeClipboardTransport { BusyFailuresRemaining = 2 };
        var port = new FakeClipboardPort();
        var delays = new List<TimeSpan>();

        Assert.True(await Create(transport, port, delays).CopyAsync(new DocumentId(Guid.NewGuid()), CopyMode.Merged, null, Ct));
        Assert.Equal(3, transport.WriteCalls);
        Assert.Equal(2, delays.Count);
        Assert.Single(port.Encoded);
    }

    [Fact]
    public async Task Copy_ReturnsFalse_WhenTheClipboardStaysLocked()
    {
        var transport = new FakeClipboardTransport { BusyFailuresRemaining = int.MaxValue };
        var port = new FakeClipboardPort();

        Assert.False(await Create(transport, port).CopyAsync(new DocumentId(Guid.NewGuid()), CopyMode.Merged, null, Ct));
        Assert.Equal(ClipboardService.MaxAttempts, transport.WriteCalls);
        Assert.Single(port.Encoded); // one encode feeds every write attempt
    }

    [Fact]
    public async Task CopyDeveloped_WritesTheDevelopedPayload_NotTheDocumentsOwn()
    {
        var transport = new FakeClipboardTransport();
        var port = new FakeClipboardPort();
        var service = Create(transport, port);
        var id = new DocumentId(Guid.NewGuid());
        var brighter = DevelopParameters.Defaults with { Tone = new ToneSettings { ExposureEv = 1 } };

        Assert.True(await service.CopyDevelopedAsync(id, brighter, null, Ct));

        Assert.Equal((id, brighter, (DevelopCrop?)null), Assert.Single(port.EncodedDeveloped));
        Assert.Empty(port.Encoded);
        Assert.Equal(port.Payload, transport.Written);
    }

    [Fact]
    public async Task TextRoundTripsThroughTheTransport()
    {
        var transport = new FakeClipboardTransport();
        var service = Create(transport, new FakeClipboardPort());

        Assert.True(await service.CopyTextAsync("caption", Ct));
        Assert.Equal("caption", transport.Text);
        Assert.Equal("caption", await service.TryReadTextAsync(Ct));
    }

    [Fact]
    public async Task ABusyClipboard_StaysBusyThroughEveryRetry_AndTheTextCopyReportsFalse()
    {
        var transport = new FakeClipboardTransport { BusyFailuresRemaining = ClipboardService.MaxAttempts };
        var service = Create(transport, new FakeClipboardPort());

        Assert.False(await service.CopyTextAsync("caption", Ct));
        Assert.Null(transport.Text);
    }
}

public sealed class ClipboardCodecAdapterTests
{
    [Fact]
    public async Task Encode_UsesTheNamedDocumentsOwnRevision()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var wide = await NewDocument(engine, new SizeI(64, 32), ct);
        var tall = await NewDocument(engine, new SizeI(16, 48), ct);
        var adapter = new ClipboardCodecAdapter(engine);

        Assert.Equal(new SizeI(64, 32), await RoundTripSize(adapter, wide.Id, ct));
        Assert.Equal(new SizeI(16, 48), await RoundTripSize(adapter, tall.Id, ct));
    }

    [Fact]
    public async Task Encode_Throws_WhenTheDocumentIsNotOpen()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var adapter = new ClipboardCodecAdapter(engine);

        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await adapter.EncodeAsync(new DocumentId(Guid.NewGuid()), ClipboardScope.MergedInSelection, null, ct)
        );
    }

    /// <summary>
    /// The service is the only owner of a decoded surface until a caller takes it, so the size-only probe
    /// must release what it decoded; a leak shows up as tile bytes never returned to the memory manager.
    /// </summary>
    [Fact]
    public async Task TryGetImageSize_ReleasesTheSurfaceItDecoded()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var document = await NewDocument(engine, new SizeI(512, 512), ct);
        var adapter = new ClipboardCodecAdapter(engine);
        var payload = await adapter.EncodeAsync(document.Id, ClipboardScope.MergedInSelection, null, ct);
        var transport = new FakeClipboardTransport().Offer(ClipboardSourceFormat.Png, payload.Png.ToArray());
        var service = new ClipboardService(transport, adapter);

        long baseline = engine.Memory.Status.ResidentBytes;
        var read = await service.TryReadAsync(ct);
        Assert.NotNull(read);
        Assert.True(
            engine.Memory.Status.ResidentBytes > baseline,
            "a decoded surface must hold real tile buffers, or this test proves nothing"
        );
        read.Dispose();
        Assert.Equal(baseline, engine.Memory.Status.ResidentBytes);

        Assert.Equal(new SizeI(512, 512), await service.TryGetImageSizeAsync(ct));
        Assert.Equal(baseline, engine.Memory.Status.ResidentBytes);
    }

    /// <summary>
    /// HasImage gates on format presence, never validity, so a clipboard advertising an image it cannot back
    /// with decodable bytes reaches the codec. Doc 12 §Error handling: a malformed payload is a codec
    /// rejection surfaced to the user, never a crash — so the New Document size probe must simply offer no
    /// preset while an explicit paste still gets an exception to toast.
    /// </summary>
    [Theory]
    [InlineData(ClipboardSourceFormat.Png)]
    [InlineData(ClipboardSourceFormat.DibV5)]
    [InlineData(ClipboardSourceFormat.Dib)]
    public async Task GarbageBytes_FailAnExplicitRead_ButOnlySuppressTheSizeProbe(ClipboardSourceFormat offered)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var service = new ClipboardService(new FakeClipboardTransport().Offer(offered), new ClipboardCodecAdapter(engine));

        Assert.Null(await service.TryGetImageSizeAsync(ct));
        Assert.NotNull(await Record.ExceptionAsync(async () => await service.TryReadAsync(ct)));
    }

    private static Task<Document> NewDocument(EngineRuntime engine, SizeI size, CancellationToken ct) =>
        engine.Documents.CreateAsync(size, 72, ColorDepth.Bpc8, ColorProfileId.SRgb, BackgroundFill.White, ct);

    private static async Task<SizeI> RoundTripSize(ClipboardCodecAdapter adapter, DocumentId id, CancellationToken ct)
    {
        var payload = await adapter.EncodeAsync(id, ClipboardScope.MergedInSelection, null, ct);
        using var decoded = await adapter.DecodeAsync(new ClipboardPixels(ClipboardFormat.Png, payload.Png, []), ct);
        return Assert.IsType<TileSurface>(decoded.Surface).Size;
    }
}
