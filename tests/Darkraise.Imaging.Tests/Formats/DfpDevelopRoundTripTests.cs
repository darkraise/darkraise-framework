using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Dcp;
using Darkraise.Imaging.Formats.Dfp;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Tests.Develop;
using Darkraise.Imaging;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

// The develop section's own round trip (Task 9): DevelopState -> manifest -> DevelopState. The container
// seam itself is DfpRoundTripTests'; what these own is that the develop stack survives a save and open at
// all, and that the base-edit warning keeps its meaning across that boundary.
public sealed class DfpDevelopRoundTripTests
{
    private static DevelopParameters Sample =>
        DevelopParameters.Defaults with
        {
            Tone = new ToneSettings
            {
                ExposureEv = -1.25,
                Highlights = -40,
                Shadows = 30,
            },
            Presence = new PresenceSettings { Vibrance = 20, Saturation = -10 },
        };

    private static DevelopParameters Brighter =>
        DevelopParameters.Defaults with
        {
            Tone = new ToneSettings { ExposureEv = 0.75 },
        };

    /// <summary>A raw-sourced document seeded with the given camera colour, matching the idiom
    /// <see cref="ARawFileSource_WritesItsProvenanceOnSave"/> already uses.</summary>
    private static DevelopTestHarness RawDocumentWith(RawCameraColor camera)
    {
        var h = DevelopTestHarness.SingleLayerDocument(512, 512);
        h.Document.SeedDevelopSourceForTests(
            new RawFileSource(
                "C:/photos/IMG_0001.ARW",
                new string('a', 64),
                h.Document.BaseRasterForTests(),
                camera
            )
        );
        return h;
    }

    private static DevelopTestHarness RawDocumentWith(
        RawCameraColor camera,
        bool withRawDecoder,
        string path,
        string sha256
    )
    {
        var h = withRawDecoder
            ? DevelopTestHarness.SingleLayerDocument(512, 512)
            : DevelopTestHarness.SingleLayerDocumentWithoutRawDecoder(512, 512);
        h.Document.SeedDevelopSourceForTests(
            new RawFileSource(path, sha256, h.Document.BaseRasterForTests(), camera)
        );
        return h;
    }

    /// <summary>Saves the harness's document and deserializes the manifest's develop section into the
    /// typed DTO, rather than the raw-JSON idiom the other raw-source test uses -- this one needs
    /// <see cref="DfpDevelopSourceDto.Camera"/>, which raw JsonElement access does not give a
    /// bit-identical float array comparison for free.</summary>
    private static async Task<DfpDevelopDto> SaveAndReadManifestDevelopAsync(DevelopTestHarness h)
    {
        string path = h.TempDfpPath();
        await h.SaveAsync(path);
        string json =
            await DevelopTestHarness.ReadManifestDevelopAsync(path)
            ?? throw new InvalidOperationException("no develop section was written");
        return JsonSerializer.Deserialize(json, DfpJsonContext.Default.DfpDevelopDto)!;
    }

    /// <summary>The persisted camera block, parsed back out of the opaque element the source DTO
    /// carries it in. <c>Assert.IsType</c> on the element is the PRESENCE half: a section that wrote no
    /// camera at all fails here rather than deep in a value comparison.</summary>
    private static DfpRawCameraDto PersistedCameraOf(DfpDevelopDto dto) =>
        JsonSerializer.Deserialize(
            Assert.IsType<JsonElement>(dto.Source.Camera),
            DfpJsonContext.Default.DfpRawCameraDto
        )!;

    [Fact]
    public async Task Parameters_SurviveASaveAndOpen()
    {
        using var h = DevelopTestHarness.SingleLayerDocument(512, 512);
        await h.CommitDevelopAsync(Sample);

        string path = h.TempDfpPath();
        await h.SaveAsync(path);
        var reopened = await h.OpenAsync(path);

        Assert.Equal(Sample, reopened.CurrentRevision.Develop!.Parameters);
    }

    /// <summary>
    /// Preset modes survive a .dfp round trip by name. Adding enum members is additive under doc 10's
    /// tolerance rules -- no field is added and no schema version moves.
    /// </summary>
    [Fact]
    public async Task APresetModeSurvivesASaveAndReload()
    {
        var saved = DevelopParameters.Defaults with
        {
            WhiteBalance = new WhiteBalanceSettings { Mode = WhiteBalanceMode.Cloudy },
        };

        using var h = DevelopTestHarness.SingleLayerDocument(512, 512);
        await h.CommitDevelopAsync(saved);
        string path = h.TempDfpPath();
        await h.SaveAsync(path);
        var reloaded = await h.OpenAsync(path);

        Assert.Equal(
            WhiteBalanceMode.Cloudy,
            reloaded.CurrentRevision.Develop!.Parameters.WhiteBalance.Mode
        );
    }

    [Fact]
    public async Task TheEmbeddedSource_SurvivesASaveAndOpen()
    {
        using var h = DevelopTestHarness.SingleLayerDocument(512, 512);
        await h.CommitDevelopAsync(Sample);
        byte[] sourceBefore = h.SampleDevelopSource();

        string path = h.TempDfpPath();
        await h.SaveAsync(path);
        var reopened = await h.OpenAsync(path);

        Assert.Equal(sourceBefore, DevelopTestHarness.SampleDevelopSourceOf(reopened));
        // ... and it is the PRISTINE capture, not an alias of the developed base layer. Without this
        // the assertion above would pass on a reader that resolved the develop source to whatever the
        // base layer holds, which is the whole thing the embedded source exists to avoid.
        Assert.NotEqual(sourceBefore, DevelopTestHarness.SampleBaseTileOf(reopened));
    }

    // The raw counterpart of TheEmbeddedSource_SurvivesASaveAndOpen above, stopping at the WRITE side:
    // it pins that saving a raw-sourced document does not throw, and that the section it writes records
    // kind "raw" with the path and hash the source actually carried -- asserted against the manifest
    // text itself, not against what the mapping function returned in memory. That those same fields
    // come back on the way in is ARawDevelopSection_ComesBackAsARawFileSource's.
    [Fact]
    public async Task ARawFileSource_WritesItsProvenanceOnSave()
    {
        using var h = DevelopTestHarness.SingleLayerDocument(512, 512);
        var camera = new RawCameraColor(
            [2.0f, 1.0f, 1.5f, 1.0f],
            [1f, 1f, 1f, 1f],
            [1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 0f],
            "Sony",
            "ILCE-6400"
        );
        string hash = new string('a', 64);
        h.Document.SeedDevelopSourceForTests(
            new RawFileSource(
                "C:/photos/IMG_0001.ARW",
                hash,
                h.Document.BaseRasterForTests(),
                camera
            )
        );

        string path = h.TempDfpPath();
        await h.SaveAsync(path); // must not throw -- this is the crash finding 1's mapping fixes

        using var section = JsonDocument.Parse(
            await DevelopTestHarness.ReadManifestDevelopAsync(path)
                ?? throw new InvalidOperationException("no develop section was written")
        );
        var source = section.RootElement.GetProperty("source");
        Assert.Equal("raw", source.GetProperty("kind").GetString());
        Assert.Equal("C:/photos/IMG_0001.ARW", source.GetProperty("path").GetString());
        string? savedHash = source.GetProperty("sha256").GetString();
        Assert.Equal(hash, savedHash);
        Assert.Equal(64, savedHash?.Length);
    }

    [Fact]
    public async Task ARawDevelopSection_CarriesTheCameraColourThroughASave()
    {
        var camera = new RawCameraColor(
            CamMul: [2.6526406f, 1.0f, 1.4023277f, 0f],
            PreMul: [2.6526406f, 0.93576473f, 1.4023277f, 0f],
            RgbCam: [1.7f, -0.7f, 0.05f, 0f, -0.2f, 1.5f, -0.3f, 0f, 0.02f, -0.4f, 1.4f, 0f],
            Make: "Sony",
            Model: "ILCE-6400"
        );

        var dto = await SaveAndReadManifestDevelopAsync(RawDocumentWith(camera));

        Assert.Equal("raw", dto.Source.Kind);
        // PRESENCE CONTROL: the section exists and is the raw arm's, so the assertions below are not
        // vacuously true of a section that failed to be written at all.
        Assert.NotNull(dto.Source.EmbeddedSurfaceId);

        var persisted = PersistedCameraOf(dto);
        Assert.Equal(camera.CamMul, persisted.CamMul);
        Assert.Equal(camera.PreMul, persisted.PreMul);
        Assert.Equal(camera.RgbCam, persisted.RgbCam);
        Assert.Equal("Sony", persisted.Make);
        Assert.Equal("ILCE-6400", persisted.Model);
    }

    // Spec §5.5's bit-identical guard: PreMul's green is not unity (0.93576473, not 1.0) and its
    // fourth entry is a real zero, not "unset". A normalisation slipped into the write path -- for
    // example dividing PreMul through by its own green entry, which looks harmless because 1.0 reads
    // as "already normalised" -- changes rendered colour on every consumer downstream with nothing to
    // catch it, which is exactly the class of defect v0.20 shipped (see RawCameraColor's remarks).
    // This test exists to fail loudly if that ever happens again; PRESENCE CONTROL above already
    // proves the section and Camera are written at all, so this is free to assert only the values.
    [Fact]
    public async Task PreMul_RoundTripsBitIdenticalWithoutNormalisation()
    {
        var camera = new RawCameraColor(
            CamMul: [2.6526406f, 1.0f, 1.4023277f, 0f],
            PreMul: [2.6526406f, 0.93576473f, 1.4023277f, 0f],
            RgbCam: [1.7f, -0.7f, 0.05f, 0f, -0.2f, 1.5f, -0.3f, 0f, 0.02f, -0.4f, 1.4f, 0f],
            Make: "Sony",
            Model: "ILCE-6400"
        );

        var dto = await SaveAndReadManifestDevelopAsync(RawDocumentWith(camera));

        var persisted = PersistedCameraOf(dto);
        Assert.Equal(0.93576473f, persisted.PreMul[1]);
        Assert.Equal(0f, persisted.PreMul[3]);
        for (int i = 0; i < camera.PreMul.Length; i++)
            Assert.True(
                BitConverter.SingleToInt32Bits(camera.PreMul[i])
                    == BitConverter.SingleToInt32Bits(persisted.PreMul[i]),
                $"PreMul[{i}]: expected bit pattern of {camera.PreMul[i]}, got {persisted.PreMul[i]}"
            );
    }

    // ---- the raw source, rebuilt on READ (v0.23) -------------------------------------------------

    /// <summary>The corpus body's own colour, shaped as LibRaw actually reports it: PreMul's green is
    /// not unity, the fourth entry of both multiplier arrays is a real zero on a three-colour sensor,
    /// and RgbCam is 3x4 with a zero fourth column.</summary>
    private static RawCameraColor ACorpusShapedCamera() =>
        new(
            CamMul: [2.6526406f, 1.0f, 1.4023277f, 0f],
            PreMul: [2.6526406f, 0.93576473f, 1.4023277f, 0f],
            RgbCam: [1.7f, -0.7f, 0.05f, 0f, -0.2f, 1.5f, -0.3f, 0f, 0.02f, -0.4f, 1.4f, 0f],
            Make: "Sony",
            Model: "ILCE-6400"
        );

