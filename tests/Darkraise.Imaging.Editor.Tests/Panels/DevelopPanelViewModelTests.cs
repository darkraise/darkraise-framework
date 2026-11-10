using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Editor.Develop;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Formats.Dcp;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Panels;

public sealed class DevelopPanelViewModelTests
{
    /// <summary>
    /// An <see cref="IDocumentDevelopPort"/> whose <see cref="UpdateAsync"/> always fails, so a test can
    /// assert on where <see cref="DevelopPanelViewModel.Post"/> routes the fault rather than on whether it
    /// throws — it must not throw, being a UI-thread property setter.
    /// </summary>
    private sealed class FaultingDevelopPort : IDocumentDevelopPort
    {
        public DevelopParameters Current { get; } = DevelopParameters.Defaults;

        public DevelopCompareMode CompareMode => DevelopCompareMode.Off;

        public DevelopCameraReading? CameraReading => null;

        public IReadOnlyList<CameraProfileInfo> CameraProfiles => [];

        public bool IsFirstDevelopEntry => false;

        public DevelopCrop Crop => new(0, new RectD(64, 128, 512, 384));

        public bool CropMode => false;

        public SizeI OrientedSize => new(512, 384);

        public bool Recaptured => false;

        public Task UpdateCropAsync(DevelopCrop crop, bool cropMode) => Task.CompletedTask;

        /// <summary>The always-faulted task <see cref="UpdateAsync"/> most recently returned.</summary>
        public Task LastUpdate { get; private set; } = Task.CompletedTask;

        public Task SetCompareAsync(DevelopCompareMode mode) => Task.CompletedTask;

        public Task UpdateAsync(DevelopParameters parameters) =>
            LastUpdate = Task.FromException(new InvalidOperationException("the preview failed"));

        public Task<DevelopCommitOutcome> CommitAsync(IProgress<double>? progress, CancellationToken ct) =>
            throw new NotSupportedException("not exercised by these tests");

        public Task CancelAsync() => throw new NotSupportedException("not exercised by these tests");

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private static FakeDevelopPort FakePort(DevelopCameraReading? reading) => new() { CameraReading = reading };

    [Fact]
    public void ANewPanel_ReadsTheSessionsCurrentParameters()
    {
        var port = new FakeDevelopPort(DevelopParameters.Defaults with { Tone = new ToneSettings { ExposureEv = -1.5 } });
        var vm = new DevelopPanelViewModel(port);
        Assert.Equal(-1.5, vm.ExposureEv);
    }

    [Fact]
    public void MovingASlider_PostsAnUpdateToTheSession()
    {
        var port = new FakeDevelopPort();
        var vm = new DevelopPanelViewModel(port);
        vm.ExposureEv = 2.0;
        Assert.Equal(2.0, port.LastUpdate!.Tone.ExposureEv);
    }

    [Fact]
    public void MovingASliderRepeatedly_PostsEachValue()
    {
        // Latest-wins coalescing belongs to the engine mailbox, not to the panel: the panel must not
        // drop values, or the final resting position can be lost.
        var port = new FakeDevelopPort();
        var vm = new DevelopPanelViewModel(port);
        vm.ExposureEv = 1.0;
        vm.ExposureEv = 2.0;
        vm.ExposureEv = 3.0;
        Assert.Equal(3, port.UpdateCount);
        Assert.Equal(3.0, port.LastUpdate!.Tone.ExposureEv);
    }

    /// <summary>
    /// A mouse drag is bracketed, but a keyboard nudge arrives with no drag around it and must preview
    /// all the same.
    /// </summary>
    [Fact]
    public void AValueSetOutsideADrag_StillPreviews()
    {
        var port = new FakeDevelopPort();
        var vm = new DevelopPanelViewModel(port);
        vm.Contrast = 12;
        Assert.Equal(1, port.UpdateCount);
        Assert.Equal(12.0, port.LastUpdate!.Tone.Contrast);
    }

    [Fact]
    public void OutOfRangeInput_IsClampedRatherThanThrown()
    {
        var port = new FakeDevelopPort();
        var vm = new DevelopPanelViewModel(port);
        vm.ExposureEv = 99;
        Assert.Equal(5.0, vm.ExposureEv);
        Assert.Equal(5.0, port.LastUpdate!.Tone.ExposureEv);
    }

