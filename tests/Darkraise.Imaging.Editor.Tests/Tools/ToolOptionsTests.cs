using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using Darkraise.Imaging.Editor;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Tools;

public sealed class ToolOptionsTests
{
    [Fact]
    public void TheHealingBrush_HasNoOpacityOrFlow_AndAlwaysPaintsAtFullStrength()
    {
        var heal = new CloneOptionsViewModel(ToolId.HealingBrush) { Opacity = 0.3, Flow = 0.2 };
        var clone = new CloneOptionsViewModel { Opacity = 0.3, Flow = 0.2 };

        Assert.False(heal.SupportsOpacityAndFlow);
        Assert.Equal(1f, heal.ToBrushParameters().Opacity);
        Assert.Equal(1f, heal.ToBrushParameters().Flow);
        Assert.True(clone.SupportsOpacityAndFlow);
        Assert.Equal(0.3f, clone.ToBrushParameters().Opacity, 5);
    }

    [Fact]
    public void CloneOptions_ForAToolTheyDoNotServe_AreRefused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new CloneOptionsViewModel(ToolId.Brush));
    }

    [Fact]
    public void Load_RaisesPropertyChanged_AndClampsCorruptPersistedValues()
    {
        var vm = new BrushOptionsViewModel();
        var seen = new List<string?>();
        ((INotifyPropertyChanged)vm).PropertyChanged += (_, e) => seen.Add(e.PropertyName);

        vm.Load(
            new ToolOptionsSettings
            {
                Brush = new BrushOptions(Size: 1e9, Hardness: -4, Opacity: 7, Flow: 0.5),
            }
        );

        Assert.Equal(BrushOptionsViewModel.MaxSize, vm.Size);
        Assert.Equal(0.0, vm.Hardness);
        Assert.Equal(1.0, vm.Opacity); // 7 clamps to 1.0
        Assert.Equal(0.5, vm.Flow, 3);

        // Opacity's clamped value equals its 1.0 default, so Set must find no change and stay silent;
        // that only holds if the clamp runs before the equality test, not after it.
        Assert.Equal(["Size", "Hardness", "Flow"], seen);
    }

    [Fact]
    public void ToolColorState_Swap_ExchangesBothChannels_AndNotifies()
    {
        var colors = new ToolColorState();
        var seen = new List<string?>();
        ((INotifyPropertyChanged)colors).PropertyChanged += (_, e) => seen.Add(e.PropertyName);

        colors.Foreground = new ColorRgba(10, 20, 30, 255);
        colors.Background = new ColorRgba(200, 201, 202, 255);
        seen.Clear();
        colors.Swap();

        Assert.Equal(new ColorRgba(200, 201, 202, 255), colors.Foreground);
        Assert.Equal(new ColorRgba(10, 20, 30, 255), colors.Background); // a naive swap loses this one
        Assert.Equal(["Foreground", "Background"], seen);
    }

    [Fact]
    public void ToolColorState_ResetDefault_IsBlackOnWhite()
    {
        var colors = new ToolColorState
        {
            Foreground = new ColorRgba(1, 2, 3, 4),
            Background = new ColorRgba(5, 6, 7, 8),
        };

        colors.ResetDefault();

        Assert.Equal(new ColorRgba(0, 0, 0, 255), colors.Foreground);
        Assert.Equal(new ColorRgba(255, 255, 255, 255), colors.Background);
    }
}