    [Fact]
    public async Task ARawDevelopSection_ComesBackAsARawFileSource()
    {
        using var h = RawDocumentWith(ACorpusShapedCamera());
        string path = h.TempDfpPath();
        await h.SaveAsync(path);
        var reopened = await h.OpenAsync(path);

        var develop = reopened.CurrentRevision.Develop;
        // PRESENCE CONTROL FIRST: without this a null Develop would satisfy nothing below and the test
        // would read as "no exception thrown".
        Assert.NotNull(develop);

        var raw = Assert.IsType<RawFileSource>(develop.Source);
        Assert.Equal("C:/photos/IMG_0001.ARW", raw.Path);
        Assert.Equal(new string('a', 64), raw.Sha256);
        Assert.Equal("Sony", raw.Camera.Make);
        Assert.Equal("ILCE-6400", raw.Camera.Model);
        Assert.Equal(ACorpusShapedCamera().CamMul, raw.Camera.CamMul);
        Assert.Equal(ACorpusShapedCamera().PreMul, raw.Camera.PreMul);
        Assert.Equal(ACorpusShapedCamera().RgbCam, raw.Camera.RgbCam);
        Assert.True(raw.Pixels.Size.Width > 0 && raw.Pixels.Size.Height > 0);
    }

    /// <summary>
    /// Task 5 (fix round 1): <c>DfpReader.CheckDevelopSource</c> runs BEFORE <c>ReadDevelop</c> has
    /// decided anything, so it cannot know whether the recipe actually loaded -- it can only speak to
    /// the negative's PROVENANCE (this file moved / no longer matches). This fixture's camera block IS
    /// persisted (Task 2) and DOES pass <c>IsUsableCameraColor</c>, so the recipe genuinely loads here
    /// -- but that is <c>ARawDevelopSection_ComesBackAsARawFileSource</c>'s claim to make, not this
    /// warning's. What this test pins is that the warning itself no longer says anything about the
    /// recipe's fate either way (a branch that once made it claim "settings loaded" was reverted because
    /// it went on to falsely claim the same thing for a document whose recipe was ACTUALLY dropped --
    /// see <see cref="ARawDevelopSectionWithAnUnusableCamera_IsTreatedAsHavingNoColour"/>). Matched on
    /// the MESSAGE, not just the kind, because the pre-Task-5 wording ("...the document opened from its
    /// baked base layer") was already false for this fixture and a kind-only assertion would not notice
    /// that lie, or any other, surviving a reword.
    /// </summary>
    [Fact]
    public async Task ARawSectionWithAPersistedCamera_AndAMissingRawFile_NamesTheNegativeOnly()
    {
        using var h = RawDocumentWith(ACorpusShapedCamera());
        string path = h.TempDfpPath();
        await h.SaveAsync(path); // "C:/photos/IMG_0001.ARW" does not exist on this machine

        var opened = await h.OpenWithWarningsAsync(path);

        // PRESENCE CONTROL: the recipe truly loaded here, so the warning asserted below is read as a
        // pure provenance note, not as a report of settings this test can no longer see.
        var develop = opened.Document.CurrentRevision.Develop;
        Assert.NotNull(develop);
        Assert.IsType<RawFileSource>(develop.Source);

        Assert.Contains(
            opened.Warnings,
            w =>
                w.Kind == ImportWarningKind.DevelopSourceMissing
                && w.Message.Contains(
                    "the link between this document and that negative is broken",
                    StringComparison.Ordinal
                )
        );
        // The warning must not assert either fate of the recipe -- neither the old "opened from its
        // baked base layer" (dropped) nor a "settings loaded" claim (survived, Task 5 fix round 1's
        // reverted wording) -- because this method cannot know which is true.
        Assert.DoesNotContain(
            opened.Warnings,
            w =>
                w.Message.Contains("baked base layer", StringComparison.Ordinal)
                || w.Message.Contains("settings loaded", StringComparison.Ordinal)
        );
    }

    [Fact]
    public async Task ARawDevelopSection_BringsBackItsParametersAndProfileIdentity()
    {
        var saved = DevelopParameters.Defaults with
        {
            Tone = new ToneSettings { ExposureEv = -1.25 },
            WhiteBalance = new WhiteBalanceSettings
            {
                Mode = WhiteBalanceMode.Custom,
                TemperatureK = 4200,
                Tint = 12,
            },
            CameraProfileId = new string('b', 64),
            CameraProfileBytes = 4096,
        };

        using var h = RawDocumentWith(ACorpusShapedCamera());
        string path = h.TempDfpPath();
        // Saved from inside the scrub, the same idiom the rendered-source tests use: it publishes the
        // parameters onto the revision without a commit, so what comes back is what was persisted
        // rather than anything a bake re-seeded.
        await using (
            var session = await h.Document.BeginDevelopAsync(TestContext.Current.CancellationToken)
        )
        {
            await session.UpdateAsync(saved, TestContext.Current.CancellationToken);
            await h.SaveAsync(path);
        }

        var reopened = await h.OpenAsync(path);
        var develop = reopened.CurrentRevision.Develop;
        Assert.NotNull(develop);
        // PRESENCE CONTROL: the parameters below are worth nothing unless they came back attached to a
        // rebuilt raw source rather than to some fallback state.
        Assert.IsType<RawFileSource>(develop.Source);

        Assert.Equal(-1.25, develop.Parameters.Tone.ExposureEv, 1e-9);
        Assert.Equal(WhiteBalanceMode.Custom, develop.Parameters.WhiteBalance.Mode);
        Assert.Equal(4200.0, develop.Parameters.WhiteBalance.TemperatureK, 1e-9);
        Assert.Equal(12.0, develop.Parameters.WhiteBalance.Tint, 1e-9);
        Assert.Equal(new string('b', 64), develop.Parameters.CameraProfileId);
        Assert.Equal(4096L, develop.Parameters.CameraProfileBytes);
    }

    /// <summary>
    /// The camera colour is untrusted input, so its shape is checked rather than assumed: the develop
    /// pipeline indexes CamMul and PreMul by four and reads RgbCam as 3x4, and a non-finite entry would
    /// propagate through every subsequent multiply. A section that fails either check is treated as a
    /// file carrying NO persisted colour -- warned about rather than thrown over, and not turned into a
    /// develop state. That the section also SURVIVES the next save is pinned separately below, on the
    /// wrong-length case only; see that test for why the non-finite one cannot carry it.
    ///
    /// <para>The non-finite case is written as a number that overflows Single rather than a literal
    /// NaN because a JSON file cannot carry NaN at all: System.Text.Json refuses to write it and reads
    /// the token "NaN" as a JsonException, whereas 1e39 deserializes to positive infinity and so is the
    /// only non-finite value that can actually reach this reader from disk.</para>
    /// </summary>
    [Theory]
    [InlineData(WrongLengthRgbCam)]
    [InlineData(NonFiniteCamMul)]
    public async Task ARawDevelopSectionWithAnUnusableCamera_IsTreatedAsHavingNoColour(
        string replacement
    )
    {
        using var h = RawDocumentWith(ACorpusShapedCamera());
        var opened = await h.OpenWithWarningsAsync(await ABrokenCameraFileAsync(h, replacement));

        Assert.Null(opened.Document.CurrentRevision.Develop);
        // Matched on the REASON, not just the kind. This fixture's source path does not exist on disk,
        // so DfpReader's file check emits DevelopSourceMissing for it no matter what the section reader
        // decides -- a kind-only assertion here would pass with the camera check deleted entirely.
        Assert.Contains(
            opened.Warnings,
            w =>
                w.Kind == ImportWarningKind.DevelopSourceMissing
                && w.Message.Contains("no usable camera colour", StringComparison.Ordinal)
        );
        // Task 5 fix round 1: this is the exact document that exposed CheckDevelopSource claiming the
        // recipe "loaded" on the SAME open ReadDevelop had just dropped it on, because the two judged
        // "usable colour" differently -- DTO presence here vs. IsUsableCameraColor there. The camera
        // block above IS present (a wrong-length RgbCam, not an absent one), so a reintroduced presence
        // check would satisfy CheckDevelopSource's old branch and produce that contradiction again. No
        // warning on this document may claim the settings loaded, whatever wording it uses.
        Assert.DoesNotContain(
            opened.Warnings,
            w => w.Message.Contains("settings loaded", StringComparison.Ordinal)
        );
    }

    /// <summary>
    /// Declining the colour must not also destroy the recipe: a raw section's path and hash are the
    /// only link to the negative, and nothing else in the file records them.
    ///
    /// <para>Both broken shapes, because the save is where they used to part company: preservation
    /// re-serializes the section through the typed DTO, and System.Text.Json refuses outright to write
    /// an infinity, so a non-finite camera turned a document that opened cleanly into one that could
    /// not be saved at all. The writer now drops an unwritable camera block instead, which is what lets
    /// this run over both rows -- ANonFiniteCameraBlock_IsDroppedRatherThanFailingTheSave below pins
    /// the dropping itself.</para>
    /// </summary>
    [Theory]
    [InlineData(WrongLengthRgbCam)]
    [InlineData(NonFiniteCamMul)]
    public async Task ARawSectionDeclinedForItsCamera_IsStillPreservedOnTheNextSave(
        string replacement
    )
    {
        using var h = RawDocumentWith(ACorpusShapedCamera());
        var opened = await h.OpenWithWarningsAsync(await ABrokenCameraFileAsync(h, replacement));
        Assert.Null(opened.Document.CurrentRevision.Develop);

        string resaved = h.TempDfpPath();
        await h.SaveAsync(opened.Document, resaved);
        using var kept = JsonDocument.Parse(
            await DevelopTestHarness.ReadManifestDevelopAsync(resaved)
                ?? throw new InvalidOperationException(
                    "the raw develop section was deleted on save"
                )
        );
        var source = kept.RootElement.GetProperty("source");
        Assert.Equal("raw", source.GetProperty("kind").GetString());
        Assert.Equal("C:/photos/IMG_0001.ARW", source.GetProperty("path").GetString());
        Assert.Equal(new string('a', 64), source.GetProperty("sha256").GetString());
    }