    /// <summary>
    /// Every slider, against the exact bounds <see cref="DevelopParameters.Validate"/> enforces. Each
    /// extreme is fed back through Validate rather than only compared to a literal, so a clamp written
    /// to the wrong range fails here even when the property agrees with itself.
    /// </summary>
    [Theory]
    [InlineData(nameof(DevelopPanelViewModel.TemperatureK), 2000.0, 50000.0)]
    [InlineData(nameof(DevelopPanelViewModel.Tint), -150.0, 150.0)]
    [InlineData(nameof(DevelopPanelViewModel.ExposureEv), -5.0, 5.0)]
    [InlineData(nameof(DevelopPanelViewModel.Contrast), -100.0, 100.0)]
    [InlineData(nameof(DevelopPanelViewModel.Highlights), -100.0, 100.0)]
    [InlineData(nameof(DevelopPanelViewModel.Shadows), -100.0, 100.0)]
    [InlineData(nameof(DevelopPanelViewModel.Whites), -100.0, 100.0)]
    [InlineData(nameof(DevelopPanelViewModel.Blacks), -100.0, 100.0)]
    [InlineData(nameof(DevelopPanelViewModel.Vibrance), -100.0, 100.0)]
    [InlineData(nameof(DevelopPanelViewModel.Saturation), -100.0, 100.0)]
    public void EverySlider_ClampsToTheRangeTheEngineValidates(string name, double min, double max)
    {
        var port = new FakeDevelopPort();
        var vm = new DevelopPanelViewModel(port);
        var property =
            typeof(DevelopPanelViewModel).GetProperty(name)
            ?? throw new InvalidOperationException($"{name} is not a property of the panel.");

        property.SetValue(vm, max + 1000);
        Assert.Equal(max, (double)property.GetValue(vm)!);
        port.LastUpdate!.Validate();

        property.SetValue(vm, min - 1000);
        Assert.Equal(min, (double)property.GetValue(vm)!);
        port.LastUpdate!.Validate();
    }

    [Fact]
    public void Reset_ReturnsEverySliderToItsDefault()
    {
        var port = new FakeDevelopPort();
        var vm = new DevelopPanelViewModel(port);
        vm.ExposureEv = 2;
        vm.Vibrance = 40;
        vm.Reset();
        Assert.Equal(0.0, vm.ExposureEv);
        Assert.Equal(0.0, vm.Vibrance);
        Assert.Equal(3, port.UpdateCount); // the reset is posted, not only held locally
        Assert.Equal(DevelopParameters.Defaults, port.LastUpdate);
    }

    /// <summary>
    /// Ten controls, one per slider spec 4.3 enumerates.
    /// <see cref="DevelopPanelViewModel.TemperatureK"/> takes a realistic Kelvin value rather than a
    /// small ordinal, its range being 2000..50000.
    /// </summary>
    [Fact]
    public void EveryControl_MapsOntoTheParameterRecord()
    {
        var port = new FakeDevelopPort();
        var vm = new DevelopPanelViewModel(port);
        vm.ExposureEv = 1;
        vm.Contrast = 2;
        vm.Highlights = 3;
        vm.Shadows = 4;
        vm.Whites = 5;
        vm.Blacks = 6;
        vm.Vibrance = 7;
        vm.Saturation = 8;
        vm.Tint = 9;
        vm.TemperatureK = 7200;

        var p = port.LastUpdate!;
        Assert.Equal(1, p.Tone.ExposureEv);
        Assert.Equal(2, p.Tone.Contrast);
        Assert.Equal(3, p.Tone.Highlights);
        Assert.Equal(4, p.Tone.Shadows);
        Assert.Equal(5, p.Tone.Whites);
        Assert.Equal(6, p.Tone.Blacks);
        Assert.Equal(7, p.Presence.Vibrance);
        Assert.Equal(8, p.Presence.Saturation);
        Assert.Equal(9, p.WhiteBalance.Tint);
        Assert.Equal(7200, p.WhiteBalance.TemperatureK);
    }

    /// <summary>
    /// The honest oracle for the white-balance pair. <c>WhiteBalanceSettings.IsIdentity</c> is
    /// <c>Mode == AsShot</c>, so a panel that writes only TemperatureK/Tint leaves BOTH sliders doing
    /// nothing in the compiled plan while a record assertion on those two fields still passes. Asserting
    /// on <see cref="DevelopParameters.IsIdentity"/> is what makes the move visible to the pipeline.
    /// </summary>
    [Theory]
    [InlineData(nameof(DevelopPanelViewModel.TemperatureK), 8000.0)]
    [InlineData(nameof(DevelopPanelViewModel.Tint), 25.0)]
    public void MovingAWhiteBalanceSlider_LeavesTheIdentityPassthrough(string name, double value)
    {
        var port = new FakeDevelopPort();
        var vm = new DevelopPanelViewModel(port);
        Assert.True(DevelopParameters.Defaults.IsIdentity);

        typeof(DevelopPanelViewModel).GetProperty(name)!.SetValue(vm, value);

        var p = port.LastUpdate!;
        Assert.Equal(WhiteBalanceMode.Custom, p.WhiteBalance.Mode);
        Assert.False(p.IsIdentity);
    }

