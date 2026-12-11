using Darkraise.Imaging.Editor.Dialogs;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Resampling;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Transforms.Commands;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Dialogs;

public sealed class ImageSizeViewModelTests
{
    private static ImageSizeViewModel New(int w = 2400, int h = 1800, double ppi = 300) => new(w, h, ppi);

    [Fact]
    public void PhysicalSize_DerivesFromPixelsAndPpi()
    {
        var vm = New(2400, 1800, 300);
        Assert.Equal(8.0, vm.WidthInches, precision: 6);
        Assert.Equal(6.0, vm.HeightInches, precision: 6);
        Assert.Equal(20.32, vm.WidthCentimetres, precision: 4);
    }

    [Fact]
    public void Defaults_ResampleAndConstrainOn_WithBicubic()
    {
        var vm = New();
        Assert.True(vm.Resample);
        Assert.True(vm.ConstrainProportions);
        Assert.Equal(ResampleFilter.Bicubic, vm.Filter);
        Assert.True(vm.CanApply);
        Assert.Null(vm.ValidationMessage);
    }

    [Fact]
    public void WithResamplingOn_EditingInchesChangesPixels_NotPpi()
    {
        var vm = New(2400, 1800, 300);
        vm.Resample = true;
        vm.WidthInches = 4.0;
        Assert.Equal(1200, vm.PixelWidth);
        Assert.Equal(300, vm.Ppi, precision: 6);
    }

    [Fact]
    public void WithResamplingOff_EditingInchesChangesPpi_NotPixels()
    {
        var vm = New(2400, 1800, 300);
        vm.Resample = false;
        vm.WidthInches = 4.0;
        Assert.Equal(2400, vm.PixelWidth);
        Assert.Equal(1800, vm.PixelHeight);
        Assert.Equal(600, vm.Ppi, precision: 6);
    }

    [Fact]
    public void WithResamplingOn_EditingPpi_HoldsPhysicalSize_AndMovesPixels()
    {
        var vm = New(2400, 1800, 300);
        vm.Resample = true;
        vm.Ppi = 150;
        Assert.Equal(1200, vm.PixelWidth);
        Assert.Equal(900, vm.PixelHeight);
        Assert.Equal(8.0, vm.WidthInches, precision: 6);
        Assert.Equal(6.0, vm.HeightInches, precision: 6);
    }

    [Fact]
    public void WithResamplingOn_PpiAndPhysicalEdits_AreOrderIndependent()
    {
        var byWidthFirst = New(2400, 1800, 300);
        byWidthFirst.WidthInches = 10.0;
        byWidthFirst.Ppi = 150;

        var byPpiFirst = New(2400, 1800, 300);
        byPpiFirst.Ppi = 150;
        byPpiFirst.WidthInches = 10.0;

        Assert.Equal(10.0, byWidthFirst.WidthInches, precision: 6);
        Assert.Equal(byPpiFirst.PixelWidth, byWidthFirst.PixelWidth);
        Assert.Equal(byPpiFirst.PixelHeight, byWidthFirst.PixelHeight);
    }

    [Fact]
    public void ConstrainProportions_LinksHeightToWidth()
    {
        var vm = New(2400, 1800, 300);
        vm.Resample = true;
        vm.ConstrainProportions = true;
        vm.PixelWidth = 1200;
        Assert.Equal(900, vm.PixelHeight);
    }

    [Fact]
    public void WithoutConstrainProportions_HeightIsIndependent()
    {
        var vm = New(2400, 1800, 300);
        vm.Resample = true;
        vm.ConstrainProportions = false;
        vm.PixelWidth = 1200;
        Assert.Equal(1800, vm.PixelHeight);
    }

    [Fact]
    public void CentimetresAndInches_StayConsistent()
    {
        var vm = New(2400, 1800, 300);
        vm.Resample = true;
        vm.WidthCentimetres = 10.16;
        Assert.Equal(4.0, vm.WidthInches, precision: 4);
        Assert.Equal(1200, vm.PixelWidth);
    }

    [Fact]
    public void WithResamplingOff_PixelEditsAreRefused()
    {
        var vm = New(2400, 1800, 300);
        vm.Resample = false;
        vm.PixelWidth = 1200;
        vm.PixelHeight = 900;
        Assert.Equal(2400, vm.PixelWidth);
        Assert.Equal(1800, vm.PixelHeight);
        Assert.Empty(vm.BuildCommands());
    }

