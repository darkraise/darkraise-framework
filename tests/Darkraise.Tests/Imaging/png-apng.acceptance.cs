using Darkraise.Imaging.Tests.Architecture;
using Darkraise.Imaging.Tests.Codecs;
using Darkraise.Imaging.Tests.Codecs.Png;
using Darkraise.Imaging.Tests.Conformance;
using Darkraise.Imaging.Tests.Formats;
using Darkraise.Imaging.Tests.Fuzzing;
using Darkraise.Tests.Aot;
using Darkraise.Tests.Benchmarks;
using Xunit;

namespace Darkraise.Imaging.Tests;

// Acceptance tests for the PNG and APNG spec (docs/dforge/specs/2026-12-02-png-apng-design.md), one fact per statement
// (A<n> -> A<n>_...), each calling the tests that prove it; a fact whose task has not landed is skipped with its number.
public sealed class PngApngAcceptanceTests(ITestOutputHelper output)
{
    [Fact]
    public void A1_PngCorpusStillDecodes()
    {
        using (var manifest = new ConformanceManifestTests())
            manifest.Png_manifest_has_no_pending_mark();
        RunCorpus("png", _ => true);
    }

    [Fact]
    public void A2_AnimatedCorpusDecodes()
    {
        RunCorpus("png-apng", id => !id.StartsWith("fallback-", StringComparison.Ordinal));
        new ApngManifestGuardTests().Manifest_CoversTheMatrix();
    }

    [Fact]
    public void A3_FallbackCorpusDecodes()
    {
        RunCorpus("png-apng", id => id.StartsWith("fallback-", StringComparison.Ordinal));
        var decode = new ApngDecodeTests();
        foreach (var corruption in ApngDecodeTests.Corruptions)
            decode.FrameThreeCorrupt_EarlierFramesDecode(corruption.Data);
    }

    [Fact]
    public void A4_IdentifyReadsNoFrameData() => new ApngChunkWalkTests().Identify_Apng_ReportsFramesDelaysAndCanvasFormat();

    [Fact]
    public void A5_IdatOutsideAndOneFrame()
    {
        var walk = new ApngChunkWalkTests();
        walk.Identify_IdatOutsideAnimation_FrameZeroIsFirstFctl();
        walk.Identify_OneFrameAnimation_IsAnimation();
        new ApngDecodeTests().IdatOutsideAnimation_DeliversFctlFramesOnly();
    }

    [Fact]
    public void A6_DisposeBlendHandComputed()
    {
        var tests = new ApngDecodeTests();
        foreach (var row in ApngDecodeTests.DisposeBlendCases())
        {
            var (depth, frame0Dispose, dispose, blend) = row.Data;
            tests.DisposeBlend_HandComputed(depth, frame0Dispose, dispose, blend);
        }
    }

    [Fact]
    public void A7_FrameSinkAndRegion() => new ApngDecodeTests().DecodeFrames_FromFrameTwo_SinkStopsAtThree();

    [Fact]
    public void A8_LimitsBeforeAllocation()
    {
        var walk = new ApngChunkWalkTests();
        walk.NumFramesOverMaxFrames_IsLimitException();
        walk.FctlLength64MiB_FallsBackWithoutAllocating();
        var metadata = new PngMetadataLimitTests();
        foreach (var name in PngMetadataLimitTests.OverCapCases)
            metadata.MetadataOverCap_IsLimitException(name.Data);
        foreach (var length in PngMetadataLimitTests.NonXmpLengths)
            metadata.NonXmpItxt_IsNeverAllocated(length.Data);
        var decode = new ApngDecodeTests();
        foreach (var name in ApngDecodeTests.LimitCases)
            decode.Limits(name.Data);
        decode.Limits_LongAnimation_IdentifiesAndOpensFrameZero();
    }

    [Fact]
    public void A9_CancellationCheckPoints()
    {
        var metadata = new PngMetadataLimitTests();
        foreach (var name in PngMetadataLimitTests.CancelCases)
            metadata.CancelDuringWalk_ThrowsBeforeNextCheck(name.Data);
        new ApngDecodeTests().CancelInFrameTwoRowsOrCompositing();
    }

    [Fact]
    public void A10_RefusalsAndFuzzSeedsTyped()
    {
        using (var runner = new ConformanceRunnerTests())
            runner.Refuse_row_passes_only_on_a_typed_refusal();
        var target = new PngDecodeTargetTests(output);
        foreach (var row in PngDecodeTargetTests.Seeds())
        {
            var (name, selector) = row.Data;
            target.Seeds_FailOnlyTyped(name, selector);
        }
    }