    /// <summary>
    /// And back again: returning to <see cref="DevelopParameters.Defaults"/> means returning to
    /// <see cref="WhiteBalanceMode.AsShot"/>, which is what restores spec 3.3's byte-for-byte
    /// passthrough. A reset that left the mode Custom would keep the canvas going through the pipeline
    /// for no visible reason.
    /// </summary>
    [Fact]
    public void Reset_ReturnsTheWhiteBalanceModeToAsShot()
    {
        var port = new FakeDevelopPort();
        var vm = new DevelopPanelViewModel(port);
        vm.TemperatureK = 8000;
        vm.Tint = 25;

        vm.Reset();

        var p = port.LastUpdate!;
        Assert.Equal(WhiteBalanceMode.AsShot, p.WhiteBalance.Mode);
        Assert.True(p.IsIdentity);
        Assert.Equal(6500, vm.TemperatureK);
        Assert.Equal(0, vm.Tint);
    }

    [Fact]
    public void OnARawDocument_TheBoxesShowTheCamerasReading()
    {
        var port = FakePort(reading: new DevelopCameraReading(5200, 6));
        var vm = new DevelopPanelViewModel(port);

        // The presence half of the gate: OnARenderedDocument_TheBoxesShowTheStoredValues asserts
        // it False, so a hard-coded false fails here rather than only in the view.
        Assert.True(vm.ShowsWhiteBalanceModes);
        // As-Shot displays the camera's reading, not the stored 6500 default.
        Assert.Equal(5200, vm.TemperatureK);
        Assert.Equal(6, vm.Tint);
        // ...and the stored parameters are untouched, which is what keeps As-Shot rendering exact.
        Assert.Equal(WhiteBalanceMode.AsShot, port.Current.WhiteBalance.Mode);
        Assert.Equal(6500, port.Current.WhiteBalance.TemperatureK);
    }

    [Fact]
    public void OnARenderedDocument_TheBoxesShowTheStoredValues()
    {
        var vm = new DevelopPanelViewModel(FakePort(reading: null));

        Assert.Equal(6500, vm.TemperatureK);
        Assert.False(vm.ShowsWhiteBalanceModes);
    }

    /// <summary>
    /// The anti-lurch guarantee at the panel: the first touch seeds Custom from the DISPLAYED reading,
    /// so the picture moves by the step the person made and not by the gap to 6500 K.
    /// </summary>
    [Fact]
    public void TheFirstTouchSeedsCustomFromTheReading()
    {
        var port = FakePort(reading: new DevelopCameraReading(5200, 6));
        var vm = new DevelopPanelViewModel(port);

        vm.Tint = 8;

        Assert.Equal(WhiteBalanceMode.Custom, port.Current.WhiteBalance.Mode);
        Assert.Equal(5200, port.Current.WhiteBalance.TemperatureK);
        Assert.Equal(8, port.Current.WhiteBalance.Tint);
    }

    [Fact]
    public void ChoosingAPresetPostsThatMode()
    {
        var port = FakePort(reading: new DevelopCameraReading(5200, 6));
        var vm = new DevelopPanelViewModel(port) { WhiteBalanceMode = WhiteBalanceMode.Tungsten };

        Assert.Equal(WhiteBalanceMode.Tungsten, port.Current.WhiteBalance.Mode);
        Assert.Equal(2850, vm.TemperatureK);
    }

    /// <summary>
    /// Moving a slider out of a preset seeds Custom from the PRESET's numbers, so that transition is
    /// continuous too.
    /// </summary>
    [Fact]
    public void MovingASliderOutOfAPresetKeepsThePresetsNumbers()
    {
        var port = FakePort(reading: new DevelopCameraReading(5200, 6));
        var vm = new DevelopPanelViewModel(port) { WhiteBalanceMode = WhiteBalanceMode.Tungsten };

        vm.Tint = 4;

        Assert.Equal(WhiteBalanceMode.Custom, port.Current.WhiteBalance.Mode);
        Assert.Equal(2850, port.Current.WhiteBalance.TemperatureK);
    }