    /// <summary>
    /// A camera block the JSON writer cannot emit is dropped, not carried to the point of throwing.
    /// System.Text.Json refuses to write an infinity, so re-emitting such a block out of the preserved
    /// section turned a document that had opened cleanly into one whose every save failed. What is
    /// given up is only colour that nothing could have used -- the read side rejects it too -- and the
    /// path and hash of the negative, which is the part nothing else records, still ride out.
    /// </summary>
    [Fact]
    public async Task ANonFiniteCameraBlock_IsDroppedRatherThanFailingTheSave()
    {
        using var h = RawDocumentWith(ACorpusShapedCamera());
        var opened = await h.OpenWithWarningsAsync(
            await ABrokenCameraFileAsync(h, NonFiniteCamMul)
        );

        string resaved = h.TempDfpPath();
        await h.SaveAsync(opened.Document, resaved); // must not throw

        using var kept = JsonDocument.Parse(
            await DevelopTestHarness.ReadManifestDevelopAsync(resaved)
                ?? throw new InvalidOperationException(
                    "the raw develop section was deleted on save"
                )
        );
        var source = kept.RootElement.GetProperty("source");
        // PRESENCE CONTROL: the section really was re-emitted, so the absence below is the camera block
        // being dropped rather than the whole section having gone missing.
        Assert.Equal("C:/photos/IMG_0001.ARW", source.GetProperty("path").GetString());
        Assert.False(source.TryGetProperty("camera", out _));
    }

    /// <summary>
    /// A non-finite white balance must be refused at the boundary, in EVERY mode.
    ///
    /// <para>The trap this pins: WhiteBalanceSettings.Validate returns at its first line for any mode
    /// but Custom, so before v0.23 the range checks never saw an As-Shot temperature. A section reading
    /// "mode":"AsShot","temperatureK":1e400 therefore deserialised to positive infinity, PASSED
    /// validation, and opened a fully live develop state with no warning at all -- and the damage only
    /// surfaced on the next save, as an ArgumentException out of a JSON writer that refuses to write an
    /// infinity. A document that opens clean and then cannot be saved is the worst shape this can take,
    /// so the finiteness check runs ahead of the mode gate while the range checks stay behind it.</para>
    /// </summary>
    [Fact]
    public async Task ANonFiniteWhiteBalance_IsRefusedEvenInAModeThatIsNotRangeChecked()
    {
        using var h = RawDocumentWith(ACorpusShapedCamera());
        string good = h.TempDfpPath();
        await h.SaveAsync(good);
        string broken = h.TempDfpPath();
        File.Copy(good, broken);

        // PRESENCE CONTROL: unmutated, this document opens with a live raw source and an As-Shot
        // balance, so what the mutation below changes is one number and not the whole outcome.
        var control = (await h.OpenAsync(good)).CurrentRevision.Develop;
        Assert.NotNull(control);
        Assert.IsType<RawFileSource>(control.Source);
        Assert.Equal(WhiteBalanceMode.AsShot, control.Parameters.WhiteBalance.Mode);

        string section =
            await DevelopTestHarness.ReadManifestDevelopAsync(good)
            ?? throw new InvalidOperationException("no develop section was written");
        string mutated = Regex.Replace(
            section,
            "\"temperatureK\":[-+0-9.eE]+",
            "\"temperatureK\":1e400",
            RegexOptions.None,
            TimeSpan.FromSeconds(5)
        );
        Assert.NotEqual(section, mutated);
        Assert.Contains("\"asShot\"", mutated, StringComparison.OrdinalIgnoreCase);
        await DevelopTestHarness.SetManifestDevelopAsync(broken, mutated);

        var opened = await h.OpenWithWarningsAsync(broken);

        // No live state, and the reason names the number rather than any of ReadDevelop's other exits.
        Assert.Null(opened.Document.CurrentRevision.Develop);
        Assert.Contains(
            opened.Warnings,
            w =>
                w.Kind == ImportWarningKind.DevelopSourceMissing
                && w.Message.Contains("not a finite number", StringComparison.Ordinal)
        );

        // And the document it opened can still be SAVED, which is the whole point of refusing it.
        string resaved = h.TempDfpPath();
        await h.SaveAsync(opened.Document, resaved);
        using var kept = JsonDocument.Parse(
            await DevelopTestHarness.ReadManifestDevelopAsync(resaved)
                ?? throw new InvalidOperationException("the develop section was deleted on save")
        );
        Assert.Equal(
            "C:/photos/IMG_0001.ARW",
            kept.RootElement.GetProperty("source").GetProperty("path").GetString()
        );
    }

    /// <summary>
    /// Ruling R18. A camera block whose type is wrong -- <c>"camMul": "not an array"</c>, one token of
    /// otherwise valid JSON -- must not fail the open. It used to: the block was a typed member of the
    /// manifest DTO, so the mismatch faulted the MANIFEST parse and threw
    /// <c>MalformedFileException("The .dfp manifest is not valid JSON")</c>, which is both wrong (the
    /// JSON is valid) and catastrophic (the baked picture, every layer and the recipe are all lost to
    /// an optional colour block). Spec §3.2 promises such a file is "treated as a file with no
    /// persisted colour, not as a failed open", and ReadDevelop's own contract is that losing the
    /// picture to save the recipe is the wrong trade.
    ///
    /// <para>The PRESENCE CONTROL is inside <see cref="ABrokenCameraFileAsync"/>: it opens the
    /// unmutated file first and asserts it comes back as a live <c>RawFileSource</c>, so what the
    /// mutation changes is one member and not the whole outcome.</para>
    /// </summary>
    [Fact]
    public async Task ARawSectionWhoseCameraBlockHasTheWrongType_OpensRatherThanFailing()
    {
        using var h = RawDocumentWith(ACorpusShapedCamera());
        byte[] pictureBefore = DevelopTestHarness.SampleBaseTileOf(h.Document);
        string broken = await ABrokenCameraFileAsync(h, TypeMismatchedCamMul);

        var opened = await h.OpenWithWarningsAsync(broken); // must not throw

        // THE PICTURE, which is the thing the old behaviour lost. Asserted before anything about the
        // recipe, because a document that opens without its pixels would satisfy every warning check
        // below and still be the failure this test exists to catch.
        Assert.Equal(pictureBefore, DevelopTestHarness.SampleBaseTileOf(opened.Document));

        // The block is unparseable, so it means what an unusable one means: this file has no colour.
        // The fixture's raw path does not exist, so the fallback cannot supply one either.
        Assert.Null(opened.Document.CurrentRevision.Develop);
        Assert.Contains(
            opened.Warnings,
            w =>
                w.Kind == ImportWarningKind.DevelopSourceMissing
                && w.Message.Contains("no usable camera colour", StringComparison.Ordinal)
        );

        // And the section rides out on the next save, minus only the block nothing could parse.
        string resaved = h.TempDfpPath();
        await h.SaveAsync(opened.Document, resaved);
        using var kept = JsonDocument.Parse(
            await DevelopTestHarness.ReadManifestDevelopAsync(resaved)
                ?? throw new InvalidOperationException(
                    "the raw develop section was deleted on save"
                )
        );
        var source = kept.RootElement.GetProperty("source");
        Assert.Equal("raw", source.GetProperty("kind").GetString());
        Assert.Equal("C:/photos/IMG_0001.ARW", source.GetProperty("path").GetString());
        Assert.Equal(new string('a', 64), source.GetProperty("sha256").GetString());
        Assert.False(source.TryGetProperty("camera", out _));
    }

    private const string WrongLengthRgbCam =
        "\"rgbCam\":[1.7,-0.7,0.05,0,-0.2,1.5,-0.3,0,0.02,-0.4,1.4]";
    private const string NonFiniteCamMul = "\"camMul\":[1e39,1,1.4,0]";
    private const string TypeMismatchedCamMul = "\"camMul\":\"not an array\"";

    /// <summary>Saves the harness's raw document, then writes a copy whose develop section has one
    /// camera array replaced. The unmutated file is opened first as a PRESENCE CONTROL, so a reader
    /// that never rebuilds a raw source at all cannot pass the callers by accident.</summary>
    private static async Task<string> ABrokenCameraFileAsync(
        DevelopTestHarness h,
        string replacement
    )
    {
        string good = h.TempDfpPath();
        await h.SaveAsync(good);
        // Copied before either file is opened, so no reader holds a handle on the source of the copy.
        string broken = h.TempDfpPath();
        File.Copy(good, broken);

        Assert.IsType<RawFileSource>((await h.OpenAsync(good)).CurrentRevision.Develop?.Source);

        string section =
            await DevelopTestHarness.ReadManifestDevelopAsync(good)
            ?? throw new InvalidOperationException("no develop section was written");
        string member = replacement[..replacement.IndexOf(':', StringComparison.Ordinal)];
        string mutated = Regex.Replace(
            section,
            Regex.Escape(member) + @":\[[^\]]*\]",
            replacement.Replace("$", "$$", StringComparison.Ordinal),
            RegexOptions.None,
            TimeSpan.FromSeconds(5)
        );
        Assert.NotEqual(section, mutated);

        await DevelopTestHarness.SetManifestDevelopAsync(broken, mutated);
        return broken;
    }

    // ---- the v0.20-v0.22 fallback: no persisted camera at all (Task 4) ----------------------------

    /// <summary>
    /// Reshapes a freshly saved raw develop section into the exact shape every file written before
    /// v0.23 carries: a real, valid embeddedSurfaceId and pixels, the source's path and hash pointed
    /// at <paramref name="rawPath"/> / <paramref name="sha256"/>, and NO persisted camera at all --
    /// Camera is a v0.23 addition (Task 2), so nothing older ever wrote one.
    /// </summary>
    private static async Task<string> APreV023RawFileAsync(
        DevelopTestHarness h,
        string rawPath,
        string sha256
    )
    {
        string good = h.TempDfpPath();
        await h.SaveAsync(good);
        // PRESENCE CONTROL: unmutated, this file opens with a live raw source carrying a persisted
        // camera, so the mutation below is shown to remove exactly that one member.
        Assert.IsType<RawFileSource>((await h.OpenAsync(good)).CurrentRevision.Develop?.Source);

        using var section = JsonDocument.Parse(
            await DevelopTestHarness.ReadManifestDevelopAsync(good)
                ?? throw new InvalidOperationException("no develop section was written")
        );
        var root = section.RootElement;
        int surfaceId = root.GetProperty("source").GetProperty("embeddedSurfaceId").GetInt32();
        string developJson = $$"""
            {"parameters":{{root.GetProperty("parameters").GetRawText()}},
             "source":{"kind":"raw","path":{{JsonSerializer.Serialize(rawPath)}},
                       "sha256":{{JsonSerializer.Serialize(sha256)}},
                       "embeddedSurfaceId":{{surfaceId}} },
             "baseLayerId":{{root.GetProperty("baseLayerId").GetInt32()}},
             "schemaVersion":{{root.GetProperty("schemaVersion").GetInt32()}} }
            """;

        string target = h.TempDfpPath();
        File.Copy(good, target);
        await DevelopTestHarness.SetManifestDevelopAsync(target, developJson);
        return target;
    }

