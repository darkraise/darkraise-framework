using Darkraise.Imaging.Editor.Dialogs;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Dialogs;

public sealed class NewDocumentViewModelTests
{
    [Fact]
    public void SelectPreset_FillsSizeAndPpi_AndResetsTheUnitToPixels()
    {
        var vm = new NewDocumentViewModel(lastUsed: null, clipboardSize: null)
        {
            Unit = SizeUnit.Inches,
        };

        vm.SelectPreset(DocumentPresets.SocialSquare);

        Assert.Equal(SizeUnit.Pixels, vm.Unit);
        var spec = vm.CreateSpec();
        Assert.Equal(new SizeI(1080, 1080), spec.Size);
        Assert.Equal(72, spec.Ppi);
        Assert.Equal(ColorDepth.Bpc8, spec.Depth);
    }

    [Fact]
    public void ClipboardPreset_LeadsTheList_WithTheRealSize()
    {
        Assert.DoesNotContain(
            new NewDocumentViewModel(null, clipboardSize: null).Presets,
            p => p.Id == DocumentPresets.ClipboardId
        );

        var vm = new NewDocumentViewModel(null, clipboardSize: new SizeI(640, 480));

        var preset = vm.Presets[0];
        Assert.Equal(DocumentPresets.ClipboardId, preset.Id);
        vm.SelectPreset(preset);
        // The superseded plan passed `default`, i.e. 0x0, and asserted only the id.
        Assert.Equal(new SizeI(640, 480), vm.CreateSpec().Size);
        Assert.True(vm.CanCreate);
    }

    [Fact]
    public void ClipboardPreset_CarriesItsOwnLabelAndPpi()
    {
        var preset = DocumentPresets.Clipboard(new SizeI(640, 480));

        Assert.Equal("clipboard", preset.Id);
        Assert.Equal("Clipboard 640 × 480", preset.Name);
        Assert.Equal(new SizeI(640, 480), preset.Size);
        Assert.Equal(72, preset.Ppi);
    }

    [Fact]
    public void PresetList_IsTheStandardTable_WithTheClipboardRowPrepended()
    {
        Assert.Equal(
            DocumentPresets.Standard.ToArray(),
            new NewDocumentViewModel(null, null).Presets.ToArray()
        );

        var withClipboard = new NewDocumentViewModel(null, new SizeI(640, 480)).Presets;

        Assert.Equal(DocumentPresets.Standard.Length + 1, withClipboard.Length);
        Assert.Equal(DocumentPresets.Standard.ToArray(), withClipboard.Skip(1).ToArray());
    }

    [Fact]
    public void StandardPresets_AreTheTenShippedRows()
    {
        Assert.Equal(10, DocumentPresets.Standard.Length);
    }

    [Theory]
    [InlineData(0, "social.square", "Square 1080 × 1080", 1080, 1080, 72)]
    [InlineData(1, "social.landscape", "Landscape 1920 × 1080", 1920, 1080, 72)]
    [InlineData(2, "social.story", "Story 1080 × 1920", 1080, 1920, 72)]
    [InlineData(3, "social.thumbnail", "Thumbnail 1280 × 720", 1280, 720, 72)]
    [InlineData(4, "print.letter", "Letter 8.5 × 11 in @ 300", 2550, 3300, 300)]
    [InlineData(5, "print.a4", "A4 210 × 297 mm @ 300", 2480, 3508, 300)]
    [InlineData(6, "print.photo", "Photo 4 × 6 in @ 300", 1200, 1800, 300)]
    [InlineData(7, "screen.fhd", "1920 × 1080", 1920, 1080, 72)]
    [InlineData(8, "screen.qhd", "2560 × 1440", 2560, 1440, 72)]
    [InlineData(9, "screen.uhd", "3840 × 2160", 3840, 2160, 72)]
    public void StandardPresets_PinEveryRow(
        int index,
        string id,
        string name,
        int width,
        int height,
        double ppi
    )
    {
        var preset = DocumentPresets.Standard[index];

        Assert.Equal(id, preset.Id);
        Assert.Equal(name, preset.Name);
        Assert.Equal(new SizeI(width, height), preset.Size);
        Assert.Equal(ppi, preset.Ppi);
    }