    [Fact]
    public void A11_AutomaticFormChoice()
    {
        var tests = new PngAutoFormTests();
        foreach (var row in PngAutoFormTests.SpecRows)
            tests.DefaultOptions_PickSpecForm(row.Data);
    }

    [Fact]
    public void A12_EncodeCorpusHashes()
    {
        new EncodeConformanceManifestTests().PngEncode_GuardCoversForms();
        var theory = new EncodeConformanceTests();
        foreach (var row in EncodeConformanceTests.PngCases())
            theory.Png_encodes_to_its_recorded_hash(row.Data);
    }

    [Fact]
    public void A13_EveryFormRoundTrips()
    {
        var auto = new PngAutoFormTests();
        foreach (var row in PngAutoFormTests.RoundTripRows)
        {
            var (format, interlace, few) = row.Data;
            auto.Auto_RoundTrips(format, interlace, few);
        }
        var forced = new PngForcedFormTests();
        foreach (var row in PngForcedFormTests.RoundTripRows)
        {
            var (format, type, depth, key, interlace) = row.Data;
            forced.ForcedForm_RoundTrips(format, type, depth, key, interlace);
        }
    }

    [Fact]
    public void A14_EncodeErrorsWriteNothing()
    {
        var forced = new PngForcedFormTests();
        foreach (var row in PngForcedFormTests.ErrorRows)
            forced.ForcedOptionErrors(row.Data);
        new PngEncoderTests().Encode_Gray8IsAccepted_AndCmyk8IsRefused();
        var tests = new ApngEncodeTests();
        foreach (var row in ApngEncodeTests.FrameErrorRows())
            tests.FrameErrors_WriteNothing(row.Data);
        tests.CountedOneYieldingTwo_ThrowsAfterWriting();
    }

    [Fact]
    public void A15_AnimationEncode() => new ApngEncodeTests().ThreeFrames_WriteApng();

    [Fact]
    public void A16_MetadataEncode()
    {
        var tests = new PngMetadataEncodeTests();
        foreach (var row in PngMetadataEncodeTests.Rows())
        {
            var (palette, withOrientationTag) = row.Data;
            tests.Metadata_WrittenBeforeImageData(palette, withOrientationTag);
        }
        tests.Apng_StampsFrameZeroOrientation();
    }

    [Fact]
    public void A17_OneFrameWritesNoAnimation()
    {
        var tests = new ApngEncodeTests();
        foreach (var row in ApngEncodeTests.CountedRows())
            tests.OneFrame_WritesNoAnimationChunks(row.Data);
        tests.Registry_ThreeFrameIterator_EnumeratedOnce();
    }

    [Fact]
    public void A18_ParallelDecodesEqualSerial() => new ApngDecodeTests().ParallelDecodes_EqualSerial();

    [Fact]
    public void A19_DefaultDecodeFrames()
    {
        var tests = new DefaultDecodeFramesTests();
        tests.StillCodec_DeliversFrameZeroWithZeroDelay();
        tests.StillCodec_SinkDeclinesFrameZero_ReturnsIdentify();
        tests.MultiFrameCodecWithoutOverride_Throws();
    }

    // The local half: the 2-second worst-seed bound is the Release Timing test WorstSeed_RunsUnderTwoSeconds, and the
    // campaigns and fuzz_floor.py are Task 23's dispatch evidence.
    [Fact]
    public void A20_FuzzTarget()
    {
        var target = new PngDecodeTargetTests(output);
        target.Selector_KeepsOldMeaning_AndChoosesFrames();
        foreach (string row in new[] { "frame count", "animation", "format", "frame order", "later frame" })
            target.Disagreement_IsAViolation(row, 3);
        target.Disagreement_IsAViolation("frame count", 9);
        target.Seeds_FailOnlyTyped("fuzz-worst.png", 3);
    }

    [Fact]
    public async Task A21_ExifOrientation()
    {
        new PngMetadataLimitTests().Exif_Orientation6_IsReported();
        new ApngDecodeTests().Frames_CarryExifOrientation();
        await new PngOpenTests().Open_PngWithOrientation6_IsUpright();
    }

    // The Linux half; the Win32UI goldens (png8-opaque re-pinned) run on the windows=true dispatch of Task 23.
    [Fact]
    public Task A22_Win32UiGoldens() => new PngCallerBytesTests().Export_AlphaFalse_WritesRgb();

    [Fact]
    public Task A23_BrokenAnimationOpens() => new PngOpenTests().Open_BrokenApng_OpensStillWithWarning();

    // The local half; the rows run against libpng in Task 23's bench=true dispatch.
    [Fact]
    public async Task A24_BenchRows()
    {
        var rows = new BenchRowsTests();
        await rows.Png_encode_auto_row_is_declared_and_runs();
        rows.Decode_row_times_every_pass_and_checksums_the_rgba8_decode();
        rows.Encode_row_checksum_equals_the_decode_checksum();
    }

