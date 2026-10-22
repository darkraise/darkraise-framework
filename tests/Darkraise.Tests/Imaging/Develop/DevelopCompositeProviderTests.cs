using Darkraise.Imaging.Color;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class DevelopCompositeProviderTests
{
    private static byte[] NewTile() => new byte[TileFormat.TileSize * TileFormat.TileSize * 4];

    [Fact]
    public void DefaultParameters_CompositeTheSourceUnchanged()
    {
        using var h = DevelopTestHarness.WithSolidSource(512, 512, 0x40, 0x80, 0xC0);
        var rev = h.RevisionWithDevelop(DevelopParameters.Defaults);
        var dst = NewTile();

        Assert.True(h.Provider.RenderBaseTile(rev, new TileIndex(0, 0), dst));
        Assert.Equal(0x40, dst[0]);
        Assert.Equal(0x80, dst[1]);
        Assert.Equal(0xC0, dst[2]);
        // The LAST pixel too, and deliberately: the level-0 oracle in the harness runs the same
        // stride/slice loop the provider does, so a bug in that loop shape -- only row 0 written, a
        // wrong stride -- would appear on both sides of that comparison and go unseen. Nothing else
        // here asserts past dst[2].
        Assert.Equal(0x40, dst[^4]);
        Assert.Equal(0x80, dst[^3]);
        Assert.Equal(0xC0, dst[^2]);
        Assert.Equal(0xFF, dst[^1]);
    }

    [Fact]
    public void RaisedExposure_BrightensTheComposite()
    {
        using var h = DevelopTestHarness.WithSolidSource(512, 512, 0x40, 0x40, 0x40);
        var rev = h.RevisionWithDevelop(DevelopParameters.Defaults with { Tone = new ToneSettings { ExposureEv = 1 } });
        var dst = NewTile();
        h.Provider.RenderBaseTile(rev, new TileIndex(0, 0), dst);
        Assert.True(dst[0] > 0x40, $"exposure did not brighten: {dst[0]}");
    }

    [Fact]
    public void TheProviderAnswersPyramidLevelsDirectly()
    {
        using var h = DevelopTestHarness.WithSolidSource(512, 512, 0x40, 0x80, 0xC0);
        var rev = h.RevisionWithDevelop(DevelopParameters.Defaults);
        var dst = NewTile();
        Assert.True(h.Provider.TryRenderLevelTile(rev, 1, new TileIndex(0, 0), dst));
        // Not just the return value: a provider that answered true and wrote nothing would leave the
        // caller's tile transparent, which the boolean alone cannot tell from a real level render.
        Assert.Equal(0x40, dst[0]);
        Assert.Equal(0x80, dst[1]);
        Assert.Equal(0xC0, dst[2]);
    }

    [Fact]
    public void ParametersComeFromTheRevision_NotFromLaterState()
    {
        // The torn-frame guard (spec §3.6). Composite an OLD revision after a NEWER one exists; the
        // old revision's pixels must reflect the old parameters. The newer revision is rendered rather
        // than merely built, because the failure this guards against is a provider that carries the
        // last render's parameters (or its compiled plan) in a field: without a newer FRAME there is
        // nothing for such a field to hold, and the assertion would pass by construction.
        using var h = DevelopTestHarness.WithSolidSource(512, 512, 0x40, 0x40, 0x40);
        var oldRev = h.RevisionWithDevelop(DevelopParameters.Defaults);
        var newRev = h.RevisionWithDevelop(DevelopParameters.Defaults with { Tone = new ToneSettings { ExposureEv = 3 } });

        var dst = NewTile();
        h.Provider.RenderBaseTile(newRev, new TileIndex(0, 0), dst);
        Assert.True(dst[0] > 0x40, $"the newer frame did not brighten: {dst[0]}");

        h.Provider.RenderBaseTile(oldRev, new TileIndex(0, 0), dst);
        Assert.Equal(0x40, dst[0]);
    }

    [Fact]
    public async Task ANonRasterBottomLayer_IsRefusedWithATypedError()
    {
        // Spec section 3.7: refuse rather than guess or silently rasterise.
        using var h = DevelopTestHarness.DocumentWithTextLayerAtTheBottom(512, 512);
        var ex = await Assert.ThrowsAsync<DevelopSourceUnavailableException>(() =>
            h.Document.BeginDevelopAsync(TestContext.Current.CancellationToken)
        );
        Assert.Contains("raster", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task BeginDevelop_CompositesThroughTheDevelopPipelineForTheSessionOnly()
    {
        using var h = DevelopTestHarness.SingleLayerDocument(512, 512);
        var session = await h.Document.BeginDevelopAsync(TestContext.Current.CancellationToken);

        Assert.IsType<DevelopCompositeProvider>(h.Document.Compositor.Provider);
        var state = h.Document.CurrentRevision.Develop;
        Assert.NotNull(state);
        Assert.Equal(h.BaseLayerId, state.BaseLayerId);
        Assert.Same(h.BaseSurface, Assert.IsType<EmbeddedSource>(state.Source).Pixels);

        await session.CancelAsync();
        Assert.IsType<LayerTreeCompositeProvider>(h.Document.Compositor.Provider);
    }

    [Fact]
    public void LevelZeroPreview_AgreesWithTheExactChain()
    {
        // The pyramid makes level k an approximation on purpose (spec section 3.5), but level 0 must be
        // the exact chain, or preview and commit disagree where the user is looking most closely.
        //
        // The fixture is a mid-tone checker rather than the solid source the other cases use: a solid
        // source survives downsampling unchanged, so against it a provider that answered level 0 off a
        // DERIVED level would still produce identical bytes and this guard could not fail. Two greys
        // either side of mid-tone also both move under a contrast curve, unlike pure black and white,
        // which the curve fixes in place.
        using var h = DevelopTestHarness.WithCheckerSource(512, 512, 0x40, 0xC0);
        var p = DevelopParameters.Defaults with { Tone = new ToneSettings { Contrast = 40 } };
        var rev = h.RevisionWithDevelop(p);

        var viaProvider = NewTile();
        h.Provider.RenderBaseTile(rev, new TileIndex(0, 0), viaProvider);
        var viaPlan = h.RenderSourceTileThroughPlan(p, new TileIndex(0, 0));

        Assert.Equal(viaPlan, viaProvider);
    }

    [Fact]
    public void PlansAreCachedOnStructuralEquality()
    {
        using var h = DevelopTestHarness.WithSolidSource(512, 512, 0x40, 0x40, 0x40);
        var a = h.RevisionWithDevelop(DevelopParameters.Defaults with { Tone = new ToneSettings { ExposureEv = 1 } });
        var b = h.RevisionWithDevelop(DevelopParameters.Defaults with { Tone = new ToneSettings { ExposureEv = 1 } });
        var dst = NewTile();

        h.Provider.RenderBaseTile(a, new TileIndex(0, 0), dst);
        int compiles = h.Provider.CompileCount;
        Assert.True(compiles > 0, "the first frame compiled no plan at all");
        h.Provider.RenderBaseTile(b, new TileIndex(0, 0), dst);
        Assert.Equal(compiles, h.Provider.CompileCount);
    }

    [Fact]
    public void ARevisionPinsItsDevelopSource_WhenNoLayerHoldsItAnyMore()
    {
        // A develop commit replaces the base layer's pixels, so from that revision on the pristine
        // source is not any layer's surface. The revision's own pin on the develop source is what keeps
        // the pyramid from reading tiles the pool has already recycled. A uniform source would prove
        // nothing here -- it owns no tile buffers at all -- so the fixture is the checker.
        using var h = DevelopTestHarness.WithCheckerSource(512, 512);
        long resident = h.ResidentBytes;
        Assert.True(resident > 0, "the checker source materialised no tiles to pin");

        var afterCommit = h.RevisionWithDevelopButNoSourceLayer(DevelopParameters.Defaults);
        h.ReleaseBaseRevision(); // the only layer tree holding the source is gone
        Assert.Equal(resident, h.ResidentBytes);

        afterCommit.Release();
        Assert.True(h.ResidentBytes < resident, "the develop source was pinned but never released");
    }

    [Fact]
    public async Task BeginDevelop_OnAClosedDocument_FailsLikeEveryOtherWrite()
    {
        // BeginDevelopAsync publishes, so it must take the write gate every other writer takes --
        // which is also what makes it fail loudly here instead of seeding into a torn-down revision
        // chain and installing a provider onto an already-disposed compositor.
        using var h = DevelopTestHarness.SingleLayerDocument(512, 512);
        await h.CloseDocumentAsync();
        await Assert.ThrowsAsync<ObjectDisposedException>(() =>
            h.Document.BeginDevelopAsync(TestContext.Current.CancellationToken)
        );
    }

    // ---- v0.24 task 8 step 5: a profile identity this machine cannot resolve ---------------------

    /// <summary>Installs nothing, and remembers every identity it was asked about. A preset carrying a
    /// profile id from another machine is exactly this: a hash the store has no file for.</summary>
    private sealed class NothingInstalledResolver : Darkraise.Imaging.Formats.Dcp.ICameraProfileResolver
    {
        public List<string> Asked { get; } = [];

        public Darkraise.Imaging.Formats.Dcp.CameraProfileSelection? Resolve(
            string contentSha256,
            long? byteLength,
            string? make,
            string? model
        )
        {
            Asked.Add(contentSha256);
            return null;
        }
    }

    // A develop preset can carry a camera-profile id that is not installed here, which is an identity
    // no document-open computation has seen. The render must degrade to the camera's own embedded
    // matrix rather than fault, and this asserts it produces the SAME PIXELS as selecting no profile
    // at all -- "it did not throw" alone would also be satisfied by a render that quietly dropped the
    // camera colour entirely, which the third comparison here rules out.
    [Fact]
    public void AnUnresolvableProfileIdentity_RendersAsTheEmbeddedMatrix()
    {
        using var h = DevelopTestHarness.WithSolidSource(512, 512, 0x40, 0x80, 0xC0);
        var resolver = new NothingInstalledResolver();
        using var withCamera = h.ProviderWithCamera(RawColorMathTests.SonyCamera());
        using var withoutCamera = h.ProviderWithCamera(null);
        var noProfile = h.RevisionWithDevelop(DevelopParameters.Defaults, resolver);
        var absentProfile = h.RevisionWithDevelop(
            DevelopParameters.Defaults with
            {
                CameraProfileId = "absent-hash",
                CameraProfileBytes = 4242,
            },
            resolver
        );

        var viaEmbedded = NewTile();
        Assert.True(withCamera.RenderBaseTile(noProfile, new TileIndex(0, 0), viaEmbedded));
        var viaAbsent = NewTile();
        Assert.True(withCamera.RenderBaseTile(absentProfile, new TileIndex(0, 0), viaAbsent));
        var viaNoCamera = NewTile();
        Assert.True(withoutCamera.RenderBaseTile(noProfile, new TileIndex(0, 0), viaNoCamera));

        Assert.Equal(viaEmbedded, viaAbsent);
        Assert.Equal("absent-hash", Assert.Single(resolver.Asked));
        // Without this the equality above would also hold on a provider that rendered no camera colour
        // at all, and the test would prove nothing about the fallback it names.
        Assert.NotEqual(viaNoCamera, viaEmbedded);
    }

    // The provider memoises the resolution for ONE identity at a time, so an unresolvable id selected
    // by a preset does not pin the whole session: reselecting the document's own id re-resolves it.
    // The known gap (docs/v0.22-deferred-findings.md finding 8) is narrower than "poisoned for the
    // session" -- a failure is remembered only while that same identity stays selected.
    [Fact]
    public void AnUnresolvableProfileIdentity_DoesNotPinTheProvidersMemoForOtherIdentities()
    {
        using var h = DevelopTestHarness.WithSolidSource(512, 512, 0x40, 0x80, 0xC0);
        var resolver = new NothingInstalledResolver();
        using var provider = h.ProviderWithCamera(RawColorMathTests.SonyCamera());
        var dst = NewTile();

        void Render(string id, double exposureEv) =>
            provider.RenderBaseTile(
                h.RevisionWithDevelop(
                    DevelopParameters.Defaults with
                    {
                        CameraProfileId = id,
                        CameraProfileBytes = 4242,
                        Tone = new ToneSettings { ExposureEv = exposureEv },
                    },
                    resolver
                ),
                new TileIndex(0, 0),
                dst
            );

        Render("preset-hash", 0);
        Assert.Equal(["preset-hash"], resolver.Asked);

        // A second frame on the same identity, at a parameter position the plan cache has not seen:
        // the memo, not the plan cache, is what must keep this from re-resolving.
        Render("preset-hash", 1);
        Assert.Equal(["preset-hash"], resolver.Asked);

        Render("document-hash", 1);
        Assert.Equal(["preset-hash", "document-hash"], resolver.Asked);

        Render("preset-hash", 2);
        Assert.Equal(["preset-hash", "document-hash", "preset-hash"], resolver.Asked);
    }

    // Holds the document write gate for as long as the test wants: ExecuteAsync keeps the gate from
    // before it enqueues the job until after Apply returns, so blocking inside Apply blocks the gate.
    private sealed class GateHoldingCommand(SemaphoreSlim release) : DocumentCommand
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override string DisplayName => "Hold The Gate";

        protected internal override DocumentRevision Apply(CommandContext ctx)
        {
            Entered.TrySetResult();
            release.Wait();
            return ctx.Revision; // a documented no-op: nothing is published
        }
    }

    [Fact]
    public async Task BeginDevelopAsync_WaitingOnTheWriteGate_NeitherBlocksNorIgnoresCancellation()
    {
        // Entering Develop runs on the UI thread behind a menu command, and the write gate is held for
        // a whole command's worker execution. Acquiring it synchronously would freeze the shell for
        // that long, so the acquisition must be awaited and must honour the caller's token.
        var ct = TestContext.Current.CancellationToken;
        using var h = DevelopTestHarness.SingleLayerDocument(512, 512);
        using var release = new SemaphoreSlim(0);
        var blocker = new GateHoldingCommand(release);
        var running = h.Document.ExecuteAsync(blocker, ct: ct);
        try
        {
            await blocker.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30), ct); // gate now held

            using var cts = new CancellationTokenSource();
            var develop = h.Document.BeginDevelopAsync(cts.Token);
            Assert.False(develop.IsCompleted, "the acquisition completed while the gate was held");

            await cts.CancelAsync();
            // Bounded, so an implementation that ignored the token fails with a TimeoutException here
            // rather than hanging the run.
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => develop.WaitAsync(TimeSpan.FromSeconds(10), ct));
        }
        finally
        {
            // In a finally, and this matters: a failed assertion above would otherwise leave the
            // command holding the gate forever, and the harness's own close would then hang the whole
            // run instead of reporting the failure.
            release.Release();
            await running.WaitAsync(TimeSpan.FromSeconds(30), ct);
        }
    }

    [Fact]
    public async Task ReEnteringDevelop_WithADifferentSource_RebuildsTheProvider()
    {
        // The provider owns a pyramid over one surface. Reusing the first entry's provider for a
        // second entry whose develop source is a different surface composites the wrong pixels with
        // no diagnostic whatsoever.
        using var h = DevelopTestHarness.SingleLayerDocument(512, 512);
        var first = await h.Document.BeginDevelopAsync(TestContext.Current.CancellationToken);
        await first.CancelAsync();

        h.PublishDevelopSource(0x10, 0x20, 0x30); // the base layer is 0x40 grey
        var second = await h.Document.BeginDevelopAsync(TestContext.Current.CancellationToken);
        var dst = NewTile();
        Assert.True(h.Document.Compositor.Provider.RenderBaseTile(h.Document.CurrentRevision, new TileIndex(0, 0), dst));
        Assert.Equal(0x10, dst[0]);
        Assert.Equal(0x20, dst[1]);
        Assert.Equal(0x30, dst[2]);
        await second.CancelAsync();
    }

    [Fact]
    public async Task ClosingTheDocument_FreesTheDevelopSourcePyramid()
    {
        using var h = DevelopTestHarness.SingleLayerDocument(512, 512);
        var session = await h.Document.BeginDevelopAsync(TestContext.Current.CancellationToken);
        // A level-1 composite is what makes the develop pyramid cache a tile of its own; level 0 reads
        // the source surface directly and caches nothing.
        h.Document.Compositor.CompositeTile(
                h.Document.CurrentRevision,
                h.Document.Compositor.TakeStamp(),
                1,
                new TileIndex(0, 0),
                TestContext.Current.CancellationToken
            )
            .Dispose();
        Assert.True(h.ResidentBytes > 0, "the level-1 composite cached no tiles at all");

        await session.CancelAsync();
        await h.CloseDocumentAsync();
        Assert.Equal(0, h.ResidentBytes);
    }

    [Fact]
    public void AParameterChange_DoesNotRebuildTheSourcePyramid()
    {
        // Ruling 11. The property Task 6 could only approximate: a real parameter publish, reaching the
        // real render path, must leave the source levels alone. A slider drag does this every frame.
        using var h = DevelopTestHarness.WithSolidSource(512, 512, 0x40, 0x40, 0x40);
        var dst = NewTile();

        var first = h.RevisionWithDevelop(DevelopParameters.Defaults);
        h.Provider.TryRenderLevelTile(first, 1, new TileIndex(0, 0), dst);
        int buildsAfterFirstFrame = h.SourcePyramidBuildCount;
        Assert.True(buildsAfterFirstFrame > 0, "the first frame built no source levels at all");

        // Five more frames, each with different parameters, exactly as a drag would produce.
        for (int i = 1; i <= 5; i++)
        {
            var next = h.RevisionWithDevelop(
                DevelopParameters.Defaults with
                {
                    Tone = new ToneSettings { ExposureEv = i * 0.25 },
                }
            );
            h.Provider.TryRenderLevelTile(next, 1, new TileIndex(0, 0), dst);
        }

        Assert.Equal(buildsAfterFirstFrame, h.SourcePyramidBuildCount);
    }

    private static DevelopParameters WithSection(DevelopParameters p, DevelopSections section) =>
        section switch
        {
            DevelopSections.WhiteBalance => p with
            {
                WhiteBalance = new WhiteBalanceSettings { Mode = WhiteBalanceMode.Custom, TemperatureK = 3000 },
            },
            DevelopSections.Tone => p with { Tone = new ToneSettings { ExposureEv = 2 } },
            DevelopSections.Presence => p with { Presence = new PresenceSettings { Saturation = -100 } },
            DevelopSections.ToneCurve => p with
            {
                ToneCurve = new ToneCurveSettings { Lights = 80, Darks = -80 },
            },
            DevelopSections.Hsl => p with
            {
                Hsl = new HslSettings
                {
                    Red = new HslBand { Saturation = -100 },
                    Orange = new HslBand { Saturation = -100 },
                    Yellow = new HslBand { Saturation = -100 },
                },
            },
            DevelopSections.Detail => p with
            {
                Detail = new DetailSettings { Sharpening = new SharpeningSettings { Amount = 50 } },
            },
            DevelopSections.Effects => p with
            {
                Effects = new EffectsSettings { Vignette = new VignetteSettings { Amount = -80 } },
            },
            _ => throw new ArgumentOutOfRangeException(nameof(section)),
        };

    /// <summary>One section other than the one under test stays on, so the passthrough branch is never taken.</summary>
    private static DevelopParameters Companion(DevelopSections section) =>
        WithSection(
            DevelopParameters.Defaults,
            section == DevelopSections.Tone ? DevelopSections.Presence : DevelopSections.Tone
        );

    public static TheoryData<DevelopSections> RenderedSections =>
        [
            DevelopSections.WhiteBalance,
            DevelopSections.Tone,
            DevelopSections.Presence,
            DevelopSections.ToneCurve,
            DevelopSections.Hsl,
            DevelopSections.Effects,
        ];

    public static TheoryData<DevelopSections> PerPixelSections =>
        [
            DevelopSections.WhiteBalance,
            DevelopSections.Tone,
            DevelopSections.Presence,
            DevelopSections.ToneCurve,
            DevelopSections.Hsl,
        ];

    public static TheoryData<DevelopSections> AllSections =>
        [
            DevelopSections.WhiteBalance,
            DevelopSections.Tone,
            DevelopSections.Presence,
            DevelopSections.ToneCurve,
            DevelopSections.Hsl,
            DevelopSections.Detail,
            DevelopSections.Effects,
        ];

    /// <summary>The oracle is the same companion without the switched-off section, so a provider that compiled
    /// the section in would change the tile. The control render proves the section does change this source,
    /// so the equality cannot hold by the section being invisible here.</summary>
    [Theory]
    [MemberData(nameof(RenderedSections))]
    public void ASwitchedOffSection_IsLeftOutOfTheComposite(DevelopSections section)
    {
        using var h = DevelopTestHarness.WithSolidSource(512, 512, 0x40, 0x80, 0xC0);
        var companion = Companion(section);
        var onParameters = WithSection(companion, section);
        var tile = new TileIndex(0, 0);

        var control = NewTile();
        h.Provider.RenderBaseTile(h.RevisionWithDevelop(onParameters), tile, control);
        Assert.NotEqual(h.RenderSourceTileThroughPlan(companion, tile), control);

        var dst = NewTile();
        h.Provider.RenderBaseTile(h.RevisionWithDevelop(onParameters with { DisabledSections = section }), tile, dst);

        Assert.Equal(h.RenderSourceTileThroughPlan(companion, tile), dst);
    }

    /// <summary>A section switched off with nothing else changed is a passthrough: the identity fast path
    /// agrees with <see cref="DevelopParameters.IsIdentity"/>.</summary>
    [Theory]
    [MemberData(nameof(AllSections))]
    public void ASwitchedOffSection_AloneCompilesAPassthrough(DevelopSections section)
    {
        var on = WithSection(DevelopParameters.Defaults, section);
        var off = on with { DisabledSections = section };

        Assert.False(CompiledDevelopPlan.Compile(on, PixelDepth.Unorm8, Matrix3.SRgbToXyz).IsPassthrough);
        var plan = CompiledDevelopPlan.Compile(off, PixelDepth.Unorm8, Matrix3.SRgbToXyz);
        Assert.True(off.IsIdentity);
        Assert.True(plan.IsPassthrough);
        Assert.False(plan.HasSpatial);
    }

    /// <summary>The commit bake and the thumbnails compile without the provider, so the strip must hold at
    /// <see cref="CompiledDevelopPlan.Compile"/> itself.</summary>
    [Theory]
    [MemberData(nameof(PerPixelSections))]
    public void ACompiledPlan_LeavesASwitchedOffSectionOut(DevelopSections section)
    {
        using var h = DevelopTestHarness.WithSolidSource(512, 512, 0x40, 0x80, 0xC0);
        var companion = Companion(section);
        var tile = new TileIndex(0, 0);

        var on = WithSection(companion, section);
        var off = on with { DisabledSections = section };

        Assert.NotEqual(h.RenderSourceTileThroughPlan(companion, tile), h.RenderSourceTileThroughPlan(on, tile));
        Assert.Equal(h.RenderSourceTileThroughPlan(companion, tile), h.RenderSourceTileThroughPlan(off, tile));
    }

    /// <summary>The vignette needs a placement, which the row-only oracle does not supply, so Effects is
    /// asserted by the compiled plan's shape; the control proves the same parameters do compile one.</summary>
    [Fact]
    public void ASwitchedOffEffectsSection_CompilesNoVignette()
    {
        var vignetted = WithSection(Companion(DevelopSections.Effects), DevelopSections.Effects);

        var on = CompiledDevelopPlan.Compile(vignetted, PixelDepth.Unorm8, Matrix3.SRgbToXyz);
        var off = CompiledDevelopPlan.Compile(
            vignetted with
            {
                DisabledSections = DevelopSections.Effects,
            },
            PixelDepth.Unorm8,
            Matrix3.SRgbToXyz
        );

        Assert.True(on.HasVignette);
        Assert.False(off.HasVignette);
    }

    [Fact]
    public void ADocumentThatSwitchesNothingOff_CompilesTheRecordItWasGiven()
    {
        var p = DevelopParameters.Defaults;
        foreach (
            var section in new[]
            {
                DevelopSections.WhiteBalance,
                DevelopSections.Tone,
                DevelopSections.Presence,
                DevelopSections.ToneCurve,
                DevelopSections.Hsl,
                DevelopSections.Detail,
                DevelopSections.Effects,
            }
        )
            p = WithSection(p, section);

        var plan = CompiledDevelopPlan.Compile(p, PixelDepth.Unorm8, Matrix3.SRgbToXyz);

        Assert.Same(p, plan.Parameters);
    }

    [Fact]
    public void SwitchingASectionBackOn_RendersItAgain()
    {
        using var h = DevelopTestHarness.WithSolidSource(512, 512, 0x40, 0x40, 0x40);
        var on = DevelopParameters.Defaults with { Tone = new ToneSettings { ExposureEv = 2 } };
        var dst = NewTile();

        h.Provider.RenderBaseTile(
            h.RevisionWithDevelop(on with { DisabledSections = DevelopSections.Tone }),
            new TileIndex(0, 0),
            dst
        );
        Assert.Equal(0x40, dst[0]);

        h.Provider.RenderBaseTile(h.RevisionWithDevelop(on), new TileIndex(0, 0), dst);
        Assert.True(dst[0] > 0x40, $"switching Tone back on did not brighten: {dst[0]}");
    }

    /// <summary>Two compiled plans rather than an identity and one: with Presence moved, Tone off still compiles a real
    /// plan, so the switch off compiles one and the switch back on finds the first still cached.</summary>
    [Fact]
    public void SwitchingASectionOffAndOn_BetweenTwoCompiledPlans_KeepsBothPlans()
    {
        using var h = DevelopTestHarness.WithSolidSource(512, 512, 0x40, 0x80, 0xC0);
        var on = DevelopParameters.Defaults with
        {
            Tone = new ToneSettings { ExposureEv = 1 },
            Presence = new PresenceSettings { Vibrance = 40 },
        };
        var off = on with { DisabledSections = DevelopSections.Tone };
        byte[] Render(DevelopParameters p)
        {
            var dst = NewTile();
            h.Provider.RenderBaseTile(h.RevisionWithDevelop(p), new TileIndex(0, 0), dst);
            return dst;
        }

        var first = Render(on);
        int compiles = h.Provider.CompileCount;
        var switchedOff = Render(off);
        var backOn = Render(on);

        Assert.NotEqual(first, switchedOff);
        Assert.Equal(first, backOn);
        Assert.Equal(compiles + 1, h.Provider.CompileCount);
        Assert.Equal(Render(DevelopParameters.Defaults with { Presence = on.Presence }), switchedOff);
    }

    [Fact]
    public void SwitchingOffASectionThatHoldsNoChange_ReusesTheCompiledPlan()
    {
        using var h = DevelopTestHarness.WithSolidSource(512, 512, 0x40, 0x40, 0x40);
        var p = DevelopParameters.Defaults with { Presence = new PresenceSettings { Vibrance = 20 } };
        var dst = NewTile();
        h.Provider.RenderBaseTile(h.RevisionWithDevelop(p), new TileIndex(0, 0), dst);
        int compiles = h.Provider.CompileCount;

        h.Provider.RenderBaseTile(
            h.RevisionWithDevelop(p with { DisabledSections = DevelopSections.Tone }),
            new TileIndex(0, 0),
            dst
        );

        Assert.Equal(compiles, h.Provider.CompileCount);
    }

    /// <summary>Detail runs in the neighbourhood stage, which a per-pixel passthrough never reaches, so the
    /// spatial settings are asserted directly; the control proves the same parameters do compile one.</summary>
    [Fact]
    public void ASwitchedOffNeighbourhoodSection_CompilesNoSpatialStage()
    {
        var sharpened = WithSection(DevelopParameters.Defaults, DevelopSections.Detail);

        var on = CompiledDevelopPlan.Compile(sharpened, PixelDepth.Unorm8, Matrix3.SRgbToXyz);
        var off = CompiledDevelopPlan.Compile(
            sharpened with
            {
                DisabledSections = DevelopSections.Detail,
            },
            PixelDepth.Unorm8,
            Matrix3.SRgbToXyz
        );

        Assert.True(on.HasSpatial);
        Assert.False(off.HasSpatial);
        Assert.True(off.IsPassthrough);
    }
}
