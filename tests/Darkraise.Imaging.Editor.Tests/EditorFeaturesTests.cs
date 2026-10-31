using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

public sealed class EditorFeaturesTests
{
    public static TheoryData<EditorFeatures, int, EditorFeatures> Bits() =>
        new()
        {
            { EditorFeatures.LayersPanel, 0, EditorFeatures.None },
            { EditorFeatures.LayerMasks, 1, EditorFeatures.LayersPanel },
            { EditorFeatures.LayerGroups, 2, EditorFeatures.LayersPanel },
            { EditorFeatures.LayerMerging, 3, EditorFeatures.LayersPanel },
            { EditorFeatures.LayerClipping, 4, EditorFeatures.LayersPanel },
            { EditorFeatures.LayerTransform, 5, EditorFeatures.LayersPanel },
            { EditorFeatures.Brush, 6, EditorFeatures.None },
            { EditorFeatures.Pencil, 7, EditorFeatures.None },
            { EditorFeatures.Eraser, 8, EditorFeatures.None },
            { EditorFeatures.PaintBucket, 9, EditorFeatures.None },
            { EditorFeatures.Gradient, 10, EditorFeatures.None },
            { EditorFeatures.Eyedropper, 11, EditorFeatures.None },
            { EditorFeatures.Fill, 12, EditorFeatures.None },
            { EditorFeatures.ColorPanel, 13, EditorFeatures.None },
            { EditorFeatures.Marquee, 14, EditorFeatures.None },
            { EditorFeatures.Lasso, 15, EditorFeatures.None },
            { EditorFeatures.MagicWand, 16, EditorFeatures.None },
            { EditorFeatures.QuickMask, 17, EditorFeatures.Brush },
            { EditorFeatures.CloneStamp, 18, EditorFeatures.None },
            { EditorFeatures.SpotHealing, 19, EditorFeatures.None },
            { EditorFeatures.HealingBrush, 20, EditorFeatures.None },
            { EditorFeatures.ContentAwareFill, 21, EditorFeatures.Fill },
            { EditorFeatures.Text, 22, EditorFeatures.None },
            { EditorFeatures.Shapes, 23, EditorFeatures.None },
            { EditorFeatures.FreeTransform, 24, EditorFeatures.None },
            { EditorFeatures.DistortPerspective, 25, EditorFeatures.None },
            { EditorFeatures.HistoryPanel, 26, EditorFeatures.None },
            { EditorFeatures.Rulers, 27, EditorFeatures.None },
            { EditorFeatures.Guides, 28, EditorFeatures.Rulers },
            { EditorFeatures.Grid, 29, EditorFeatures.None },
            { EditorFeatures.AdjustmentLayers, 30, EditorFeatures.LayersPanel },
            { EditorFeatures.Develop, 31, EditorFeatures.None },
            { EditorFeatures.Preferences, 32, EditorFeatures.None },
            { EditorFeatures.Slices, 33, EditorFeatures.None },
        };

    [Theory]
    [MemberData(nameof(Bits))]
    public void AFlagIsItsOwnBitPlusWhatItCarries(EditorFeatures flag, int bit, EditorFeatures carried)
    {
        Assert.Equal((EditorFeatures)(1L << bit) | carried, flag);
        Assert.Equal((EditorFeatures)(1L << bit), FeatureExpectations.OwnBit(flag));
    }

    [Fact]
    public void AllIsTheUnionOfTheThirtyFourFlags()
    {
        var union = EditorFeatures.None;
        foreach (var flag in FeatureExpectations.Flags)
            union |= flag;

        Assert.Equal(34, FeatureExpectations.Flags.Length);
        Assert.Equal(EditorFeatures.All, union);
        Assert.Equal(34, long.PopCount((long)EditorFeatures.All));
    }

    [Fact]
    public void EachShorthandIsTheUnionOfItsFlags()
    {
        Assert.Equal(
            EditorFeatures.LayersPanel
                | EditorFeatures.LayerMasks
                | EditorFeatures.LayerGroups
                | EditorFeatures.LayerMerging
                | EditorFeatures.LayerClipping
                | EditorFeatures.LayerTransform,
            EditorFeatures.Layers
        );
        Assert.Equal(
            EditorFeatures.Brush
                | EditorFeatures.Pencil
                | EditorFeatures.Eraser
                | EditorFeatures.PaintBucket
                | EditorFeatures.Gradient
                | EditorFeatures.Eyedropper
                | EditorFeatures.Fill
                | EditorFeatures.ColorPanel,
            EditorFeatures.Painting
        );
        Assert.Equal(
            EditorFeatures.Marquee | EditorFeatures.Lasso | EditorFeatures.MagicWand | EditorFeatures.QuickMask,
            EditorFeatures.Selections
        );
        Assert.Equal(
            EditorFeatures.CloneStamp
                | EditorFeatures.SpotHealing
                | EditorFeatures.HealingBrush
                | EditorFeatures.ContentAwareFill,
            EditorFeatures.Retouching
        );
        Assert.Equal(EditorFeatures.FreeTransform | EditorFeatures.DistortPerspective, EditorFeatures.Transform);
        Assert.Equal(EditorFeatures.Rulers | EditorFeatures.Guides | EditorFeatures.Grid, EditorFeatures.GuidesAndGrid);
    }

    [Fact]
    public void RemovingADependency_TurnsOffTheFlagsThatCarryIt()
    {
        var withoutPanel = EditorFeatures.All & ~EditorFeatures.LayersPanel;

        Assert.False(withoutPanel.HasFlag(EditorFeatures.LayerMasks));
        Assert.False(withoutPanel.HasFlag(EditorFeatures.AdjustmentLayers));
        Assert.True(withoutPanel.HasFlag(EditorFeatures.Brush));
    }
}