    // The JIT half; the native runs are darkraise-aot on the pool and the aot=true legs (Task 23).
    [Fact]
    public void A25_NativeAotChecks()
    {
        var registry = new CheckRegistryTests();
        registry.Every_check_passes_under_the_jit("Imaging/Codecs/Png", "APNG frames decode composited");
        registry.Every_check_passes_under_the_jit("Imaging/Codecs/Png", "automatic encode writes a palette");
        registry.Every_check_passes_under_the_jit("Imaging/Codecs/Png", "PNG encode hashes match the corpus");
    }

    // Zero warnings is the build itself: Darkraise.csproj keeps TreatWarningsAsErrors at latest-recommended.
    [Fact]
    public void A26_NoProjectNoImportNoWarning()
    {
        string root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "tools", "gates", "src-projects.txt")))
            root = Path.GetDirectoryName(root)!;
        string[] listed =
        [
            .. File.ReadAllLines(Path.Combine(root, "tools", "gates", "src-projects.txt")).Where(l => l.Length > 0),
        ];
        string[] projects =
        [
            .. Directory
                .GetFiles(Path.Combine(root, "src"), "*.csproj", SearchOption.AllDirectories)
                .Select(path => Path.GetRelativePath(root, path).Replace('\\', '/'))
                .Order(StringComparer.Ordinal),
        ];
        Assert.Equal(listed.Order(StringComparer.Ordinal), projects);
        new Darkraise.Tests.Portability.CorePortabilityTests().CoreAssembly_DeclaresNoPlatformInvokeMethods();
    }

    [Fact]
    public void A27_DocumentedAndReadmeSample()
    {
        var docs = new CodecDocumentationTests();
        docs.EveryPublicMember_IsDocumented();
        docs.ReadmeSample_IsTheRunnableMethod("## PNG", "png");
        docs.ReadmePngSample();
    }

    [Fact]
    public void A28_PortedBlendHeader()
    {
        var tests = new PortedFileHeaderTests();
        tests.Every_ported_file_carries_its_origin();
        tests.Every_origin_header_is_complete_and_noticed();
    }

    [Fact]
    public void A29_IdentifyAgreesWithDecode()
    {
        RunCorpus("png", _ => true);
        RunCorpus("png-apng", _ => true);
    }

    [Fact]
    public void A30_FramePastCountThrows()
    {
        var registry = new CodecRegistryFrameTests();
        foreach (var call in CodecRegistryFrameTests.Calls)
            registry.FrameAtOrPastCount_IsArgumentOutOfRange(call.Data);
        new ApngDecodeTests().FrameIndexPastCount_IsArgumentOutOfRange();
    }

    // The no-copy half excludes one request: the encoder's fixed 1 MiB IDAT gather buffer (spec §5), which every
    // encode takes whatever the frame's size; each frame here is smaller, so a frame copy cannot hide in it.
    [Fact]
    public async Task A31_CallerBytesUnchanged()
    {
        var tests = new PngCallerBytesTests();
        foreach (var row in PngCallerBytesTests.Callers)
        {
            var (caller, sha256) = row.Data;
            await tests.Callers_WriteMastersBytes(caller, sha256);
            await tests.Callers_CopyNoFrame(caller, sha256);
        }
    }

    [Fact]
    public void A32_AnimationInfoEquality()
    {
        var tests = new AnimationInfoTests();
        tests.Equal_DelayListsInDifferentInstances_AreEqualAndHashAlike();
        tests.ImageInfo_AnimationDefaultsToNull();
    }

    // Runs the conformance theory's rows of `format` whose ids `select` keeps; the runner compares every frame, the
    // warnings and the Identify/Decode/DecodeFrames agreement of A29.
    private static void RunCorpus(string format, Func<string, bool> select)
    {
        var conformance = new ConformanceTests();
        foreach (var row in ConformanceTests.Cases())
        {
            var (rowFormat, id) = row.Data;
            if (rowFormat == format && select(id))
                conformance.Case(rowFormat, id);
        }
    }
}

// ===== A33: the engine's export, beside the other tests that run ExportService =====
[Collection("VerificationHooks")]
public sealed class PngApngAcceptanceExportTests
{
    [Fact]
    public async Task A33_PreserveMetadataExport()
    {
        var tests = new PngMetadataEncodeTests();
        await tests.Export_Preserve_CarriesExifAndXmp(withIptc: false);
        await tests.Export_Preserve_CarriesExifAndXmp(withIptc: true);
    }
}