    [Fact]
    public void LastUsedSettings_AreTheDefault()
    {
        var last = new NewDocumentSpec(
            new SizeI(800, 600),
            240,
            ColorDepth.Bpc16,
            ColorProfile.DisplayP3.Id,
            BackgroundFill.Transparent
        );

        Assert.Equal(last, new NewDocumentViewModel(last, null).CreateSpec());
    }

    [Fact]
    public void WithoutLastUsedSettings_EveryFieldComesFromTheFallback()
    {
        Assert.Equal(
            new NewDocumentSpec(
                new SizeI(1920, 1080),
                72,
                ColorDepth.Bpc8,
                ColorProfileId.SRgb,
                BackgroundFill.White
            ),
            new NewDocumentViewModel(null, null).CreateSpec()
        );
    }

    [Fact]
    public void DepthProfileAndBackground_FlowIntoTheSpec()
    {
        var vm = new NewDocumentViewModel(null, null)
        {
            Depth = ColorDepth.Bpc16,
            Profile = ColorProfile.AdobeRgbCompatible.Id,
            Background = BackgroundFill.Color(0x1122_3344),
        };

        var spec = vm.CreateSpec();

        Assert.Equal(ColorDepth.Bpc16, spec.Depth);
        Assert.Equal(ColorProfile.AdobeRgbCompatible.Id, spec.Profile);
        Assert.Equal(BackgroundFill.Color(0x1122_3344), spec.Background);
    }

    [Theory]
    [InlineData(SizeUnit.Pixels, 1920, 300, 1920)]
    [InlineData(SizeUnit.Inches, 8.5, 300, 2550)]
    [InlineData(SizeUnit.Centimeters, 21, 300, 2480)] // 21 × 300 / 2.54 = 2480.31
    public void UnitConversion_UsesThePpi(SizeUnit unit, double width, double ppi, int expected)
    {
        var vm = new NewDocumentViewModel(null, null)
        {
            Unit = unit,
            Ppi = ppi,
            Width = width,
            Height = width,
        };

        Assert.Equal(expected, vm.CreateSpec().Size.Width);
    }

    [Fact]
    public void UnitConversion_AppliesToHeightIndependently()
    {
        var vm = new NewDocumentViewModel(null, null)
        {
            Unit = SizeUnit.Inches,
            Ppi = 200,
            Width = 3,
            Height = 5,
        };

        Assert.Equal(new SizeI(600, 1000), vm.CreateSpec().Size);
    }

    [Theory]
    [InlineData(1920, 1080, true)]
    [InlineData(32768, 1, true)]
    [InlineData(40000, 1, false)] // MaxAxisPixels
    [InlineData(0, 1080, false)]
    [InlineData(30000, 30000, false)] // MaxTotalPixels
    public void Validation_DelegatesToEngineDocumentLimits(int width, int height, bool ok)
    {
        var vm = new NewDocumentViewModel(null, null) { Width = width, Height = height };

        Assert.Equal(ok, vm.CanCreate);
        Assert.Equal(ok, vm.ValidationMessage is null);
    }

    [Fact]
    public void Profiles_AreTheThreeBuiltIns_AndIccLoadingIsUnavailable()
    {
        var vm = new NewDocumentViewModel(null, null);

        Assert.Equal(
            [ColorProfile.SRgb.Id, ColorProfile.AdobeRgbCompatible.Id, ColorProfile.DisplayP3.Id],
            vm.Profiles.ToArray()
        );
        Assert.False(vm.CanLoadIccProfile); // ColorProfile.IccBytes is empty until Stage 7
    }
}