    /// <summary>
    /// The same anti-lurch guarantee, driven from the MODE DROPDOWN rather than a slider. Picking
    /// Custom is not a request to change the picture, so the camera's reading has to survive the
    /// gesture -- both in what the boxes show and in what is posted to the engine.
    /// </summary>
    [Fact]
    public void ChoosingCustomFromAsShot_KeepsTheCamerasReading()
    {
        var port = FakePort(reading: new DevelopCameraReading(5200, 6));
        var vm = new DevelopPanelViewModel(port) { WhiteBalanceMode = WhiteBalanceMode.Custom };

        Assert.Equal(WhiteBalanceMode.Custom, port.Current.WhiteBalance.Mode);
        Assert.Equal(5200, port.Current.WhiteBalance.TemperatureK);
        Assert.Equal(6, port.Current.WhiteBalance.Tint);
        Assert.Equal(5200, vm.TemperatureK);
        Assert.Equal(6, vm.Tint);
    }

    /// <summary>
    /// Picking Custom out of a PRESET keeps the preset's own numbers, the dropdown counterpart of
    /// <see cref="MovingASliderOutOfAPresetKeepsThePresetsNumbers"/>.
    /// </summary>
    [Fact]
    public void ChoosingCustomFromAPreset_KeepsThePresetsNumbers()
    {
        var port = FakePort(reading: new DevelopCameraReading(5200, 6));
        var vm = new DevelopPanelViewModel(port) { WhiteBalanceMode = WhiteBalanceMode.Tungsten };

        vm.WhiteBalanceMode = WhiteBalanceMode.Custom;

        Assert.Equal(WhiteBalanceMode.Custom, port.Current.WhiteBalance.Mode);
        Assert.Equal(2850, port.Current.WhiteBalance.TemperatureK);
        Assert.Equal(0, port.Current.WhiteBalance.Tint);
        Assert.Equal(2850, vm.TemperatureK);
    }

    /// <summary>
    /// Reset returns to As-Shot and the boxes go back to the camera's reading -- for free, because the
    /// reading was never stored in the parameters Reset replaces.
    /// </summary>
    [Fact]
    public void ResetReturnsToTheCamerasReading()
    {
        var port = FakePort(reading: new DevelopCameraReading(5200, 6));
        var vm = new DevelopPanelViewModel(port) { WhiteBalanceMode = WhiteBalanceMode.Shade };

        vm.Reset();

        Assert.Equal(WhiteBalanceMode.AsShot, port.Current.WhiteBalance.Mode);
        Assert.Equal(5200, vm.TemperatureK);
    }

    [Fact]
    public async Task AFaultingPreview_ReachesTheFaultSink()
    {
        var port = new FaultingDevelopPort();
        var faults = new List<Exception>();
        var vm = new DevelopPanelViewModel(port, faults.Add);

        // A property setter must not throw at the person moving a slider...
        vm.ExposureEv = 1.5;

        // ...but the failure must not vanish either. Awaiting the port's own task rather than sleeping:
        // the continuation runs on it, so this cannot be flaky. Caught rather than propagated: this
        // await exists only to guarantee the continuation above has run before the assertions below,
        // and letting the faulted task's own exception escape here would fail the test for the wrong
        // reason (and, unobserved, could crash a finalizer thread besides).
        try
        {
            await port.LastUpdate;
        }
        catch (InvalidOperationException)
        {
            // Expected -- this is the same exception faults[0] is asserted against below.
        }
        Assert.Single(faults);
        Assert.IsType<InvalidOperationException>(faults[0]);
    }

    [Fact]
    public void AFaultingPreview_DoesNotThrowAtTheSetter()
    {
        var vm = new DevelopPanelViewModel(new FaultingDevelopPort(), _ => { });
        vm.ExposureEv = 1.5; // must not throw
    }

    private static CameraProfileInfo Profile(string hash, string name, long length = 1000) =>
        new(hash, name, "SONY ILCE-6400", $"C:/profiles/{name}.dcp", length);

    /// <summary>The missing-profile row exactly as <c>EngineAdapters.CameraProfilesFor</c> builds it:
    /// an EMPTY path -- there is no file -- and a <c>Length</c> coerced to 0 when the document stores
    /// no byte length. <c>DevelopSessionTests</c> pins that shape against the real builder.</summary>
    private static CameraProfileInfo MissingPlaceholder(string hash) =>
        new(hash, "Missing profile", "SONY ILCE-6400", Path: "", 0);