    [Fact]
    public async Task ARawSectionWithNoPersistedCamera_ReconstructsFromAReadableRawFile()
    {
        using var h = RawDocumentWith(ACorpusShapedCamera());
        byte[] corpusBytes = RawTestCorpus.SonyArw();
        string corpusPath = RawTestCorpus.SonyArwPath();
        string corpusHash = Convert.ToHexStringLower(SHA256.HashData(corpusBytes));
        string path = await APreV023RawFileAsync(h, corpusPath, corpusHash);

        var opened = await h.OpenWithWarningsAsync(path);

        var develop = opened.Document.CurrentRevision.Develop;
        // PRESENCE CONTROL FIRST: without this a null Develop would satisfy nothing below and the
        // test would read as "no exception thrown".
        Assert.NotNull(develop);
        var raw = Assert.IsType<RawFileSource>(develop.Source);
        var expected = RawTestCorpus.Camera;
        Assert.Equal(expected.CamMul, raw.Camera.CamMul);
        Assert.Equal(expected.PreMul, raw.Camera.PreMul);
        Assert.Equal(expected.RgbCam, raw.Camera.RgbCam);
        Assert.Equal(expected.Make, raw.Camera.Make);
        Assert.Equal(expected.Model, raw.Camera.Model);

        // THE REGRESSION Task 3 reported: a v0.20-v0.22 raw file whose raw is still reachable must
        // open exactly as silently as it did before the raw arm existed. The presence control for
        // this absence is ARawSectionWithNoPersistedCamera_AndAMissingRawFile_WarnsAndPreservesTheSection
        // below, which takes the identical fixture minus a reachable raw file and DOES warn -- so this
        // absence is the fallback succeeding, not the warning check having been deleted.
        Assert.Empty(opened.Warnings);

        // And because the write arm persists whatever camera the state now holds, the file upgrades
        // itself on its very next save.
        string resaved = h.TempDfpPath();
        await h.SaveAsync(opened.Document, resaved);
        using var kept = JsonDocument.Parse(
            await DevelopTestHarness.ReadManifestDevelopAsync(resaved)
                ?? throw new InvalidOperationException(
                    "the raw develop section was deleted on save"
                )
        );
        Assert.True(kept.RootElement.GetProperty("source").TryGetProperty("camera", out _));
    }

    [Fact]
    public async Task ARawSectionWithNoPersistedCamera_AndNoDecoder_TakesTheUnusableCameraExit()
    {
        using var h = RawDocumentWith(
            ACorpusShapedCamera(),
            withRawDecoder: false,
            "C:/photos/IMG_0001.ARW",
            new string('a', 64)
        );
        byte[] corpusBytes = RawTestCorpus.SonyArw();
        string corpusPath = RawTestCorpus.SonyArwPath();
        string corpusHash = Convert.ToHexStringLower(SHA256.HashData(corpusBytes));
        string path = await APreV023RawFileAsync(h, corpusPath, corpusHash);

        var opened = await h.OpenWithWarningsAsync(path);

        // ARawSectionWithNoPersistedCamera_ReconstructsFromAReadableRawFile is the presence control:
        // the same readable raw file rebuilds there, so this exit is the missing decoder's.
        Assert.Null(opened.Document.CurrentRevision.Develop);
        Assert.Contains(
            opened.Warnings,
            w => w.Message.Contains("no usable camera colour", StringComparison.Ordinal)
        );
    }

    [Fact]
    public async Task ARawSectionWithAPersistedCamera_AndNoDecoder_OpensAsWithOne()
    {
        using var h = RawDocumentWith(
            ACorpusShapedCamera(),
            withRawDecoder: false,
            RawTestCorpus.SonyArwPath(),
            Convert.ToHexStringLower(SHA256.HashData(RawTestCorpus.SonyArw()))
        );
        string path = h.TempDfpPath();
        await h.SaveAsync(path);

        var opened = await h.OpenWithWarningsAsync(path);

        var develop = opened.Document.CurrentRevision.Develop;
        Assert.NotNull(develop);
        Assert.Equal(
            ACorpusShapedCamera().Model,
            Assert.IsType<RawFileSource>(develop.Source).Camera.Model
        );
        Assert.Empty(opened.Warnings);
    }

    [Fact]
    public async Task ARawSectionWithNoPersistedCamera_AndAMissingRawFile_WarnsAndPreservesTheSection()
    {
        using var h = RawDocumentWith(ACorpusShapedCamera());
        string missingPath = Path.Combine(Path.GetTempPath(), $"df-missing-{Guid.NewGuid():N}.arw");
        string path = await APreV023RawFileAsync(h, missingPath, new string('a', 64));

        var opened = await h.OpenWithWarningsAsync(path);

        // PRESENCE CONTROL for the warning assertion below is
        // ARawSectionWithNoPersistedCamera_ReconstructsFromAReadableRawFile, whose otherwise-identical
        // fixture stays silent -- so this warning is the missing file being noticed, not a check that
        // always fires.
        Assert.Null(opened.Document.CurrentRevision.Develop);
        Assert.Contains(
            opened.Warnings,
            w =>
                w.Kind == ImportWarningKind.DevelopSourceMissing
                && w.Message.Contains("no usable camera colour", StringComparison.Ordinal)
        );

        // The property v0.22 shipped and this release must not regress: the section survives.
        string resaved = h.TempDfpPath();
        await h.SaveAsync(opened.Document, resaved);
        using var kept = JsonDocument.Parse(
            await DevelopTestHarness.ReadManifestDevelopAsync(resaved)
                ?? throw new InvalidOperationException(
                    "the raw develop section was deleted on save"
                )
        );
        var source = kept.RootElement.GetProperty("source");
        Assert.Equal("raw", source.GetProperty("kind").GetString());
        Assert.Equal(missingPath, source.GetProperty("path").GetString());
    }

    /// <summary>
    /// Ruling R17. The fallback must not read colour out of a file the same open has already declared
    /// is not the negative. <c>CamMul</c> is the AS-SHOT white balance and belongs to one exposure, not
    /// to a camera body, so colour taken from a file whose bytes no longer hash to what the section
    /// recorded is wrong data rather than merely unverified data -- and because the write arm persists
    /// whatever the state holds, the next save would bake another photograph's white balance into this
    /// document permanently, with nothing left in the file to detect it by. The trigger is ordinary: a
    /// re-shoot saved under the same name, or a culled and renumbered folder.
    ///
    /// <para>What the mismatch costs is the recipe, which is exactly what v0.22 did for these files, so
    /// nothing regresses.</para>
    ///
    /// <para>The PRESENCE CONTROL is the first half of this test: the same fixture, over the same
    /// corpus file, on the same machine, in the same run, with the hash the file really has, DOES
    /// rebuild. So the absence below is the hash comparison refusing the read, not the fallback having
    /// stopped working.</para>
    /// </summary>
    [Fact]
    public async Task ARawSectionWithNoPersistedCamera_AndAMismatchedHash_DoesNotRebuildFromThatFile()
    {
        using var h = RawDocumentWith(ACorpusShapedCamera());
        string corpusPath = RawTestCorpus.SonyArwPath();
        string realHash = Convert.ToHexStringLower(SHA256.HashData(RawTestCorpus.SonyArw()));

        // PRESENCE CONTROL.
        var matching = await h.OpenWithWarningsAsync(
            await APreV023RawFileAsync(h, corpusPath, realHash)
        );
        var rebuilt = matching.Document.CurrentRevision.Develop;
        Assert.NotNull(rebuilt);
        Assert.Equal("ILCE-6400", Assert.IsType<RawFileSource>(rebuilt.Source).Camera.Model);

        // The identical fixture, pointed at the identical file, with a hash it does not have.
        string wrongHash = new string('b', 64);
        Assert.NotEqual(realHash, wrongHash);
        var opened = await h.OpenWithWarningsAsync(
            await APreV023RawFileAsync(h, corpusPath, wrongHash)
        );

        Assert.Null(opened.Document.CurrentRevision.Develop);
        Assert.Contains(
            opened.Warnings,
            w =>
                w.Kind == ImportWarningKind.DevelopSourceMissing
                && w.Message.Contains("no usable camera colour", StringComparison.Ordinal)
        );

        // The give-up path, in full: the section survives, hash included, so the document still
        // declares which negative it was developed from and a later relink can still recover it.
        string resaved = h.TempDfpPath();
        await h.SaveAsync(opened.Document, resaved);
        using var kept = JsonDocument.Parse(
            await DevelopTestHarness.ReadManifestDevelopAsync(resaved)
                ?? throw new InvalidOperationException(
                    "the raw develop section was deleted on save"
                )
        );
        var source = kept.RootElement.GetProperty("source");
        Assert.Equal("raw", source.GetProperty("kind").GetString());
        Assert.Equal(corpusPath, source.GetProperty("path").GetString());
        Assert.Equal(wrongHash, source.GetProperty("sha256").GetString());
    }

    [Fact]
    public async Task ARawSectionWithNoPersistedCamera_AndACorruptRawFile_TakesTheGiveUpPathWithoutThrowing()
    {
        using var h = RawDocumentWith(ACorpusShapedCamera());
        string corruptPath = Path.Combine(Path.GetTempPath(), $"df-corrupt-{Guid.NewGuid():N}.arw");
        // The same shape RawDecodeTests.GarbageBytes_AreRefusedAsATypedRawFailure pins as a typed
        // LibRaw failure rather than a native crash: large enough and uniform enough that LibRaw
        // refuses it outright.
        byte[] garbage = new byte[4096];
        Array.Fill(garbage, (byte)0x7F);
        File.WriteAllBytes(corruptPath, garbage);
        try
        {
            string corruptHash = Convert.ToHexStringLower(SHA256.HashData(garbage));
            string path = await APreV023RawFileAsync(h, corruptPath, corruptHash);

            var opened = await h.OpenWithWarningsAsync(path); // must not throw

            Assert.Null(opened.Document.CurrentRevision.Develop);
            Assert.Contains(
                opened.Warnings,
                w =>
                    w.Kind == ImportWarningKind.DevelopSourceMissing
                    && w.Message.Contains("no usable camera colour", StringComparison.Ordinal)
            );

            // Preserved here too -- the property v0.22 shipped and this release must not regress.
            string resaved = h.TempDfpPath();
            await h.SaveAsync(opened.Document, resaved);
            using var kept = JsonDocument.Parse(
                await DevelopTestHarness.ReadManifestDevelopAsync(resaved)
                    ?? throw new InvalidOperationException(
                        "the raw develop section was deleted on save"
                    )
            );
            Assert.Equal(
                "raw",
                kept.RootElement.GetProperty("source").GetProperty("kind").GetString()
            );
        }
        finally
        {
            File.Delete(corruptPath);
        }
    }

