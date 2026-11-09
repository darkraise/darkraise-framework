using System.Reflection;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Dialogs;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Ops.Paint.Commands;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Dialogs;

/// <summary>
/// What <c>Edit ▸ Fill…</c> asks for (FR-SEL-01). The dialog itself cannot be tested headlessly; the
/// part worth testing is which of three sources a colour resolves from, which is why that lives in a
/// view-model rather than in the click handler.
/// </summary>
public sealed class FillViewModelTests
{
    private static readonly ColorRgba Red = new(255, 0, 0, 255);
    private static readonly ColorRgba Blue = new(0, 0, 255, 255);
    private static readonly ColorRgba Green = new(0, 255, 0, 255);

    private static ToolColorState Colors() => new() { Foreground = Red, Background = Blue };

    [Theory]
    [InlineData(FillSource.Foreground)]
    [InlineData(FillSource.Background)]
    [InlineData(FillSource.Custom)]
    public void EachSourceResolvesToItsOwnColour(FillSource source)
    {
        var vm = new FillViewModel { Source = source, CustomColor = Green };

        var resolved = vm.ResolveColor(Colors());

        Assert.Equal(
            source switch
            {
                FillSource.Foreground => Red,
                FillSource.Background => Blue,
                _ => Green,
            },
            resolved
        );
    }

    /// <summary>
    /// Resolved against the LIVE colours, not a copy taken when the dialog opened. A person can change
    /// the foreground from the colour panel with this up, and the fill they confirm should be the
    /// colour they can see.
    /// </summary>
    [Fact]
    public void TheForegroundIsReadWhenTheFillIsConfirmedNotWhenItWasChosen()
    {
        var colors = Colors();
        var vm = new FillViewModel { Source = FillSource.Foreground };
        Assert.Equal(Red, vm.ResolveColor(colors));

        colors.Foreground = Green;

        Assert.Equal(Green, vm.ResolveColor(colors));
    }

    [Fact]
    public void ItBuildsOneFillCommand()
    {
        var vm = new FillViewModel { Source = FillSource.Background, Opacity = 0.4 };

        var command = vm.BuildCommand(new LayerId(3), Colors());

        Assert.IsType<FillSelectionCommand>(command);
        Assert.Equal("Fill", command.DisplayName);
    }

    [Fact]
    public void AFillOnTheFocusedMask_BuildsAMaskFill()
    {
        var vm = new FillViewModel();

        var command = vm.BuildCommand(new LayerId(3), Colors(), PaintTargetKind.LayerMask);

        var target = typeof(FillSelectionCommand)
            .GetFields(BindingFlags.NonPublic | BindingFlags.Instance)
            .Single(f => f.FieldType == typeof(PaintTargetKind));
        Assert.Equal(PaintTargetKind.LayerMask, target.GetValue(command));
    }

    [Fact]
    public void OpacityIsClampedToTheUnitRange()
    {
        var vm = new FillViewModel { Opacity = 4.0 };
        Assert.Equal(1.0, vm.Opacity);

        vm.Opacity = -1.0;
        Assert.Equal(0.0, vm.Opacity);
    }

    [Fact]
    public void AContentAwareChoiceBuildsARequestCarryingItsOptions()
    {
        var vm = new FillViewModel
        {
            Source = FillSource.ContentAware,
            SampleAllLayers = true,
            Opacity = 0.5,
        };

        var request = vm.BuildContentAwareRequest(new LayerId(3));

        Assert.True(vm.IsContentAware);
        Assert.Equal(new LayerId(3), request.Target);
        Assert.True(request.SampleAllLayers);
        Assert.Equal(0.5f, request.Opacity);
    }

    [Fact]
    public void AColourChoiceIsNotContentAware() =>
        Assert.False(new FillViewModel { Source = FillSource.Background }.IsContentAware);
}