    /// <summary>
    /// TASK 8 (spec §6.4): the missing-profile placeholder is now reachable in the shipped app, and
    /// <see cref="DevelopPanelViewModel.Reset"/> is the one path that could still adopt it. The
    /// auto-selected profile Reset returns to is documented as spec §3.5's default -- the first match
    /// the STORE reports -- but the placeholder is appended by <c>CameraProfilesFor</c> and is not a
    /// match at all: on a document whose profile is not installed and whose camera matches nothing
    /// else, it is the only row, so it used to become the Reset target. Its <c>Length</c> is coerced
    /// to 0, and <c>CameraProfileStore.Candidates</c> prefilters on an EXACT length, so a Reset would
    /// have persisted an identity that could never resolve again, not even once the .dcp came back.
    /// Reset must land on Embedded matrix here, exactly as it does on a document with no matches.
    /// </summary>
    [Fact]
    public void Reset_OnADocumentWhoseOnlyRowIsTheMissingPlaceholder_ReturnsToEmbeddedMatrix()
    {
        var missing = MissingPlaceholder("hash-gone");
        var port = new FakeDevelopPort(
            DevelopParameters.Defaults with
            {
                CameraProfileId = missing.ContentHash,
                CameraProfileBytes = null, // a document written before CameraProfileBytes existed
            }
        )
        {
            CameraReading = new DevelopCameraReading(5200, 6),
            CameraProfiles = [missing],
        };
        var vm = new DevelopPanelViewModel(port);
        Assert.Equal(missing, vm.SelectedCameraProfile); // presence: this row IS what the picker shows

        vm.Reset();

        Assert.NotNull(port.LastUpdate); // presence: Reset really did post something
        Assert.Null(port.LastUpdate!.CameraProfileId);
        Assert.Null(port.LastUpdate!.CameraProfileBytes);
        Assert.NotEqual(0, port.LastUpdate!.CameraProfileBytes);
    }

    /// <summary>Presence control for the test above: a real match sitting beside the placeholder is
    /// still what Reset returns to, with its own real byte length.</summary>
    [Fact]
    public void Reset_WithARealMatchBesideThePlaceholder_ReturnsToTheRealProfile()
    {
        var adobeStandard = Profile("hash-standard", "Adobe Standard", 120692);
        var missing = MissingPlaceholder("hash-gone");
        var port = new FakeDevelopPort(
            DevelopParameters.Defaults with
            {
                CameraProfileId = missing.ContentHash,
                CameraProfileBytes = null,
            }
        )
        {
            CameraReading = new DevelopCameraReading(5200, 6),
            CameraProfiles = [adobeStandard, missing],
        };
        var vm = new DevelopPanelViewModel(port);

        vm.Reset();

        Assert.Equal(adobeStandard.ContentHash, port.LastUpdate!.CameraProfileId);
        Assert.Equal(adobeStandard.Length, port.LastUpdate!.CameraProfileBytes);
    }

    /// <summary>
    /// The picker lists EVERY match, not only the preferred one: Adobe Standard carries no tone curve
    /// on the corpus camera, so the curve is reachable only through a deliberate non-default pick, and
    /// a picker that dropped the rest would make that path unreachable.
    /// </summary>
    [Fact]
    public void ARawDocumentWithMatches_ShowsThePickerListingEveryMatch()
    {
        var adobeStandard = Profile("hash-standard", "Adobe Standard");
        var vivid = Profile("hash-vivid", "Vivid");
        var port = new FakeDevelopPort
        {
            CameraReading = new DevelopCameraReading(5200, 6),
            CameraProfiles = [adobeStandard, vivid],
        };

        var vm = new DevelopPanelViewModel(port);

        // Presence half of the gate: ARenderedDocument_HidesThePicker asserts False, so a hard-coded
        // true here would not be caught by that test alone.
        Assert.True(vm.ShowsCameraProfiles);
        Assert.Equal([adobeStandard, vivid], vm.CameraProfiles);
    }

    /// <summary>Presets and this picker are both camera-referred (spec §3.5): a rendered document's port
    /// reports no camera reading, so the picker must not show at all.</summary>
    [Fact]
    public void ARenderedDocument_HidesThePicker()
    {
        var vm = new DevelopPanelViewModel(FakePort(reading: null));

        Assert.False(vm.ShowsCameraProfiles);
    }

    [Fact]
    public void SelectingAProfile_PostsItsIdentity()
    {
        var profile = Profile("hash-standard", "Adobe Standard", 120692);
        var port = new FakeDevelopPort { CameraReading = new DevelopCameraReading(5200, 6), CameraProfiles = [profile] };
        var vm = new DevelopPanelViewModel(port);

        vm.SelectedCameraProfile = profile;

        Assert.Equal(profile.ContentHash, port.LastUpdate!.CameraProfileId);
        // The byte length has to travel WITH the hash: Task 9's resolver uses it as an exact
        // prefilter, so a selection that persisted the id alone would silently make a future reopen
        // pay the full unbounded scan instead of the bounded one.
        Assert.Equal(profile.Length, port.LastUpdate!.CameraProfileBytes);
    }