    /// <summary>
    /// Task 3's surface gate (EmbeddedSurfaceId absent or unresolvable) runs BEFORE the isRaw branch
    /// and this task's camera fallback -- verified here rather than assumed, because a raw document
    /// reopened and re-saved by v0.20-v0.22 has that id blanked on the way out (MapDevelop's own
    /// comment explains why: a stale id could silently rebind to an unrelated layer added since), so
    /// such a file must give up regardless of whether its raw is reachable. The fixture points at the
    /// real, readable corpus file specifically so a regression that let the fallback run first would
    /// have every chance to succeed and paper over the missing surface -- and must not get the chance.
    /// </summary>
    [Fact]
    public async Task ARawSectionWithNoEmbeddedSurfaceId_GivesUpEvenWithAReadableRawFile()
    {
        using var h = DevelopTestHarness.SingleLayerDocument(512, 512);
        string path = h.TempDfpPath();
        await h.SaveAsync(path);
        string corpusPath = RawTestCorpus.SonyArwPath();
        await DevelopTestHarness.SetManifestDevelopAsync(
            path,
            $$"""
            {"parameters":{"tone":{"exposureEv":0.5} },
             "source":{"kind":"raw","path":{{JsonSerializer.Serialize(corpusPath)}} },
             "baseLayerId":1,"schemaVersion":1}
            """
        );

        var opened = await h.OpenWithWarningsAsync(path);

        Assert.Null(opened.Document.CurrentRevision.Develop);
        // Matched on the REASON: the surface gate's own message, not the camera fallback's, so a
        // regression that reordered the two gates would be caught rather than papered over by a
        // kind-only match both gates satisfy.
        Assert.Contains(
            opened.Warnings,
            w =>
                w.Kind == ImportWarningKind.DevelopSourceMissing
                && w.Message.Contains("develop source is not in the file", StringComparison.Ordinal)
        );

        // Preserved here too -- the property v0.22 shipped and this release must not regress.
        string resaved = h.TempDfpPath();
        await h.SaveAsync(opened.Document, resaved);
        using var kept = JsonDocument.Parse(
            await DevelopTestHarness.ReadManifestDevelopAsync(resaved)
                ?? throw new InvalidOperationException(
                    "the raw develop section was deleted on save"
                )
        );
        Assert.Equal("raw", kept.RootElement.GetProperty("source").GetProperty("kind").GetString());
    }

    [Fact]
    public async Task ReEnteringDevelopAfterReopen_StartsFromTheSavedParameters()
    {
        using var h = DevelopTestHarness.SingleLayerDocument(512, 512);
        await h.CommitDevelopAsync(Sample);
        string path = h.TempDfpPath();
        await h.SaveAsync(path);

        var reopened = await h.OpenAsync(path);
        await using var session = await reopened.BeginDevelopAsync(
            TestContext.Current.CancellationToken
        );
        Assert.Equal(Sample, reopened.CurrentRevision.Develop!.Parameters);
    }

    [Fact]
    public async Task ADocumentWithNoDevelopState_WritesNoDevelopSection()
    {
        using var h = DevelopTestHarness.SingleLayerDocument(512, 512);
        string path = h.TempDfpPath();
        await h.SaveAsync(path);
        Assert.Null(await DevelopTestHarness.ReadManifestDevelopAsync(path));
    }

    [Fact]
    public async Task AnUnknownFieldInTheDevelopSection_SurvivesARoundTrip()
    {
        // Doc 10's tolerance rule is what makes v0.21's Detail and Vignette groups additive.
        using var h = DevelopTestHarness.SingleLayerDocument(512, 512);
        await h.CommitDevelopAsync(Sample);
        string path = h.TempDfpPath();
        await h.SaveAsync(path);
        await DevelopTestHarness.InjectUnknownDevelopFieldAsync(path, "futureGroup", "42");

        var reopened = await h.OpenAsync(path);
        string resaved = h.TempDfpPath();
        await h.SaveAsync(reopened, resaved);

        // Where it landed is the claim, not merely that the token is somewhere in the file: a member that
        // migrated to the section root would still satisfy a whole-manifest grep while having lost the
        // grouping a later version's reader will look it up by.
        using var section = JsonDocument.Parse(
            await DevelopTestHarness.ReadManifestDevelopAsync(resaved)
                ?? throw new InvalidOperationException(
                    "the resaved file carries no develop section"
                )
        );
        Assert.True(
            section
                .RootElement.GetProperty("parameters")
                .TryGetProperty("futureGroup", out var carried)
        );
        Assert.Equal(42, carried.GetInt32());
    }

    [Fact]
    public async Task AnUnresolvableDevelopSource_WarnsAndStillOpens()
    {
        // Spec: a develop section pointing at a surface the container does not carry is a WARNING, not a
        // failed open -- the document is fully readable from its baked base layer either way.
        using var h = DevelopTestHarness.SingleLayerDocument(512, 512);
        await h.CommitDevelopAsync(Sample);
        string path = h.TempDfpPath();
        await h.SaveAsync(path);
        await DevelopTestHarness.RewriteManifestAsync(
            path,
            manifest =>
                Regex.Replace(manifest, "\"embeddedSurfaceId\":\\d+", "\"embeddedSurfaceId\":9999")
        );

        var result = await h.OpenWithWarningsAsync(path);
        Assert.Contains(result.Warnings, w => w.Kind == ImportWarningKind.DevelopSourceMissing);
        Assert.Null(result.Document.CurrentRevision.Develop);
        Assert.Equal(512, result.Document.CurrentRevision.CanvasSize.Width);
    }

    [Fact]
    public async Task AReloadedDocument_DoesNotWarnOnAnOrdinaryReDevelop()
    {
        // The false positive: open a developed file, change a slider, commit. Nothing was edited
        // outside Develop, so nothing is being discarded and the user must not be told otherwise.
        using var h = DevelopTestHarness.SingleLayerDocument(512, 512);
        await h.CommitDevelopAsync(Sample);
        string path = h.TempDfpPath();
        await h.SaveAsync(path);

        var reopened = await h.OpenAsync(path);
        // Without this the guard cannot tell "the develop state loaded and the token was re-established"
        // from "the section was ignored entirely", because BeginDevelopAsync would then re-seed from the
        // base layer and the reference check would pass for the wrong reason.
        Assert.NotNull(reopened.CurrentRevision.Develop);
        Assert.Equal(Sample, reopened.CurrentRevision.Develop!.Parameters);

        byte[] beforeTheCommit = DevelopTestHarness.SampleBaseTileOf(reopened);
        var result = await DevelopTestHarness.CommitDevelopOnAsync(reopened, Brighter);

        // The commit has to have MOVED pixels, or the warning could not fire whatever the loader did
        // and this guard would pass on any implementation at all.
        Assert.NotEqual(beforeTheCommit, DevelopTestHarness.SampleBaseTileOf(reopened));
        Assert.DoesNotContain(
            result.Warnings,
            w => w.Code == DevelopWarning.BaseLayerEditsDiscarded
        );
    }

    [Fact]
    public async Task AReloadedDocument_StillWarnsAboutEditsMadeBeforeTheSave()
    {
        // The false negative, which is the one that loses work: develop, commit, paint on the base
        // layer, SAVE, reopen, commit again. The stroke is still discarded, so the warning must fire.
        using var h = DevelopTestHarness.SingleLayerDocument(512, 512);
        await h.CommitDevelopAsync(Sample);
        await h.PaintOnTheBaseLayerAsync();
        string path = h.TempDfpPath();
        await h.SaveAsync(path);

        var reopened = await h.OpenAsync(path);
        var result = await DevelopTestHarness.CommitDevelopOnAsync(reopened, Brighter);

        Assert.Contains(result.Warnings, w => w.Code == DevelopWarning.BaseLayerEditsDiscarded);
    }

    [Fact]
    public async Task DevelopEnteredButNeverCommitted_DoesNotWarnAfterAReload()
    {
        // The third direction the two above do not cover: entering Develop and scrubbing publishes
        // parameters without committing, so the base layer still holds the pristine capture. Saving
        // there and coming back must not accuse the first commit of discarding anything.
        using var h = DevelopTestHarness.SingleLayerDocument(512, 512);
        string path = h.TempDfpPath();
        // Saved from INSIDE the scrub, which is the real gesture: a slider is live and the user saves.
        // Leaving the session first would roll the parameters back to the seeded defaults and there
        // would be nothing scrubbed left to assert.
        await using (
            var session = await h.Document.BeginDevelopAsync(TestContext.Current.CancellationToken)
        )
        {
            await session.UpdateAsync(Sample, TestContext.Current.CancellationToken);
            await h.SaveAsync(path);
        }

        var reopened = await h.OpenAsync(path);
        Assert.NotNull(reopened.CurrentRevision.Develop);
        // The scrubbed parameters came back, so the quiet commit below is a loaded state staying quiet
        // rather than an ignored section being re-seeded from scratch.
        Assert.Equal(Sample, reopened.CurrentRevision.Develop!.Parameters);

        var result = await DevelopTestHarness.CommitDevelopOnAsync(reopened, Brighter);
        Assert.DoesNotContain(
            result.Warnings,
            w => w.Code == DevelopWarning.BaseLayerEditsDiscarded
        );
    }

    // ---- the base-edit warning survives a reopen for a raw source too (v0.23, Task 7) -------------

    // Task 3 made the raw arm resolve its pixels through the same tiles.Resolve call the embedded arm
    // uses (DfpDocumentSerializer.ReadDevelop), so ITileResolver hands back the identical TileSurface
    // object for the base layer and the develop source whenever they share a surface id. That identity
    // is what CommitDevelopCommand's reference check (around lines 116-120) relies on to stay quiet. A
    // decode-based raw arm -- the shape this release's first design took -- would build its own surface
    // instead and break that identity; the two tests below are what would catch it coming back.

    [Fact]
    public async Task ARawDocument_DevelopEnteredButNeverCommitted_DoesNotWarnAfterAReload()
    {
        // Raw counterpart of DevelopEnteredButNeverCommitted_DoesNotWarnAfterAReload, same idiom.
        using var h = RawDocumentWith(ACorpusShapedCamera());
        string path = h.TempDfpPath();
        // Saved from INSIDE the scrub, which is the real gesture: a slider is live and the user saves.
        // Leaving the session first would roll the parameters back to the seeded defaults and there
        // would be nothing scrubbed left to assert.
        await using (
            var session = await h.Document.BeginDevelopAsync(TestContext.Current.CancellationToken)
        )
        {
            await session.UpdateAsync(Sample, TestContext.Current.CancellationToken);
            await h.SaveAsync(path);
        }

        var reopened = await h.OpenAsync(path);
        Assert.NotNull(reopened.CurrentRevision.Develop);
        Assert.IsType<RawFileSource>(reopened.CurrentRevision.Develop!.Source);
        // The scrubbed parameters came back, so the quiet commit below is a loaded state staying quiet
        // rather than an ignored section being re-seeded from scratch.
        Assert.Equal(Sample, reopened.CurrentRevision.Develop!.Parameters);

        var result = await DevelopTestHarness.CommitDevelopOnAsync(reopened, Brighter);
        Assert.DoesNotContain(
            result.Warnings,
            w => w.Code == DevelopWarning.BaseLayerEditsDiscarded
        );
    }