    [Fact]
    public void UntickingResample_RevertsPixelEdits_AndKeepsThePrintSizeShown()
    {
        var vm = New(2400, 1800, 300);
        vm.Resample = true;
        vm.PixelWidth = 1200; // 4 inches at 300 PPI

        vm.Resample = false;

        Assert.Equal(2400, vm.PixelWidth);
        Assert.Equal(1800, vm.PixelHeight);
        Assert.Equal(4.0, vm.WidthInches, precision: 6);
        Assert.Equal(600, vm.Ppi, precision: 6);
        Assert.IsType<SetPpiCommand>(Assert.Single(vm.BuildCommands()));
    }

    [Fact]
    public void UntickingResample_AfterAPpiEdit_KeepsThePrintSize_AndChangesNothing()
    {
        var vm = New(2400, 1800, 300);
        vm.Resample = true;
        vm.Ppi = 150; // 8 inches held, pixels follow to 1200

        vm.Resample = false;

        Assert.Equal(8.0, vm.WidthInches, precision: 6);
        Assert.Equal(300, vm.Ppi, precision: 6);
        Assert.Empty(vm.BuildCommands());
    }

    [Fact]
    public void UntickingResample_SnapsAPpiThatOnlyRoundTripped_BackToTheOriginal()
    {
        var vm = New(1060, 752, 72);
        vm.Resample = true;
        vm.Ppi = 100; // 1060 px at 72 is 14.722 in; 14.72 in at 100 rounds to 1472 px

        vm.Resample = false;

        Assert.Equal(72, vm.Ppi);
        Assert.Empty(vm.BuildCommands());
    }

    [Fact]
    public void WithResamplingOff_BuildsOnlyASetPpiCommand()
    {
        var vm = New(2400, 1800, 300);
        vm.Resample = false;
        vm.Ppi = 150;
        var cmd = Assert.Single(vm.BuildCommands());
        Assert.IsType<SetPpiCommand>(cmd);
        Assert.Equal(2400, vm.PixelWidth);
        Assert.Equal(1800, vm.PixelHeight);
        Assert.Equal(150, vm.Ppi, precision: 6);
    }

    [Fact]
    public void WithResamplingOn_BuildsAResizeCarryingTheNewSize()
    {
        var vm = New(2400, 1800, 300);
        vm.Resample = true;
        vm.PixelWidth = 1200;
        var cmd = Assert.Single(vm.BuildCommands());
        Assert.IsType<ResizeImageCommand>(cmd);
        Assert.Equal(new SizeI(1200, 900), vm.PixelSize);
        Assert.Equal(300, vm.Ppi, precision: 6);
    }

    [Fact]
    public void ACombinedPixelAndPpiEdit_BuildsBothCommandsInOrder()
    {
        var vm = New(2400, 1800, 300);
        vm.Resample = true;
        vm.Ppi = 150; // holds the physical size, so the pixel count moves too
        var commands = vm.BuildCommands();
        Assert.Collection(commands, c => Assert.IsType<ResizeImageCommand>(c), c => Assert.IsType<SetPpiCommand>(c));
        Assert.Equal(new SizeI(1200, 900), vm.PixelSize);
        Assert.Equal(150, vm.Ppi, precision: 6);
    }

    [Fact]
    public void NoChangeAtAll_BuildsNoCommand()
    {
        // An OK that changes nothing must not create an empty history entry.
        Assert.Empty(New(2400, 1800, 300).BuildCommands());
    }

    [Fact]
    public void PastTheAxisLimit_CannotApply_AndSaysWhy()
    {
        var vm = New(2400, 1800, 300);
        vm.ConstrainProportions = false;
        vm.PixelWidth = 40_000;
        Assert.False(vm.CanApply);
        Assert.Contains("32768", vm.ValidationMessage);
    }

    [Fact]
    public void PastTheTotalPixelLimit_CannotApply()
    {
        var vm = New(2400, 1800, 300);
        vm.ConstrainProportions = false;
        vm.PixelWidth = 20_000;
        vm.PixelHeight = 20_000;
        Assert.False(vm.CanApply);
        Assert.NotNull(vm.ValidationMessage);
    }

    [Fact]
    public void TheConstructorRejectsUnusableSeeds()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ImageSizeViewModel(0, 1800, 300));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ImageSizeViewModel(2400, 1800, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ImageSizeViewModel(2400, 1800, double.NaN));
    }

    [Fact]
    public void AQuantisedEdit_StillNotifies_SoABoundFieldSnapsBack()
    {
        var vm = New(2400, 1800, 300);
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        vm.WidthInches = 8.0001; // rounds to the pixel count it already has

        Assert.Equal(2400, vm.PixelWidth);
        Assert.Contains(nameof(ImageSizeViewModel.WidthInches), raised);
    }
}