    /// <summary>
    /// The missing-profile placeholder is built with its <c>Length</c> coerced to 0 (there is nothing
    /// real to record -- see <see cref="Darkraise.Imaging.Editor.Ports.EngineAdapters"/>'s
    /// <c>CameraProfilesFor</c>), and it is selectable like any other entry. Re-selecting it -- which
    /// happens whenever a person picks a DIFFERENT item and then picks it again, or whenever the combo
    /// write-back re-asserts the current selection -- must not overwrite a recoverable stored byte
    /// length with that coerced 0: <c>CameraProfileStore.Candidates</c> filters on an EXACT length
    /// match, so a stored 0 can never resolve again, even after the profile file comes back. Re-picking
    /// the SAME identity must be inert.
    ///
    /// <para>The row is built with an EMPTY path, which is what the view-model keys the preservation
    /// on: only <c>CameraProfilesFor</c> produces one, and a row carrying a real file's path is a real
    /// profile whose real length must be taken. Building this fixture with a plausible-looking path
    /// and a zero length described a row production cannot produce.</para>
    /// </summary>
    [Fact]
    public void ReselectingTheSameIdentity_DoesNotOverwriteARecoverableByteLength()
    {
        const long recoverableLength = 120692;
        var missing = MissingPlaceholder("hash-gone"); // exactly as CameraProfilesFor builds it
        var port = new FakeDevelopPort(
            DevelopParameters.Defaults with
            {
                CameraProfileId = missing.ContentHash,
                CameraProfileBytes = recoverableLength,
            }
        )
        {
            CameraReading = new DevelopCameraReading(5200, 6),
            CameraProfiles = [missing],
        };
        var vm = new DevelopPanelViewModel(port);

        vm.SelectedCameraProfile = missing; // re-selecting the SAME, already-selected placeholder

        // Nothing should be posted at all -- the resulting record is identical to what the document
        // already had -- and the recoverable length that survives to prove it is on the PORT's own
        // Current, not LastUpdate, precisely BECAUSE nothing was posted: Post's own no-change guard
        // (next == _current) only recognises the no-op once CameraProfileBytes is also preserved.
        Assert.Null(port.LastUpdate);
        Assert.Equal(recoverableLength, port.Current.CameraProfileBytes);
    }

    [Fact]
    public void SelectingEmbeddedMatrix_PostsNull()
    {
        var profile = Profile("hash-standard", "Adobe Standard");
        var port = new FakeDevelopPort(
            DevelopParameters.Defaults with
            {
                CameraProfileId = profile.ContentHash,
                CameraProfileBytes = profile.Length,
            }
        )
        {
            CameraReading = new DevelopCameraReading(5200, 6),
            CameraProfiles = [profile],
        };
        var vm = new DevelopPanelViewModel(port);

        vm.SelectedCameraProfile = null;

        Assert.Null(port.LastUpdate!.CameraProfileId);
        Assert.Null(port.LastUpdate!.CameraProfileBytes);
    }

    /// <summary>Presence control for <see cref="ADocumentWhoseStoredProfileIsMissing_ShowsItAsUnavailable"/>:
    /// the ordinary case, where the stored identity DOES resolve, must show that exact profile selected.</summary>
    [Fact]
    public void ANewPanel_ReflectsTheDocumentsStoredProfile()
    {
        var adobeStandard = Profile("hash-standard", "Adobe Standard");
        var vivid = Profile("hash-vivid", "Vivid");
        var port = new FakeDevelopPort(
            DevelopParameters.Defaults with
            {
                CameraProfileId = vivid.ContentHash,
                CameraProfileBytes = vivid.Length,
            }
        )
        {
            CameraReading = new DevelopCameraReading(5200, 6),
            CameraProfiles = [adobeStandard, vivid],
        };

        var vm = new DevelopPanelViewModel(port);

        Assert.Equal(vivid, vm.SelectedCameraProfile);
    }