    /// <summary>
    /// The presence control for the test above: without this, "does not warn" could pass simply because
    /// the warning never fires at all in this reopen shape, whatever CommitDevelopCommand's reference
    /// check did. Same setup -- develop entered but never committed, saved mid-scrub -- except the base
    /// layer is edited AFTER the reopen, which must break the reference equality the quiet path rests on.
    /// </summary>
    [Fact]
    public async Task ARawDocument_BaseLayerPaintedOnAfterAReload_WarnsOnTheNextCommit()
    {
        using var h = RawDocumentWith(ACorpusShapedCamera());
        string path = h.TempDfpPath();
        await using (
            var session = await h.Document.BeginDevelopAsync(TestContext.Current.CancellationToken)
        )
        {
            await session.UpdateAsync(Sample, TestContext.Current.CancellationToken);
            await h.SaveAsync(path);
        }

        var reopened = await h.OpenAsync(path);
        Assert.NotNull(reopened.CurrentRevision.Develop);
        Assert.IsType<RawFileSource>(reopened.CurrentRevision.Develop!.Source);

        byte[] beforeThePaint = DevelopTestHarness.SampleBaseTileOf(reopened);
        await PaintTheReopenedBaseLayerAsync(reopened);
        // The paint has to have actually moved pixels, or a warning here could not tell "painted" from
        // "untouched" and this guard would pass whatever the reference check did.
        Assert.NotEqual(beforeThePaint, DevelopTestHarness.SampleBaseTileOf(reopened));

        var result = await DevelopTestHarness.CommitDevelopOnAsync(reopened, Brighter);
        Assert.Contains(result.Warnings, w => w.Code == DevelopWarning.BaseLayerEditsDiscarded);
    }

    /// <summary>
    /// Paints a document's base layer through the shipped command path, exactly like
    /// <see cref="DevelopTestHarness.PaintOnTheBaseLayerAsync"/> -- which only reaches the harness's OWN
    /// document -- for a document this suite reopened instead.
    /// </summary>
    private static async Task PaintTheReopenedBaseLayerAsync(Document document)
    {
        var baseLayerId = document.CurrentRevision.Root.Children[0].Id;
        var result = await document.ExecuteAsync(
            new PaintReopenedBaseLayerCommand(baseLayerId),
            ct: TestContext.Current.CancellationToken
        );
        Assert.True(result.Succeeded, result.Failure?.Message ?? "the paint stand-in failed");
    }

    // ---- forward compatibility on the WRITE side -------------------------------------------------

    // A develop section this build cannot materialise must come back out of the next save byte for byte.
    // Deleting it would destroy the only copy of a newer version's develop recipe -- for a raw source,
    // the link to the negative itself -- and the drop would be silent.

    /// <summary>Saves the harness's raw document, then splices <paramref name="rawJson"/> into its
    /// develop section as a sibling of "parameters": the member a NEWER build wrote and this one has
    /// no property for.</summary>
    private static async Task<string> ARawFileWithAnUnknownSectionMemberAsync(
        DevelopTestHarness h,
        string name,
        string rawJson
    )
    {
        string path = h.TempDfpPath();
        await h.SaveAsync(path);
        string section =
            await DevelopTestHarness.ReadManifestDevelopAsync(path)
            ?? throw new InvalidOperationException("no develop section was written");
        Assert.StartsWith("{", section, StringComparison.Ordinal);
        await DevelopTestHarness.SetManifestDevelopAsync(
            path,
            $"{{\"{name}\":{rawJson},{section[1..]}"
        );
        return path;
    }

    /// <summary>
    /// Renamed and re-fixtured in v0.23. Under its old name this method claimed a raw develop section
    /// survived an open and a save, while what it actually asserted was <c>Develop</c> coming back
    /// NULL: its hand-written fixture carried no <c>embeddedSurfaceId</c>, so it stopped at Task 3's
    /// surface gate and never reached reconstruction at all. That give-up arm has its own test now
    /// (<see cref="ARawSectionWithNoEmbeddedSurfaceId_GivesUpEvenWithAReadableRawFile"/>), so this one
    /// takes a REAL saved raw document instead and pins the two claims its name always implied: the
    /// section is rebuilt into a live raw source on the way in, and a member of it this build does not
    /// own still rides back out on the next save.
    /// </summary>
    [Fact]
    public async Task ARawDevelopSection_IsRebuiltOnOpen_AndKeepsAnUnknownMember()
    {
        using var h = RawDocumentWith(ACorpusShapedCamera());
        string path = await ARawFileWithAnUnknownSectionMemberAsync(h, "futureField", "7");

        var opened = await h.OpenWithWarningsAsync(path);

        // PRESENCE CONTROL FIRST: the section really was materialised, so the survival assertion below
        // is a live document re-emitting a member it kept, not an unreadable section copied through.
        var develop = opened.Document.CurrentRevision.Develop;
        Assert.NotNull(develop);
        var raw = Assert.IsType<RawFileSource>(develop.Source);
        Assert.Equal("C:/photos/IMG_0001.ARW", raw.Path);
        Assert.Equal(new string('a', 64), raw.Sha256);

        string resaved = h.TempDfpPath();
        await h.SaveAsync(opened.Document, resaved);
        using var section = JsonDocument.Parse(
            await DevelopTestHarness.ReadManifestDevelopAsync(resaved)
                ?? throw new InvalidOperationException(
                    "the raw develop section was deleted on save"
                )
        );
        var source = section.RootElement.GetProperty("source");
        Assert.Equal("raw", source.GetProperty("kind").GetString());
        Assert.Equal("C:/photos/IMG_0001.ARW", source.GetProperty("path").GetString());
        Assert.Equal(new string('a', 64), source.GetProperty("sha256").GetString());
        Assert.Equal(7, section.RootElement.GetProperty("futureField").GetInt32());
    }

    // ---- what reconstruction must CARRY, beyond the parameters (v0.23, Task 6) --------------------

    /// <summary>
    /// <c>PersistedSection</c> is not decoration on a reconstructed state: it is the only copy of the
    /// members a NEWER build wrote, and <c>MapDevelopParameters</c> splices them back in from it on the
    /// next save. Dropping it from the raw arm's reconstruction is therefore silent data loss, and this
    /// is the assertion that sees it -- deliberately NOT an <c>IsFirstDevelopEntry</c> check, which
    /// <c>CommittedPixelsHash</c> alone already satisfies on any committed document and which would
    /// consequently pass with <c>PersistedSection</c> dropped entirely.
    /// </summary>
    [Fact]
    public async Task AReconstructedRawState_KeepsTheSectionThatCarriesANewerBuildsParameter()
    {
        using var h = RawDocumentWith(ACorpusShapedCamera());
        string path = h.TempDfpPath();
        await h.SaveAsync(path);
        await DevelopTestHarness.InjectUnknownDevelopFieldAsync(path, "futureGroup", "42");

        var reopened = await h.OpenAsync(path);

        // PRESENCE CONTROL: the state was genuinely rebuilt through the raw arm and DOES hold the
        // section, so what the resave below carries is a reconstructed state's own memory.
        var develop = reopened.CurrentRevision.Develop;
        Assert.NotNull(develop);
        Assert.IsType<RawFileSource>(develop.Source);
        Assert.NotNull(develop.PersistedSection);

        string resaved = h.TempDfpPath();
        await h.SaveAsync(reopened, resaved);
        using var section = JsonDocument.Parse(
            await DevelopTestHarness.ReadManifestDevelopAsync(resaved)
                ?? throw new InvalidOperationException(
                    "the raw develop section was deleted on save"
                )
        );
        Assert.True(
            section
                .RootElement.GetProperty("parameters")
                .TryGetProperty("futureGroup", out var carried)
        );
        Assert.Equal(42, carried.GetInt32());
    }

    /// <summary>
    /// Spec §3.5's auto-select may only fire on a FIRST entry into Develop, and this is the one shape
    /// where a reopened document could still look like one: a raw document saved from inside the scrub
    /// and never committed has a null <c>CommittedPixelsHash</c>, so <c>PersistedSection</c> is the
    /// only thing standing between it and having its stored profile choice overridden on open. On a
    /// committed document the hash answers first and this test would pass however reconstruction
    /// behaved.
    /// </summary>
    [Fact]
    public async Task AnUncommittedRawDocument_ComesBackPastTheFirstEntryGate()
    {
        var chosen = DevelopParameters.Defaults with
        {
            CameraProfileId = new string('c', 64),
            CameraProfileBytes = 8192,
        };

        using var h = RawDocumentWith(ACorpusShapedCamera());
        string path = h.TempDfpPath();
        await using (
            var session = await h.Document.BeginDevelopAsync(TestContext.Current.CancellationToken)
        )
        {
            await session.UpdateAsync(chosen, TestContext.Current.CancellationToken);
            // PRESENCE CONTROL: in memory, before any save, this state IS a first entry -- so the
            // assertion after the reopen is the gate closing, not a gate that was never open.
            Assert.True(h.Document.CurrentRevision.Develop!.IsFirstDevelopEntry);
            await h.SaveAsync(path);
        }

        var reopened = await h.OpenAsync(path);
        var develop = reopened.CurrentRevision.Develop;
        Assert.NotNull(develop);
        Assert.IsType<RawFileSource>(develop.Source);
        // Never committed, so the hash cannot be what closes the gate below.
        Assert.Null(develop.CommittedPixelsHash);
        Assert.False(develop.IsFirstDevelopEntry);
        Assert.Equal(new string('c', 64), develop.Parameters.CameraProfileId);
        Assert.Equal(8192L, develop.Parameters.CameraProfileBytes);
    }

    /// <summary>
    /// The committed-pixels hash is the durable half of the base-edit warning: lose it through a
    /// reconstruction and the next save writes a file that can no longer tell an untouched base layer
    /// from a painted-on one. Asserted against the MANIFEST of the second save, so it pins the value
    /// making the whole round trip rather than merely existing in memory.
    /// </summary>
    [Fact]
    public async Task TheCommittedPixelsHash_RidesThroughAReopenIntoTheNextSave()
    {
        using var h = RawDocumentWith(ACorpusShapedCamera());
        await h.CommitDevelopAsync(Sample);
        string path = h.TempDfpPath();
        await h.SaveAsync(path);

        using var first = JsonDocument.Parse(
            await DevelopTestHarness.ReadManifestDevelopAsync(path)
                ?? throw new InvalidOperationException("no develop section was written")
        );
        // PRESENCE CONTROL: the commit wrote a hash in the first place, so its absence after the
        // reopen would be reconstruction losing it rather than nothing having been written.
        Assert.True(first.RootElement.TryGetProperty("committedSha256", out var written));
        string hash = written.GetString() ?? throw new InvalidOperationException("null hash");
        Assert.Equal(64, hash.Length);

        var reopened = await h.OpenAsync(path);
        var develop = reopened.CurrentRevision.Develop;
        Assert.NotNull(develop);
        Assert.IsType<RawFileSource>(develop.Source);
        Assert.Equal(hash, develop.CommittedPixelsHash);

        string resaved = h.TempDfpPath();
        await h.SaveAsync(reopened, resaved);
        using var second = JsonDocument.Parse(
            await DevelopTestHarness.ReadManifestDevelopAsync(resaved)
                ?? throw new InvalidOperationException(
                    "the raw develop section was deleted on save"
                )
        );
        Assert.True(second.RootElement.TryGetProperty("committedSha256", out var again));
        Assert.Equal(hash, again.GetString());
    }

