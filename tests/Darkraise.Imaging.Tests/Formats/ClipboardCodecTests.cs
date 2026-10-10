using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Clipboard;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

public sealed class ClipboardCodecTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static TileStore NewStore() => TileStore.CreateForTests(64L * 1024 * 1024);

    [Fact]
    public async Task DecodeDibV5_PreservesAlpha()
    {
        var store = NewStore();
        byte[] dib = DibV5.Encode(SyntheticImage.BgraWithAlpha(8, 8), new SizeI(8, 8)); // premultiplied-aware
        var codec = new ClipboardCodec(store, TestEngines.Text);
        var result = await codec.DecodeAsync(new ClipboardPixels(ClipboardFormat.DibV5, dib, ImmutableArray<string>.Empty), Ct);
        Assert.True(result.HasAlpha);
        Assert.NotNull(result.Surface);
    }

    [Fact]
    public async Task Encode_EmitsPngAndDibV5AndDib_Together()
    {
        var (store, revision) = TestDocs.TwoLayerRgb8(px: 64);
        var codec = new ClipboardCodec(store, TestEngines.Text);
        var payload = await codec.EncodeAsync(revision, ClipboardScope.MergedInSelection, null, Ct);
        Assert.False(payload.Png.IsEmpty);
        Assert.False(payload.DibV5.IsEmpty);
        Assert.False(payload.Dib.IsEmpty);
    }

    [Fact]
    public async Task DecodeDibV5_RoundTripsPixelsExactly()
    {
        var store = NewStore();
        var size = new SizeI(17, 9);
        byte[] pixels = SyntheticImage.BgraWithAlpha(size.Width, size.Height);
        byte[] dib = DibV5.Encode(pixels, size);
        var codec = new ClipboardCodec(store, TestEngines.Text);

        var result = await codec.DecodeAsync(new ClipboardPixels(ClipboardFormat.DibV5, dib, ImmutableArray<string>.Empty), Ct);

        Assert.NotNull(result.Surface);
        AssertPixel(result.Surface!, pixels, size, 0, 0);
        AssertPixel(result.Surface!, pixels, size, size.Width - 1, size.Height - 1);
        AssertPixel(result.Surface!, pixels, size, 10, 4);
    }

    [Fact]
    public async Task DecodeLegacyDib_AlwaysReportsOpaque_EvenThoughAlphaByteIsPresent()
    {
        var store = NewStore();
        var size = new SizeI(6, 5);
        byte[] pixels = SyntheticImage.BgraWithAlpha(size.Width, size.Height); // varying (non-0xFF) alpha
        byte[] dib = DibV5.EncodeLegacyDib(pixels, size);
        var codec = new ClipboardCodec(store, TestEngines.Text);

        var result = await codec.DecodeAsync(new ClipboardPixels(ClipboardFormat.Dib, dib, ImmutableArray<string>.Empty), Ct);

        Assert.False(result.HasAlpha);
        Assert.NotNull(result.Surface);
        using var lease = result.Surface!.ReadTile(new TileIndex(0, 0));
        // B/G/R round-trip through the 24bpp legacy path; A is forced fully opaque regardless of source.
        Assert.Equal(pixels[0], lease.Pixels[0]);
        Assert.Equal(pixels[1], lease.Pixels[1]);
        Assert.Equal(pixels[2], lease.Pixels[2]);
        Assert.Equal((byte)0xFF, lease.Pixels[3]);
    }

    [Fact]
    public async Task DecodeDibV5_TopDown_MatchesBottomUp_SamePixels()
    {
        var size = new SizeI(6, 5);
        byte[] pixels = SyntheticImage.Bgra8(size.Width, size.Height, seed: 33);
        var codec = new ClipboardCodec(NewStore(), TestEngines.Text);

        byte[] bottomUpPixels = DibTestBuilder.PackPixels32(pixels, size, bottomUp: true);
        byte[] bottomUpDib = DibTestBuilder.Concat(
            DibTestBuilder.BuildV5Header(
                size.Width,
                size.Height,
                32,
                3,
                0x00FF0000,
                0x0000FF00,
                0x000000FF,
                0xFF000000,
                (uint)bottomUpPixels.Length
            ),
            bottomUpPixels
        );

        byte[] topDownPixels = DibTestBuilder.PackPixels32(pixels, size, bottomUp: false);
        byte[] topDownDib = DibTestBuilder.Concat(
            DibTestBuilder.BuildV5Header(
                size.Width,
                -size.Height,
                32,
                3,
                0x00FF0000,
                0x0000FF00,
                0x000000FF,
                0xFF000000,
                (uint)topDownPixels.Length
            ),
            topDownPixels
        );

        var bottomResult = await codec.DecodeAsync(
            new ClipboardPixels(ClipboardFormat.DibV5, bottomUpDib, ImmutableArray<string>.Empty),
            Ct
        );
        var topResult = await codec.DecodeAsync(
            new ClipboardPixels(ClipboardFormat.DibV5, topDownDib, ImmutableArray<string>.Empty),
            Ct
        );

        AssertPixel(bottomResult.Surface!, pixels, size, 0, 0);
        AssertPixel(bottomResult.Surface!, pixels, size, size.Width - 1, size.Height - 1);
        AssertPixel(topResult.Surface!, pixels, size, 0, 0);
        AssertPixel(topResult.Surface!, pixels, size, size.Width - 1, size.Height - 1);
    }

    /// <summary>
    /// The layout Windows itself produces when it synthesizes CF_DIBV5 from a CF_BITMAP or a CF_DIB on the
    /// clipboard. A packed DIB places its pixel data after the header AND its color table, and for
    /// BI_BITFIELDS that table is three DWORDs — appended even though a BITMAPV5HEADER already carries the
    /// same masks as fields. Measured on Windows 11 26200, which leaves bV5AlphaMask zero. Reading offset
    /// 124 as the first pixel byte consumes the mask block as three pixels and slides the whole image,
    /// with exactly twelve bytes to spare so no bounds check ever trips.
    /// </summary>
    [Fact]
    public async Task DecodeDibV5_SkipsTheBitfieldsMaskBlock_WhenTheProducerPacksOne()
    {
        var size = new SizeI(5, 3); // width is not the 3-pixel shift, so a slide crosses row boundaries
        byte[] stored = ShiftProofPixels(size, alpha: 0x00);
        byte[] expected = ShiftProofPixels(size, alpha: 0xFF); // no alpha mask declared, so opaque

        byte[] dib = DibTestBuilder.Concat(
            DibTestBuilder.Concat(
                DibTestBuilder.BuildV5Header(
                    size.Width,
                    size.Height,
                    32,
                    3,
                    0x00FF0000,
                    0x0000FF00,
                    0x000000FF,
                    0,
                    (uint)(size.Width * size.Height * 4)
                ),
                DibTestBuilder.BitfieldsMaskBlock(0x00FF0000, 0x0000FF00, 0x000000FF)
            ),
            DibTestBuilder.PackPixels32(stored, size, bottomUp: true)
        );

        var codec = new ClipboardCodec(NewStore(), TestEngines.Text);
        var result = await codec.DecodeAsync(new ClipboardPixels(ClipboardFormat.DibV5, dib, ImmutableArray<string>.Empty), Ct);

        Assert.False(result.HasAlpha);
        Assert.NotNull(result.Surface);
        for (int y = 0; y < size.Height; y++)
        {
            for (int x = 0; x < size.Width; x++)
                AssertPixel(result.Surface!, expected, size, x, y);
        }
    }

    /// <summary>
    /// The other side of the same discriminator: a producer that omits the block — which this codec's own
    /// encoder does — must not have twelve bytes skipped out from under it.
    /// </summary>
    [Fact]
    public async Task DecodeDibV5_KeepsEveryPixel_WhenTheProducerOmitsTheMaskBlock()
    {
        var size = new SizeI(5, 3);
        byte[] pixels = ShiftProofPixels(size, alpha: 0xFF);

        byte[] dib = DibTestBuilder.Concat(
            DibTestBuilder.BuildV5Header(
                size.Width,
                size.Height,
                32,
                3,
                0x00FF0000,
                0x0000FF00,
                0x000000FF,
                0xFF000000,
                (uint)(size.Width * size.Height * 4)
            ),
            DibTestBuilder.PackPixels32(pixels, size, bottomUp: true)
        );

        var codec = new ClipboardCodec(NewStore(), TestEngines.Text);
        var result = await codec.DecodeAsync(new ClipboardPixels(ClipboardFormat.DibV5, dib, ImmutableArray<string>.Empty), Ct);

        Assert.True(result.HasAlpha);
        Assert.NotNull(result.Surface);
        for (int y = 0; y < size.Height; y++)
        {
            for (int x = 0; x < size.Width; x++)
                AssertPixel(result.Surface!, pixels, size, x, y);
        }
    }

    /// <summary>
    /// A BITMAPV5HEADER declaring LCS_PROFILE_EMBEDDED places its ICC profile AFTER the pixel array, so
    /// the payload runs longer than header-plus-pixels by the profile's own size — and an ICC profile is
    /// never smaller than its own 128-byte header. Those trailing bytes are not a colour table, and no
    /// bounds check ever trips on them, so a discriminator that reads "twelve bytes to spare" as proof of
    /// a mask block slides the whole image by three pixels in silence.
    /// </summary>
    [Fact]
    public async Task DecodeDibV5_KeepsEveryPixel_WhenAnEmbeddedProfileFollowsThePixels()
    {
        var size = new SizeI(5, 3);
        byte[] pixels = ShiftProofPixels(size, alpha: 0xFF);
        byte[] packed = DibTestBuilder.PackPixels32(pixels, size, bottomUp: true);
        byte[] profile = DibTestBuilder.EmbeddedProfile(128);

        byte[] dib = DibTestBuilder.Concat(
            DibTestBuilder.Concat(
                DibTestBuilder.WithEmbeddedProfile(
                    DibTestBuilder.BuildV5Header(
                        size.Width,
                        size.Height,
                        32,
                        3,
                        0x00FF0000,
                        0x0000FF00,
                        0x000000FF,
                        0xFF000000,
                        (uint)(size.Width * size.Height * 4)
                    ),
                    profileOffset: (uint)(DibTestBuilder.V5HeaderSize + packed.Length),
                    profileSize: (uint)profile.Length
                ),
                packed
            ),
            profile
        );

        var codec = new ClipboardCodec(NewStore(), TestEngines.Text);
        var result = await codec.DecodeAsync(new ClipboardPixels(ClipboardFormat.DibV5, dib, ImmutableArray<string>.Empty), Ct);

        Assert.True(result.HasAlpha);
        Assert.NotNull(result.Surface);
        for (int y = 0; y < size.Height; y++)
        {
            for (int x = 0; x < size.Width; x++)
                AssertPixel(result.Surface!, pixels, size, x, y);
        }
    }

    /// <summary>
    /// Both at once, which is what stops the discriminator over-correcting in the other direction: a
    /// producer may pack the mask block AND embed a profile, and the block still has to be skipped even
    /// though the tail sitting after the pixels dwarfs it.
    /// </summary>
    [Fact]
    public async Task DecodeDibV5_SkipsTheBitfieldsMaskBlock_WhenAProfileAlsoFollowsThePixels()
    {
        var size = new SizeI(5, 3);
        byte[] stored = ShiftProofPixels(size, alpha: 0x00);
        byte[] expected = ShiftProofPixels(size, alpha: 0xFF); // no alpha mask declared, so opaque
        byte[] packed = DibTestBuilder.PackPixels32(stored, size, bottomUp: true);
        byte[] profile = DibTestBuilder.EmbeddedProfile(128);

        byte[] dib = DibTestBuilder.Concat(
            DibTestBuilder.Concat(
                DibTestBuilder.Concat(
                    DibTestBuilder.WithEmbeddedProfile(
                        DibTestBuilder.BuildV5Header(
                            size.Width,
                            size.Height,
                            32,
                            3,
                            0x00FF0000,
                            0x0000FF00,
                            0x000000FF,
                            0,
                            (uint)(size.Width * size.Height * 4)
                        ),
                        profileOffset: (uint)(DibTestBuilder.V5HeaderSize + 12 + packed.Length),
                        profileSize: (uint)profile.Length
                    ),
                    DibTestBuilder.BitfieldsMaskBlock(0x00FF0000, 0x0000FF00, 0x000000FF)
                ),
                packed
            ),
            profile
        );

        var codec = new ClipboardCodec(NewStore(), TestEngines.Text);
        var result = await codec.DecodeAsync(new ClipboardPixels(ClipboardFormat.DibV5, dib, ImmutableArray<string>.Empty), Ct);

        Assert.False(result.HasAlpha);
        Assert.NotNull(result.Surface);
        for (int y = 0; y < size.Height; y++)
        {
            for (int x = 0; x < size.Width; x++)
                AssertPixel(result.Surface!, expected, size, x, y);
        }
    }

    [Fact]
    public async Task DecodePng_ViaClipboardCodec_RoundTripsAndReportsAlpha()
    {
        var store = NewStore();
        var size = new SizeI(10, 6);
        byte[] pixels = SyntheticImage.Bgra8(size.Width, size.Height, seed: 5);
        byte[] png = PngBuilder.FromBgra8(pixels, size);
        var codec = new ClipboardCodec(store, TestEngines.Text);

        var result = await codec.DecodeAsync(new ClipboardPixels(ClipboardFormat.Png, png, ImmutableArray<string>.Empty), Ct);

        Assert.True(result.HasAlpha);
        AssertPixel(result.Surface!, pixels, size, 0, 0);
    }

    // No backend anywhere near these two: the codec's PNG side is the engine's own.
    [Fact]
    [Portable]
    public async Task DecodePng_WithoutAnyBackend_RoundTripsThePixels()
    {
        var size = new SizeI(300, 270);
        byte[] pixels = SyntheticImage.BgraWithAlpha(size.Width, size.Height);
        var codec = new ClipboardCodec(NewStore(), text: null);

        using var result = await codec.DecodeAsync(
            new ClipboardPixels(ClipboardFormat.Png, PngBuilder.FromBgra8(pixels, size), ImmutableArray<string>.Empty),
            Ct
        );

        Assert.True(result.HasAlpha);
        Assert.Equal(size, result.Surface!.Size);
        AssertPixel(result.Surface, pixels, size, 0, 0);
        AssertPixel(result.Surface, pixels, size, 256, 256);
        AssertPixel(result.Surface, pixels, size, 299, 269);
    }

    [Fact]
    [Portable]
    public async Task EncodePng_WithoutAnyBackend_HoldsThePixelsTheDibHolds()
    {
        var (store, revision) = TestDocs.TwoLayerRgb8(px: 64);
        var codec = new ClipboardCodec(store, text: null);

        var payload = await codec.EncodeAsync(revision, ClipboardScope.MergedInSelection, null, Ct);

        using var fromPng = await codec.DecodeAsync(
            new ClipboardPixels(ClipboardFormat.Png, payload.Png, ImmutableArray<string>.Empty),
            Ct
        );
        using var fromDib = await codec.DecodeAsync(
            new ClipboardPixels(ClipboardFormat.DibV5, payload.DibV5, ImmutableArray<string>.Empty),
            Ct
        );
        Assert.Equal(new SizeI(64, 64), fromPng.Surface!.Size);
        using var pngTile = fromPng.Surface.ReadTile(new TileIndex(0, 0));
        using var dibTile = fromDib.Surface!.ReadTile(new TileIndex(0, 0));
        Assert.True(pngTile.Pixels.IndexOfAnyExcept((byte)0) >= 0);
        Assert.True(pngTile.Pixels.SequenceEqual(dibTile.Pixels));
    }

    [Fact]
    public async Task DecodeHdropPaths_PassesPathsThroughWithoutDecoding()
    {
        var store = NewStore();
        var codec = new ClipboardCodec(store, TestEngines.Text);
        var paths = ImmutableArray.Create(@"C:\a.png", @"C:\b.jpg");

        var result = await codec.DecodeAsync(
            new ClipboardPixels(ClipboardFormat.HdropPaths, ReadOnlyMemory<byte>.Empty, paths),
            Ct
        );

        Assert.Null(result.Surface);
        Assert.False(result.HasAlpha);
        Assert.Equal(paths, result.RasterFilePaths);
    }

    // Bottom layer opaque white, top layer a uniform semi-transparent gray: "Copy" (ActiveLayerInSelection)
    // must return the top layer's own raw pixels unblended, while "Copy Merged" (MergedInSelection) must
    // show the effect of compositing over the opaque backdrop — proving the two scopes are not aliases of
    // the same code path (doc 12: "active layer within the selection (or merged composite)").
    [Fact]
    public async Task Encode_ActiveLayerScope_ReturnsTopLayerRaw_DiffersFromMerged()
    {
        var size = new SizeI(4, 4);
        var store = TileStore.CreateForTests(64L * 1024 * 1024);
        var bottom = TileSurface.CreateUniform(size, TileFormat.Bgra8, 0xFFFFFFFFul, store); // opaque white
        var top = TileSurface.CreateUniform(size, TileFormat.Bgra8, 0x80808080ul, store); // 50%-alpha gray
        var bottomLayer = new RasterLayer(TestDocs.Common(1, "Bottom"), bottom, new PointI(0, 0));
        var topLayer = new RasterLayer(TestDocs.Common(2, "Top"), top, new PointI(0, 0));
        var root = GroupLayer.NewRoot(size).WithChildren(ImmutableArray.Create<LayerNode>(bottomLayer, topLayer));
        var revision = DocumentRevision.CreateInitial(new RevisionId(0), size, 72.0, ColorDepth.Bpc8, ColorProfileId.SRgb, root);
        var codec = new ClipboardCodec(store, TestEngines.Text);

        var activePayload = await codec.EncodeAsync(revision, ClipboardScope.ActiveLayerInSelection, topLayer.Id, Ct);
        var mergedPayload = await codec.EncodeAsync(revision, ClipboardScope.MergedInSelection, null, Ct);

        var (activeSurface, _) = DibV5.Decode(activePayload.DibV5.Span, store, legacy: false);
        var (mergedSurface, _) = DibV5.Decode(mergedPayload.DibV5.Span, store, legacy: false);
        using var activeLease = activeSurface.ReadTile(new TileIndex(0, 0));
        using var mergedLease = mergedSurface.ReadTile(new TileIndex(0, 0));

        // Active layer is read raw: exactly the top layer's own uniform value, unblended.
        Assert.Equal(0x80, activeLease.Pixels[0]);
        Assert.Equal(0x80, activeLease.Pixels[1]);
        Assert.Equal(0x80, activeLease.Pixels[2]);
        Assert.Equal(0x80, activeLease.Pixels[3]);
        // Merged composites the semi-transparent top over the opaque bottom: at least one channel moves,
        // and the result is always fully opaque (compositing over an opaque backdrop cannot leave alpha < 255).
        Assert.Equal(0xFF, mergedLease.Pixels[3]);
        Assert.NotEqual(activeLease.Pixels[0], mergedLease.Pixels[0]);
    }

    [Fact]
    public async Task DecodeDibV5_RejectsOversizedDeclaredDimensions_BeforeAllocation()
    {
        var store = NewStore();
        var codec = new ClipboardCodec(store, TestEngines.Text);
        byte[] header = DibTestBuilder.BuildV5Header(50_000, 50_000, 32, 0, 0, 0, 0, 0, sizeImageField: 0); // header only; declared dims exceed DocumentLimits before any pixel bytes are needed

        await Assert.ThrowsAsync<MalformedFileException>(() =>
            codec.DecodeAsync(new ClipboardPixels(ClipboardFormat.DibV5, header, ImmutableArray<string>.Empty), Ct)
        );
        Assert.Equal(0, store.Pool.ResidentBytes); // nothing allocated before the size check
    }

    [Fact]
    public async Task DecodeDibV5_RejectsTruncatedPayload()
    {
        var store = NewStore();
        var codec = new ClipboardCodec(store, TestEngines.Text);
        byte[] header = DibTestBuilder.BuildV5Header(8, 8, 32, 0, 0, 0, 0, 0, sizeImageField: 0); // needs 8*8*4=256 pixel bytes
        byte[] truncated = DibTestBuilder.Concat(header, new byte[100]); // far short of the required 256

        await Assert.ThrowsAsync<MalformedFileException>(() =>
            codec.DecodeAsync(new ClipboardPixels(ClipboardFormat.DibV5, truncated, ImmutableArray<string>.Empty), Ct)
        );
    }

    [Fact]
    public async Task DecodeDibV5_RejectsUnsupportedBitDepth()
    {
        var store = NewStore();
        var codec = new ClipboardCodec(store, TestEngines.Text);
        byte[] header = DibTestBuilder.BuildV5Header(4, 4, 16, 0, 0, 0, 0, 0, sizeImageField: 0); // 16bpp: unsupported
        byte[] dib = DibTestBuilder.Concat(header, new byte[4 * 4 * 2]);

        await Assert.ThrowsAsync<MalformedFileException>(() =>
            codec.DecodeAsync(new ClipboardPixels(ClipboardFormat.DibV5, dib, ImmutableArray<string>.Empty), Ct)
        );
    }

    [Fact]
    public async Task DecodeDibV5_RejectsOverlappingChannelMasks()
    {
        var store = NewStore();
        var codec = new ClipboardCodec(store, TestEngines.Text);
        // Alpha mask identical to the red mask: a malicious/corrupt bitfield spec, not a truncation issue.
        byte[] header = DibTestBuilder.BuildV5Header(
            4,
            4,
            32,
            3,
            redMask: 0xFF000000,
            greenMask: 0x00FF0000,
            blueMask: 0x0000FF00,
            alphaMask: 0xFF000000,
            sizeImageField: 0
        );
        byte[] dib = DibTestBuilder.Concat(header, new byte[4 * 4 * 4]);

        await Assert.ThrowsAsync<MalformedFileException>(() =>
            codec.DecodeAsync(new ClipboardPixels(ClipboardFormat.DibV5, dib, ImmutableArray<string>.Empty), Ct)
        );
    }

    [Fact]
    public async Task DecodeDibV5_IgnoresLyingSizeImageField()
    {
        var store = NewStore();
        var codec = new ClipboardCodec(store, TestEngines.Text);
        var size = new SizeI(4, 4);
        byte[] pixels = SyntheticImage.Bgra8(size.Width, size.Height, seed: 41);
        byte[] pixelBytes = DibTestBuilder.PackPixels32(pixels, size, bottomUp: true);
        byte[] header = DibTestBuilder.BuildV5Header(size.Width, size.Height, 32, 0, 0, 0, 0, 0, sizeImageField: 0xDEADBEEF); // wildly wrong declared size; the real payload is still exactly 4*4*4=64 bytes
        byte[] dib = DibTestBuilder.Concat(header, pixelBytes);

        var result = await codec.DecodeAsync(new ClipboardPixels(ClipboardFormat.DibV5, dib, ImmutableArray<string>.Empty), Ct);

        AssertPixel(result.Surface!, pixels, size, 0, 0);
        AssertPixel(result.Surface!, pixels, size, size.Width - 1, size.Height - 1);
    }

    // ── Selection shape and layer identity (doc 12 FR-INT-02) ────────────────────────────────────

    private static ulong Pack(byte b, byte g, byte r, byte a) => b | ((ulong)g << 8) | ((ulong)r << 16) | ((ulong)a << 24);

    // Two opaque uniform layers — red below, green on top — under a staircase selection (x <= y) with one
    // half-covered pixel at (1,0). The staircase's tight bounds are the whole 8x8 canvas, so (7,0) lies
    // inside the bounding box with zero coverage: a bounding-box crop carries content there, a
    // coverage-weighted copy carries nothing.
    private static (TileStore Store, DocumentRevision Revision) StaircaseSelectionDoc(bool selected)
    {
        const int T = TileFormat.TileSize;
        var size = new SizeI(8, 8);
        var store = TileStore.CreateForTests(64L * 1024 * 1024);
        var red = TileSurface.CreateUniform(size, TileFormat.Bgra8, Pack(0, 0, 255, 255), store);
        var green = TileSurface.CreateUniform(size, TileFormat.Bgra8, Pack(0, 255, 0, 255), store);
        var root = GroupLayer
            .NewRoot(size)
            .WithChildren(
                ImmutableArray.Create<LayerNode>(
                    new RasterLayer(TestDocs.Common(1, "Bottom"), red, new PointI(0, 0)),
                    new RasterLayer(TestDocs.Common(2, "Top"), green, new PointI(0, 0))
                )
            );

        var selection = DocumentSelection.Empty;
        if (selected)
        {
            var maskBase = TileSurface.CreateUniform(size, TileFormat.Alpha8, 0ul, store);
            using var writer = new SurfaceWriter(maskBase, store);
            var span = writer.GetTileSpan(new TileIndex(0, 0));
            span.Clear();
            for (int y = 0; y < size.Height; y++)
            for (int x = 0; x <= y; x++)
                span[y * T + x] = 255;
            span[1] = 128; // (1,0): half covered, off the staircase
            var mask = MaskSurface.FromSurface(writer.Complete(out var delta));
            delta.Dispose();
            selection = new DocumentSelection(SelectionState.FromMask(mask, 1), null, null);
        }

        var revision = new DocumentRevision(
            new RevisionId(0),
            size,
            72.0,
            ColorDepth.Bpc8,
            DocumentColorType.Rgb,
            ColorProfileId.SRgb,
            root,
            ImmutableArray<AlphaChannel>.Empty,
            ImmutableArray<Guide>.Empty,
            DocumentMetadata.Empty,
            selection,
            null,
            0
        );
        return (store, revision);
    }

    private static TileSurface DecodeDibV5(ClipboardPayload payload, TileStore store)
    {
        var (surface, _) = DibV5.Decode(payload.DibV5.Span, store, legacy: false);
        return surface;
    }

    private static (int B, int G, int R, int A) At(TileSurface surface, int x, int y)
    {
        using var lease = surface.ReadTile(new TileIndex(0, 0));
        int i = (y * TileFormat.TileSize + x) * 4;
        var p = lease.Pixels;
        return (p[i], p[i + 1], p[i + 2], p[i + 3]);
    }

    [Fact]
    public async Task Encode_ActiveLayer_TakesTheNamedLayerWeightedByCoverage()
    {
        var (store, revision) = StaircaseSelectionDoc(selected: true);
        var codec = new ClipboardCodec(store, TestEngines.Text);

        var payload = await codec.EncodeAsync(revision, ClipboardScope.ActiveLayerInSelection, new LayerId(1), Ct);

        var decoded = DecodeDibV5(payload, store);
        Assert.Equal((0, 0, 255, 255), At(decoded, 0, 0)); // fully covered: the named layer's own red
        Assert.Equal((0, 0, 255, 128), At(decoded, 1, 0)); // half covered: red at half alpha
        Assert.Equal((0, 0, 0, 0), At(decoded, 7, 0)); // inside the bounding box, outside the shape
        Assert.Equal((0, 0, 255, 255), At(decoded, 7, 7));
    }

    [Fact]
    public async Task Encode_Merged_CarriesTheSelectionShape()
    {
        var (store, revision) = StaircaseSelectionDoc(selected: true);
        var codec = new ClipboardCodec(store, TestEngines.Text);

        var payload = await codec.EncodeAsync(revision, ClipboardScope.MergedInSelection, null, Ct);

        var decoded = DecodeDibV5(payload, store);
        Assert.Equal((0, 255, 0, 255), At(decoded, 0, 0)); // the opaque top composited over the bottom
        Assert.Equal((0, 255, 0, 128), At(decoded, 1, 0));
        Assert.Equal((0, 0, 0, 0), At(decoded, 7, 0));
    }

    [Fact]
    public async Task Encode_ActiveLayer_WithNoSelection_StillTakesTheNamedLayer()
    {
        var (store, revision) = StaircaseSelectionDoc(selected: false);
        var codec = new ClipboardCodec(store, TestEngines.Text);

        var payload = await codec.EncodeAsync(revision, ClipboardScope.ActiveLayerInSelection, new LayerId(1), Ct);

        var decoded = DecodeDibV5(payload, store);
        Assert.Equal((0, 0, 255, 255), At(decoded, 0, 0)); // red: layer 1, not the topmost green
        Assert.Equal((0, 0, 255, 255), At(decoded, 7, 0)); // no selection: the whole layer, uncropped
    }

    [Fact]
    public async Task Encode_ActiveLayer_RefusesAnUnnamedOrNonRasterLayer()
    {
        var (store, revision) = StaircaseSelectionDoc(selected: true);
        var codec = new ClipboardCodec(store, TestEngines.Text);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            codec.EncodeAsync(revision, ClipboardScope.ActiveLayerInSelection, null, Ct)
        );
        var missing = await Assert.ThrowsAsync<InvalidLayerOperationException>(() =>
            codec.EncodeAsync(revision, ClipboardScope.ActiveLayerInSelection, new LayerId(99), Ct)
        );
        Assert.Equal(LayerOperationError.RasterizeUnsupported, missing.Reason);
        var group = await Assert.ThrowsAsync<InvalidLayerOperationException>(() =>
            codec.EncodeAsync(revision, ClipboardScope.ActiveLayerInSelection, revision.Root.Id, Ct)
        );
        Assert.Equal(LayerOperationError.RasterizeUnsupported, group.Reason);
    }

    /// <summary>
    /// Every channel of every pixel is a distinct mid-tone, so none can be mistaken for a mask DWORD's own
    /// bytes (0x00 and 0xFF) and a three-pixel slide moves every one of them off its expected value.
    /// </summary>
    private static byte[] ShiftProofPixels(SizeI size, byte alpha)
    {
        var pixels = new byte[size.Width * size.Height * 4];
        for (int i = 0; i < size.Width * size.Height; i++)
        {
            pixels[i * 4] = (byte)(11 + (i * 5));
            pixels[(i * 4) + 1] = (byte)(101 + (i * 5));
            pixels[(i * 4) + 2] = (byte)(201 + (i * 3));
            pixels[(i * 4) + 3] = alpha;
        }
        return pixels;
    }

    private static void AssertPixel(TileSurface surface, byte[] pixels, SizeI size, int x, int y)
    {
        int tx = x / TileFormat.TileSize,
            ty = y / TileFormat.TileSize;
        int ix = x % TileFormat.TileSize,
            iy = y % TileFormat.TileSize;
        using var lease = surface.ReadTile(new TileIndex(tx, ty));
        int tileOffset = (iy * TileFormat.TileSize + ix) * 4;
        int srcOffset = (y * size.Width + x) * 4;
        for (int c = 0; c < 4; c++)
            Assert.Equal(pixels[srcOffset + c], lease.Pixels[tileOffset + c]);
    }
}