    /// <summary>
    /// A document whose stored profile is not installed on this machine (Task 9's
    /// <c>CameraProfileMissing</c> warning fires for exactly this document) must show it as unavailable
    /// rather than silently falling back to "Embedded matrix" or landing on a different match -- both
    /// of which would hide the fact that the picture is no longer rendering what the picture was saved
    /// with.
    /// </summary>
    [Fact]
    public void ADocumentWhoseStoredProfileIsMissing_ShowsItAsUnavailable()
    {
        var adobeStandard = Profile("hash-standard", "Adobe Standard");
        var missing = MissingPlaceholder("hash-gone");
        var port = new FakeDevelopPort(
            DevelopParameters.Defaults with
            {
                CameraProfileId = missing.ContentHash,
                CameraProfileBytes = 0,
            }
        )
        {
            CameraReading = new DevelopCameraReading(5200, 6),
            // As DocumentSurface builds the list: the real matches, plus this document's own
            // unresolved selection appended so the picker has something distinct to show as
            // unavailable rather than nothing at all.
            CameraProfiles = [adobeStandard, missing],
        };

        var vm = new DevelopPanelViewModel(port);

        Assert.Equal(missing, vm.SelectedCameraProfile);
        Assert.NotEqual(adobeStandard, vm.SelectedCameraProfile);
    }

    /// <summary>
    /// The store sorts Adobe Standard first (spec §3.5), so the auto-selected profile is the FIRST
    /// entry <see cref="IDocumentDevelopPort.CameraProfiles"/> reports -- not whatever the person had
    /// most recently picked, and not "Embedded matrix" either.
    /// </summary>
    [Fact]
    public void Reset_ReturnsToTheAutoSelectedProfile()
    {
        var adobeStandard = Profile("hash-standard", "Adobe Standard", 120692);
        var vivid = Profile("hash-vivid", "Vivid", 99999);
        var port = new FakeDevelopPort
        {
            CameraReading = new DevelopCameraReading(5200, 6),
            CameraProfiles = [adobeStandard, vivid],
        };
        var vm = new DevelopPanelViewModel(port) { SelectedCameraProfile = vivid };

        vm.Reset();

        Assert.Equal(adobeStandard.ContentHash, port.LastUpdate!.CameraProfileId);
        Assert.Equal(adobeStandard.Length, port.LastUpdate!.CameraProfileBytes);
        Assert.Equal(adobeStandard, vm.SelectedCameraProfile);
    }

    /// <summary>Presence control for <see cref="Reset_ReturnsToTheAutoSelectedProfile"/>: with no
    /// matches at all, "auto-selected" is Embedded matrix, not some fixed non-null profile.</summary>
    [Fact]
    public void Reset_OnADocumentWithNoMatches_ReturnsToEmbeddedMatrix()
    {
        var port = new FakeDevelopPort { CameraReading = new DevelopCameraReading(5200, 6) };
        var vm = new DevelopPanelViewModel(port) { WhiteBalanceMode = WhiteBalanceMode.Tungsten };

        vm.Reset();

        Assert.Null(port.LastUpdate!.CameraProfileId);
        Assert.Null(port.LastUpdate!.CameraProfileBytes);
    }

    /// <summary>
    /// A genuinely first entry into Develop -- never persisted, never committed -- auto-selects spec
    /// §3.5's default (Adobe Standard first) the instant the panel is built, rather than waiting for
    /// Reset or a person's own pick. This is the half of the auto-select gap the review closed: a null
    /// <see cref="DevelopParameters.CameraProfileId"/> on a first entry cannot be a deliberate choice,
    /// because there has been no chance to make and keep one yet.
    /// </summary>
    [Fact]
    public void AFirstEntry_AutoSelectsTheProfile()
    {
        var adobeStandard = Profile("hash-standard", "Adobe Standard", 120692);
        var vivid = Profile("hash-vivid", "Vivid", 99999);
        var port = new FakeDevelopPort
        {
            CameraReading = new DevelopCameraReading(5200, 6),
            CameraProfiles = [adobeStandard, vivid],
            IsFirstDevelopEntry = true,
        };

        var vm = new DevelopPanelViewModel(port);

        Assert.Equal(adobeStandard.ContentHash, port.LastUpdate!.CameraProfileId);
        Assert.Equal(adobeStandard.Length, port.LastUpdate!.CameraProfileBytes);
        Assert.Equal(adobeStandard, vm.SelectedCameraProfile);
    }

    /// <summary>
    /// The other half, and the reason auto-select could not simply run on every construction: a
    /// document that has been committed or reopened from a file is NOT a first entry, so a null
    /// <see cref="DevelopParameters.CameraProfileId"/> here might be a person's own kept "Embedded
    /// matrix" choice. Silently overriding it on every re-entry would be exactly the "picture is
    /// lying" class of bug this codebase's own comments repeatedly guard against.
    /// </summary>
    [Fact]
    public void AReEntry_DoesNotAutoSelectOverAKeptChoice()
    {
        var adobeStandard = Profile("hash-standard", "Adobe Standard", 120692);
        var port = new FakeDevelopPort
        {
            CameraReading = new DevelopCameraReading(5200, 6),
            CameraProfiles = [adobeStandard],
            IsFirstDevelopEntry = false,
        };

        var vm = new DevelopPanelViewModel(port);

        Assert.Null(port.LastUpdate); // nothing was posted at all
        Assert.Null(vm.SelectedCameraProfile); // stays Embedded matrix, honestly
    }