    [Fact]
    public async Task AFutureDevelopSchema_IsNotInterpreted_AndSurvivesASave()
    {
        // SchemaVersion says the MEANING of these numbers changed. Running them through this version's
        // semantics would not merely render wrong -- the first commit bakes the misreading into the base
        // layer's pixels, and no undo reaches back across a reopen.
        using var h = DevelopTestHarness.SingleLayerDocument(512, 512);
        await h.CommitDevelopAsync(Sample);
        string path = h.TempDfpPath();
        await h.SaveAsync(path);
        string section =
            await DevelopTestHarness.ReadManifestDevelopAsync(path)
            ?? throw new InvalidOperationException("no develop section was written");
        await DevelopTestHarness.SetManifestDevelopAsync(
            path,
            section.Replace("\"schemaVersion\":1", "\"schemaVersion\":3", StringComparison.Ordinal)
        );

        var opened = await h.OpenWithWarningsAsync(path);
        Assert.Contains(opened.Warnings, w => w.Kind == ImportWarningKind.DevelopSourceMissing);
        Assert.Null(opened.Document.CurrentRevision.Develop);

        string resaved = h.TempDfpPath();
        await h.SaveAsync(opened.Document, resaved);
        using var kept = JsonDocument.Parse(
            await DevelopTestHarness.ReadManifestDevelopAsync(resaved)
                ?? throw new InvalidOperationException(
                    "the future-schema section was deleted on save"
                )
        );
        Assert.Equal(3, kept.RootElement.GetProperty("schemaVersion").GetInt32());
    }

    [Fact]
    public async Task ADevelopSectionWithNoParameters_WarnsAndStillOpens()
    {
        // An absent "parameters" member binds to default(JsonElement) -- ValueKind Undefined -- and both
        // deserializing it and re-serializing the DTO around it throw InvalidOperationException, which is
        // in DfpReader's manifest-data filter. Unguarded, an OPTIONAL section fails the whole open.
        using var h = DevelopTestHarness.SingleLayerDocument(512, 512);
        await h.CommitDevelopAsync(Sample);
        string path = h.TempDfpPath();
        await h.SaveAsync(path);
        using (
            var written = JsonDocument.Parse(
                await DevelopTestHarness.ReadManifestDevelopAsync(path)
                    ?? throw new InvalidOperationException("no develop section was written")
            )
        )
        {
            int surfaceId = written
                .RootElement.GetProperty("source")
                .GetProperty("embeddedSurfaceId")
                .GetInt32();
            await DevelopTestHarness.SetManifestDevelopAsync(
                path,
                $$"""
                {"source":{"kind":"embedded","embeddedSurfaceId":{{surfaceId}}},
                 "baseLayerId":1,"schemaVersion":1}
                """
            );
        }

        var opened = await h.OpenWithWarningsAsync(path);
        // The message, not merely the kind: an absent member is an ordinary shape, and the guard that
        // recognises it as one is what keeps the user from being handed the catch block's opaque
        // "unreadable (Operation is not valid due to the current state of the object.)" instead.
        Assert.Contains(
            opened.Warnings,
            w =>
                w.Kind == ImportWarningKind.DevelopSourceMissing
                && w.Message.Contains("carry no parameters", StringComparison.Ordinal)
        );
        Assert.Null(opened.Document.CurrentRevision.Develop);
        Assert.Equal(512, opened.Document.CurrentRevision.CanvasSize.Width);

        string resaved = h.TempDfpPath();
        await h.SaveAsync(opened.Document, resaved);
        Assert.NotNull(await DevelopTestHarness.ReadManifestDevelopAsync(resaved));
    }

    [Fact]
    public async Task ADevelopSurfaceAtItsRecordedDepth_DoesNotFailTheOpen()
    {
        // Before any commit the capture IS the base layer's surface, so both share one surface-table row.
        // Resolving the develop source at the DOCUMENT's depth while the layer tree resolves the same id
        // at the row's recorded depth asks the resolver for one id at two shapes, which it refuses -- an
        // optional section taking down an open the mandatory data survives.
        using var h = DevelopTestHarness.SingleLayerDocument(512, 512);
        string path = h.TempDfpPath();
        await using (
            var session = await h.Document.BeginDevelopAsync(TestContext.Current.CancellationToken)
        )
        {
            await session.UpdateAsync(Sample, TestContext.Current.CancellationToken);
            await h.SaveAsync(path);
        }
        await DevelopTestHarness.SetDevelopSurfaceAsync(path, "Bgra16", size: null);

        var opened = await h.OpenWithWarningsAsync(path);
        Assert.DoesNotContain(
            opened.Warnings,
            w => w.Kind == ImportWarningKind.DevelopSourceMissing
        );
        Assert.NotNull(opened.Document.CurrentRevision.Develop);
    }

    [Fact]
    public async Task AnUnreadableDevelopSurface_WarnsRatherThanFailingTheOpen()
    {
        // The develop source is the one surface whose loss costs nothing but the recipe, so a
        // malformed-pixel verdict on ITS tiles degrades to a warning instead of failing the open. A row
        // declaring a 256x256 extent for a surface whose tile map carries a 512x512 grid is refused by
        // the resolver, which is the cheapest honest way to reach that verdict.
        using var h = DevelopTestHarness.SingleLayerDocument(512, 512);
        await h.CommitDevelopAsync(Sample);
        string path = h.TempDfpPath();
        await h.SaveAsync(path);
        await DevelopTestHarness.SetDevelopSurfaceAsync(path, formatToken: null, size: 256);

        var opened = await h.OpenWithWarningsAsync(path);
        // Matched on the REASON, not just the kind: DevelopSourceMissing is raised by every give-up
        // exit in ReadDevelop, so a kind-only assertion would be satisfied by any of them and would not
        // notice this one disappearing.
        Assert.Contains(
            opened.Warnings,
            w =>
                w.Kind == ImportWarningKind.DevelopSourceMissing
                && w.Message.Contains("source surface is unreadable", StringComparison.Ordinal)
        );
        Assert.Null(opened.Document.CurrentRevision.Develop);
        Assert.Equal(512, opened.Document.CurrentRevision.CanvasSize.Width);

        // ... and it is still preserved, so the unreadable surface costs the session its recipe, not the
        // file its recipe.
        string resaved = h.TempDfpPath();
        await h.SaveAsync(opened.Document, resaved);
        Assert.NotNull(await DevelopTestHarness.ReadManifestDevelopAsync(resaved));
    }

    // A preserved section names its source by a surface id, and ids are assigned by registration order
    // in the pass that writes them. The surface behind a preserved section is not in the revision and is
    // never re-registered, so carrying its old number forward is a claim the new file does not honour.
    // These two guards own both halves of that: the id is dropped, and it cannot re-bind to something
    // else.

    [Fact]
    public async Task ResavingAPreservedSection_DropsTheSurfaceIdItNoLongerCarries()
    {
        using var h = DevelopTestHarness.SingleLayerDocument(512, 512);
        await h.CommitDevelopAsync(Sample);
        string path = h.TempDfpPath();
        await h.SaveAsync(path);
        await DevelopTestHarness.SetDevelopSurfaceAsync(path, formatToken: null, size: 256);

        var opened = await h.OpenWithWarningsAsync(path);
        Assert.Null(opened.Document.CurrentRevision.Develop);

        string resaved = h.TempDfpPath();
        await h.SaveAsync(opened.Document, resaved);

        using var kept = JsonDocument.Parse(
            await DevelopTestHarness.ReadManifestDevelopAsync(resaved)
                ?? throw new InvalidOperationException("the preserved section was deleted on save")
        );
        // The recipe is still there, which is the whole point of preserving it ...
        Assert.Equal(1, kept.RootElement.GetProperty("schemaVersion").GetInt32());
        Assert.True(kept.RootElement.TryGetProperty("parameters", out _));
        // ... but the pristine PIXELS are not: nothing registered that surface into this container, so
        // the section must not keep pointing at an id this file's numbering never gave it.
        Assert.False(
            kept.RootElement.GetProperty("source").TryGetProperty("embeddedSurfaceId", out _)
        );

        // And the loss is loud rather than silent on the next open.
        var again = await h.OpenWithWarningsAsync(resaved);
        Assert.Contains(again.Warnings, w => w.Kind == ImportWarningKind.DevelopSourceMissing);
        Assert.Null(again.Document.CurrentRevision.Develop);
    }

    [Fact]
    public async Task APreservedSection_DoesNotRebindToALayerAddedSince()
    {
        using var h = DevelopTestHarness.SingleLayerDocument(512, 512);
        await h.CommitDevelopAsync(Sample);
        string path = h.TempDfpPath();
        await h.SaveAsync(path);
        int staleId;
        using (
            var written = JsonDocument.Parse(
                await DevelopTestHarness.ReadManifestDevelopAsync(path)
                    ?? throw new InvalidOperationException("no develop section was written")
            )
        )
            staleId = written
                .RootElement.GetProperty("source")
                .GetProperty("embeddedSurfaceId")
                .GetInt32();
        await DevelopTestHarness.SetDevelopSurfaceAsync(path, formatToken: null, size: 256);

        var opened = await h.OpenWithWarningsAsync(path);
        Assert.Null(opened.Document.CurrentRevision.Develop);
        await DevelopTestHarness.AddEmptyLayerOnAsync(opened.Document, "Added");
        string resaved = h.TempDfpPath();
        await h.SaveAsync(opened.Document, resaved);

        // The collision is this guard's precondition, so it is asserted rather than assumed: the layer
        // added above takes the very id the old file had given the develop capture. If registration
        // order ever changes so these differ, this is what says the guard stopped testing anything.
        using (var doc = JsonDocument.Parse(await DevelopTestHarness.ReadRawManifestAsync(resaved)))
        {
            var children = doc.RootElement.GetProperty("root").GetProperty("children");
            Assert.Equal(2, children.GetArrayLength());
            Assert.Equal(staleId, children[1].GetProperty("surfaceId").GetInt32());
        }

        var again = await h.OpenWithWarningsAsync(resaved);
        // Asserted before the warning below so a regression names the real fault -- a develop state was
        // built -- rather than the absence of the warning that should have replaced it.
        // With the id carried forward verbatim this is NOT null: that id resolves to the layer added
        // above, at the right size and the right format, and becomes the develop source -- the wrong
        // picture, silently, with no warning. VerifyCommittedPixels does not catch it either, because
        // the base layer was never touched and still hashes to its recorded digest.
        Assert.Null(again.Document.CurrentRevision.Develop);
        Assert.Contains(again.Warnings, w => w.Kind == ImportWarningKind.DevelopSourceMissing);
    }