// Independent, hand-rolled BITMAPV5HEADER byte-buffer builder for exercising DibV5.Decode's hardening —
// kept separate from DibV5's own (private) header writer so a bug in the production encoder can never mask
// a decoder bug (mirrors PngBuilder/BmpBuilder's relationship to WicDecoder above).
internal static class DibTestBuilder
{
    public const int V5HeaderSize = 124;

    public static byte[] BuildV5Header(
        int width,
        int height,
        ushort bitCount,
        uint compression,
        uint redMask,
        uint greenMask,
        uint blueMask,
        uint alphaMask,
        uint sizeImageField
    )
    {
        var buf = new byte[V5HeaderSize];
        WriteU32(buf, 0, V5HeaderSize);
        WriteI32(buf, 4, width);
        WriteI32(buf, 8, height);
        WriteU16(buf, 12, 1);
        WriteU16(buf, 14, bitCount);
        WriteU32(buf, 16, compression);
        WriteU32(buf, 20, sizeImageField);
        WriteU32(buf, 40, redMask);
        WriteU32(buf, 44, greenMask);
        WriteU32(buf, 48, blueMask);
        WriteU32(buf, 52, alphaMask);
        WriteU32(buf, 56, 0x73524742); // LCS_sRGB
        return buf;
    }

    // Restamps bV5CSType (offset 56), bV5ProfileData (112) and bV5ProfileSize (116) for an embedded ICC
    // profile. bV5ProfileData is an offset from the START of the header, and for an embedded profile it
    // points PAST the pixel array — which is exactly what makes such a payload longer than header plus
    // pixels without a single byte of it being a colour table.
    public static byte[] WithEmbeddedProfile(byte[] v5Header, uint profileOffset, uint profileSize)
    {
        var buf = (byte[])v5Header.Clone();
        WriteU32(buf, 56, 0x4D424544); // LCS_PROFILE_EMBEDDED ('MBED')
        WriteU32(buf, 112, profileOffset);
        WriteU32(buf, 116, profileSize);
        return buf;
    }