    [Fact]
    public void EverySectionStartsSwitchedOn()
    {
        var vm = new DevelopPanelViewModel(new FakeDevelopPort());

        foreach (var section in Enum.GetValues<DevelopSections>().Where(s => s != DevelopSections.None))
            Assert.True(vm.IsSectionEnabled(section), $"{section} opened switched off");
    }

    [Fact]
    public void SwitchingASectionOff_PostsIt_AndKeepsItsValues()
    {
        var port = new FakeDevelopPort(DevelopParameters.Defaults with { Tone = new ToneSettings { ExposureEv = 1 } });
        var vm = new DevelopPanelViewModel(port);

        vm.SetSectionEnabled(DevelopSections.Tone, false);

        Assert.False(vm.IsSectionEnabled(DevelopSections.Tone));
        Assert.Equal(DevelopSections.Tone, port.LastUpdate!.DisabledSections);
        Assert.Equal(1, port.LastUpdate.Tone.ExposureEv);
        Assert.Equal(1, vm.ExposureEv);
    }

    [Fact]
    public void OneRestoreUndoesASwitch()
    {
        var port = new FakeDevelopPort();
        var vm = new DevelopPanelViewModel(port);
        vm.SetSectionEnabled(DevelopSections.Hsl, false);
        Assert.True(vm.CanRestoreApplied);

        Assert.True(vm.RestoreApplied());

        Assert.True(vm.IsSectionEnabled(DevelopSections.Hsl));
        Assert.Equal(DevelopSections.None, port.LastUpdate!.DisabledSections);
        Assert.False(vm.CanRestoreApplied);
    }

    /// <summary>D137: a switch after a preset is a step of its own, undone first; the preset's step is still there after it.</summary>
    [Fact]
    public void ASwitchAfterAPreset_UndoesFirst_ThenThePreset()
    {
        var port = new FakeDevelopPort();
        var vm = new DevelopPanelViewModel(port);
        var withPreset = DevelopParameters.Defaults with { Presence = new PresenceSettings { Vibrance = 40 } };
        vm.Adopt(withPreset);

        vm.SetSectionEnabled(DevelopSections.Presence, false);
        vm.RestoreApplied();

        Assert.Equal(withPreset, vm.Session);
        Assert.True(vm.RestoreApplied());
        Assert.Equal(DevelopParameters.Defaults, vm.Session);
    }

    /// <summary>D137: a slider drag of many values is one step of Develop's undo, and redo puts it back.</summary>
    [Fact]
    public void A13_ASliderDragOfManyValues_UndoesInOneStep()
    {
        var port = new FakeDevelopPort();
        var vm = new DevelopPanelViewModel(port);

        for (int i = 1; i <= 20; i++)
            vm.ExposureEv = i / 10.0;
        vm.EndGesture();

        Assert.True(vm.RestoreApplied());
        Assert.Equal(0, vm.ExposureEv);
        Assert.False(vm.CanRestoreApplied);
        Assert.True(vm.RedoApplied());
        Assert.Equal(2, vm.ExposureEv);
    }

    /// <summary>Spec §3.4: leaving crop mode is never recorded, so the whole-pixel snap joins the drag's step.</summary>
    [Fact]
    public void A13_ApplyingACrop_FoldsItsSnapIntoTheDragsStep()
    {
        var vm = new DevelopPanelViewModel(new FakeDevelopPort());
        var before = vm.Crop;
        var dragged = new RectD(10.4, 10.4, 100.3, 80.2);
        vm.SetCrop(0, dragged);
        vm.EndGesture();

        vm.ApplyCrop();

        Assert.True(vm.RestoreApplied());
        Assert.Equal(before, vm.Crop);
        Assert.True(vm.RedoApplied());
        Assert.Equal(CropFrameMath.SnapInward(dragged), vm.Crop.Frame);
    }

    [Fact]
    public void FlippingASwitchToWhereItAlreadyIs_PostsNothing()
    {
        var port = new FakeDevelopPort();
        var vm = new DevelopPanelViewModel(port);
        var before = port.LastUpdate;

        vm.SetSectionEnabled(DevelopSections.Tone, true);

        Assert.Same(before, port.LastUpdate);
        Assert.False(vm.CanRestoreApplied);
    }
}