    // A temporary profile directory holding the one corpus profile, laid out the way Adobe does, so a
    // store can be scanned against it without touching the machine's own %ProgramData%.
    private static (
        CameraProfileStore Store,
        string Sha256,
        long Bytes,
        string Root
    ) ScannedCorpus()
    {
        string root = Path.Combine(Path.GetTempPath(), $"df-profiles-{Guid.NewGuid():N}");
        string dir = Path.Combine(root, "Camera", "Sony ILCE-6400");
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, "sony-ilce6400-adobe-standard.dcp");
        File.Copy(DcpTestCorpus.SonyAdobeStandardPath(), path);
        var store = new CameraProfileStore(new[] { root });
        store.Scan();
        byte[] bytes = File.ReadAllBytes(path);
        return (store, Convert.ToHexStringLower(SHA256.HashData(bytes)), bytes.LongLength, root);
    }

    private static DevelopParameters WithProfile(string id, long bytes) =>
        Sample with
        {
            CameraProfileId = id,
            CameraProfileBytes = bytes,
        };

    /// <summary>
    /// The chosen profile's identity survives a save and open, and the develop schema does NOT move:
    /// the member is additive, so an older build reads the rest of this recipe and re-emits this part
    /// untouched. A bumped version would make every file this build writes unreadable to one that
    /// understands the parameters perfectly well.
    /// </summary>
    [Fact]
    public async Task TheProfileIdentity_SurvivesASaveAndOpen_WithNoSchemaBump()
    {
        var (store, sha256, bytes, root) = ScannedCorpus();
        try
        {
            using var h = DevelopTestHarness.SingleLayerDocument(512, 512);
            h.Engine.CameraProfiles = store;
            await h.CommitDevelopAsync(WithProfile(sha256, bytes));
            string path = h.TempDfpPath();
            await h.SaveAsync(path);

            var reopened = await h.OpenWithWarningsAsync(path);

            Assert.Equal(
                sha256,
                reopened.Document.CurrentRevision.Develop!.Parameters.CameraProfileId
            );
            using var section = JsonDocument.Parse(
                await DevelopTestHarness.ReadManifestDevelopAsync(path)
                    ?? throw new InvalidOperationException("no develop section was written")
            );
            Assert.Equal(1, section.RootElement.GetProperty("schemaVersion").GetInt32());
            // PRESENCE CONTROL for the missing-profile test below: the profile IS on this machine, so
            // nothing warns. Without this the warning there could fire for every document alike.
            Assert.DoesNotContain(
                reopened.Warnings,
                w => w.Kind == ImportWarningKind.CameraProfileMissing
            );
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// A document whose profile is not on this machine opens, keeps its recipe, and SAYS SO. Silence
    /// here would be the worst outcome available: the picture would render through the camera's own
    /// matrix while the file still claimed a profile, and nothing on screen would distinguish that
    /// from the profile having been honoured.
    /// </summary>
    [Fact]
    public async Task AnAbsentProfile_WarnsByName_AndKeepsTheRecipe()
    {
        var (store, sha256, bytes, root) = ScannedCorpus();
        try
        {
            using var h = DevelopTestHarness.SingleLayerDocument(512, 512);
            h.Engine.CameraProfiles = store;
            await h.CommitDevelopAsync(WithProfile(sha256, bytes));
            string path = h.TempDfpPath();
            await h.SaveAsync(path);

            // The profile goes away between the save and the open -- the other machine, modelled.
            Directory.Delete(root, recursive: true);
            h.Engine.CameraProfiles = new CameraProfileStore(Array.Empty<string>());
            var reopened = await h.OpenWithWarningsAsync(path);

            var warning = Assert.Single(
                reopened.Warnings.Where(w => w.Kind == ImportWarningKind.CameraProfileMissing)
            );
            Assert.Contains(sha256, warning.Message, StringComparison.Ordinal);
            // The recipe is KEPT, not dropped: the document can be reopened on the machine that has
            // the profile and render as it was developed.
            var develop = reopened.Document.CurrentRevision.Develop!;
            Assert.Equal(sha256, develop.Parameters.CameraProfileId);
            Assert.Equal(Sample.Tone.ExposureEv, develop.Parameters.Tone.ExposureEv);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// THE CLEARED PROFILE. Choosing the embedded matrix on a document that was saved with a profile
    /// has to STICK, and the .dfp writer's splice is what nearly stopped it: the develop context omits
    /// nulls, so a cleared identity leaves no member behind, and a splice that read every absent member
    /// as "a newer build wrote this" restored the identity the person had just removed. The persisted
    /// section rides across parameter edits, so this is an ordinary session and not an exotic one --
    /// hence the full save, reopen, clear, save, reopen cycle rather than a single round trip.
    /// </summary>
    [Fact]
    public async Task ClearingTheProfile_SurvivesASaveAndOpen()
    {
        var (store, sha256, bytes, root) = ScannedCorpus();
        try
        {
            using var h = DevelopTestHarness.SingleLayerDocument(512, 512);
            h.Engine.CameraProfiles = store;
            await h.CommitDevelopAsync(WithProfile(sha256, bytes));
            string first = h.TempDfpPath();
            await h.SaveAsync(first);

            // Reopened, so the document now carries the PersistedSection the splice reads.
            var reopened = await h.OpenAsync(first);
            Assert.Equal(sha256, reopened.CurrentRevision.Develop!.Parameters.CameraProfileId);
            await DevelopTestHarness.CommitDevelopOnAsync(reopened, Sample);
            string second = h.TempDfpPath();
            await h.SaveAsync(reopened, second);
            var again = await h.OpenAsync(second);

            Assert.Null(again.CurrentRevision.Develop!.Parameters.CameraProfileId);
            Assert.Null(again.CurrentRevision.Develop!.Parameters.CameraProfileBytes);
            // The member is gone from the FILE, not merely from the record the reader built. The
            // ABSENCE CONTROL for this whole test is AnUnknownFieldInTheDevelopSection_SurvivesARoundTrip
            // above, which injects a member into the same object and requires it to survive: without it,
            // deleting the splice outright would satisfy this test and quietly drop doc 10's
            // ignored-but-preserved guarantee.
            using var section = JsonDocument.Parse(
                await DevelopTestHarness.ReadManifestDevelopAsync(second)
                    ?? throw new InvalidOperationException("no develop section was written")
            );
            Assert.False(
                section
                    .RootElement.GetProperty("parameters")
                    .TryGetProperty("cameraProfileId", out _)
            );
            // PRESENCE CONTROL: the rest of the recipe survived the same cycle, so the absence above
            // is this member being cleared rather than the whole section having been dropped.
            Assert.Equal(
                Sample.Tone.ExposureEv,
                again.CurrentRevision.Develop!.Parameters.Tone.ExposureEv
            );
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// PRESENCE CONTROL for
    /// <see cref="ARawDocumentsAbsentProfile_WarnsByName_AndKeepsTheRecipe_OnReopen"/>: a RAW document's
    /// chosen profile, when it IS installed, resolves silently on reopen. Without this, that test's
    /// warning would prove nothing -- it could fire for every raw document alike, installed profile or
    /// not.
    /// </summary>
    [Fact]
    public async Task ARawDocumentsInstalledProfile_ResolvesOnReopen_WithNoWarning()
    {
        var (store, sha256, bytes, root) = ScannedCorpus();
        try
        {
            using var h = RawDocumentWith(ACorpusShapedCamera());
            h.Engine.CameraProfiles = store;
            string path = h.TempDfpPath();
            await using (
                var session = await h.Document.BeginDevelopAsync(
                    TestContext.Current.CancellationToken
                )
            )
            {
                await session.UpdateAsync(
                    WithProfile(sha256, bytes),
                    TestContext.Current.CancellationToken
                );
                await h.SaveAsync(path);
            }

            var reopened = await h.OpenWithWarningsAsync(path);

            var develop = reopened.Document.CurrentRevision.Develop;
            Assert.NotNull(develop);
            Assert.IsType<RawFileSource>(develop.Source);
            Assert.Equal(sha256, develop.Parameters.CameraProfileId);
            Assert.DoesNotContain(
                reopened.Warnings,
                w => w.Kind == ImportWarningKind.CameraProfileMissing
            );
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// The miss path reached the way production can reach it now, and only now (Task 9). v0.20-v0.22
    /// discarded a raw document's entire develop recipe on reopen (finding 1,
    /// docs/v0.22-deferred-findings.md), so no shipped build could carry a raw document's profile
    /// identity into <c>CameraProfileStore.Resolve</c>'s miss path -- the cost that finding 7 recorded
    /// there was hypothetical for exactly that reason. Task 3's raw arm keeps the recipe across a
    /// reopen, which is what makes THIS document -- a real <see cref="RawFileSource"/>, not the
    /// hand-built <c>EmbeddedSource</c> <see cref="AnAbsentProfile_WarnsByName_AndKeepsTheRecipe"/>
    /// above already covers -- the one an ordinary user produces by opening a photo developed with a
    /// profile they no longer have installed.
    /// </summary>
    [Fact]
    public async Task ARawDocumentsAbsentProfile_WarnsByName_AndKeepsTheRecipe_OnReopen()
    {
        var (store, sha256, bytes, root) = ScannedCorpus();
        try
        {
            using var h = RawDocumentWith(ACorpusShapedCamera());
            h.Engine.CameraProfiles = store;
            string path = h.TempDfpPath();
            await using (
                var session = await h.Document.BeginDevelopAsync(
                    TestContext.Current.CancellationToken
                )
            )
            {
                await session.UpdateAsync(
                    WithProfile(sha256, bytes),
                    TestContext.Current.CancellationToken
                );
                await h.SaveAsync(path);
            }

            // The profile goes away between the save and the open -- the other machine, modelled.
            Directory.Delete(root, recursive: true);
            h.Engine.CameraProfiles = new CameraProfileStore(Array.Empty<string>());
            var reopened = await h.OpenWithWarningsAsync(path);

            // PRESENCE CONTROL FIRST: the recipe -- and the raw source itself -- genuinely loaded, so
            // the warning asserted below reports a profile that is absent, not a document that failed
            // to carry its recipe at all.
            var develop = reopened.Document.CurrentRevision.Develop;
            Assert.NotNull(develop);
            Assert.IsType<RawFileSource>(develop.Source);
            Assert.Equal(sha256, develop.Parameters.CameraProfileId);

            var warning = Assert.Single(
                reopened.Warnings.Where(w => w.Kind == ImportWarningKind.CameraProfileMissing)
            );
            Assert.Contains(sha256, warning.Message, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }
}

// A minimal base-layer edit for a document DfpDevelopRoundTripTests REOPENED rather than created --
// DevelopTestHarness.PaintOnTheBaseLayerAsync only reaches the harness's own document. Mirrors that
// command exactly (fill one tile, mark the whole canvas dirty) so both paint a base layer the same way.
file sealed class PaintReopenedBaseLayerCommand(LayerId id) : DocumentCommand
{
    public override string DisplayName => "Paint";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var layer = (RasterLayer)ctx.RequireLayer(id);
        using var writer = ctx.OpenWriter(layer.Surface);
        writer.GetTileSpan(new TileIndex(0, 0)).Fill(0x7F);
        var painted = writer.Complete(out var delta);
        ctx.RecordDelta(delta);
        ctx.MarkWholeCanvas();
        return ctx.With(
            root: TreeOps.Replace(
                ctx.Revision.Root,
                id,
                layer
                    .WithSurface(painted, layer.Offset)
                    .WithCommon(layer.Common with { ContentVersion = ctx.NextContentVersion() })
            )
        );
    }
}