    // A profile body of the given size, opening with the four-byte big-endian length an ICC header
    // starts with. Only its LENGTH is load-bearing here — the decoder never reads a byte of it — so the
    // filler is simply distinct from the fixture's own mid-tone pixels.
    public static byte[] EmbeddedProfile(int size)
    {
        var buf = new byte[size];
        buf[0] = (byte)(size >> 24);
        buf[1] = (byte)(size >> 16);
        buf[2] = (byte)(size >> 8);
        buf[3] = (byte)size;
        for (int i = 4; i < size; i++)
            buf[i] = (byte)(0xA0 + (i % 16));
        return buf;
    }

    // The three-DWORD BI_BITFIELDS color table a packed DIB carries between its header and its pixels.
    public static byte[] BitfieldsMaskBlock(uint redMask, uint greenMask, uint blueMask)
    {
        var buf = new byte[12];
        WriteU32(buf, 0, redMask);
        WriteU32(buf, 4, greenMask);
        WriteU32(buf, 8, blueMask);
        return buf;
    }

    public static byte[] Concat(byte[] a, byte[] b)
    {
        var result = new byte[a.Length + b.Length];
        Array.Copy(a, result, a.Length);
        Array.Copy(b, 0, result, a.Length, b.Length);
        return result;
    }

    // Packs top-down BGRA8 source pixels into a 32bpp DIB pixel array, either bottom-up (row order
    // reversed, positive height files) or left top-down (negative height files).
    public static byte[] PackPixels32(byte[] topDownBgra8, SizeI size, bool bottomUp)
    {
        int stride = size.Width * 4;
        var buf = new byte[stride * size.Height];
        for (int y = 0; y < size.Height; y++)
        {
            int srcRow = y * stride;
            int destY = bottomUp ? size.Height - 1 - y : y;
            Array.Copy(topDownBgra8, srcRow, buf, destY * stride, stride);
        }
        return buf;
    }

    private static void WriteU32(byte[] d, int off, uint v)
    {
        d[off] = (byte)v;
        d[off + 1] = (byte)(v >> 8);
        d[off + 2] = (byte)(v >> 16);
        d[off + 3] = (byte)(v >> 24);
    }

    private static void WriteI32(byte[] d, int off, int v) => WriteU32(d, off, unchecked((uint)v));

    private static void WriteU16(byte[] d, int off, ushort v)
    {
        d[off] = (byte)v;
        d[off + 1] = (byte)(v >> 8);
    }
}
