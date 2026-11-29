using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

/// <summary>Spec §4.2 and §5.3: a disabled ruler, guide or grid flag reads as off, whatever the settings hold.</summary>
public sealed class GuidesAndGridFeatureTests
{
    private static void EverythingVisible(IEditorSettingsStore settings) =>
        settings.Update(s =>
            s with
            {
                View = s.View with { RulersVisible = true, GuidesVisible = true, GridVisible = true, SnapEnabled = true },
            }
        );

    [EditorFact]
    public async Task WithNoFeatures_RulersGuidesAndGridAreAbsent_WhateverTheSettingsHold()
    {
        await using var h = new EditorTestHost(EverythingVisible, EditorFeatures.None);
        var workspace = h.AddWorkspace();
        await h.OpenAsync(MinimalHostTests.Fixture());

        Assert.False(workspace.RulerTop.Visible);
        Assert.False(workspace.RulerLeft.Visible);
        Assert.Null(workspace.Canvas.Guides);
        Assert.Null(workspace.Canvas.Grid);

        h.Settings.Update(s => s with { View = s.View with { RulersVisible = false } });
        h.Settings.Update(s => s with { View = s.View with { RulersVisible = true } });

        Assert.False(workspace.RulerTop.Visible);
        Assert.False(workspace.RulerLeft.Visible);
        Assert.True(h.Settings.Current.View.GuidesVisible);
        Assert.True(h.Settings.Current.View.GridVisible);
    }

    [EditorTheory]
    [InlineData(EditorFeatures.Rulers, true, false, false)]
    [InlineData(EditorFeatures.Guides, true, true, false)]
    [InlineData(EditorFeatures.Grid, false, false, true)]
    [InlineData(EditorFeatures.GuidesAndGrid, true, true, true)]
    public async Task EachFlagBuildsItsOwnPart(EditorFeatures features, bool rulers, bool guides, bool grid)
    {
        await using var h = new EditorTestHost(EverythingVisible, features);
        var workspace = h.AddWorkspace();
        await h.OpenAsync(MinimalHostTests.Fixture());

        Assert.Equal(rulers, workspace.RulerTop.Visible);
        Assert.Equal(rulers, workspace.RulerLeft.Visible);
        Assert.Equal(guides, workspace.Canvas.Guides is not null);
        Assert.Equal(grid, workspace.Canvas.Grid is not null);
    }

    [EditorFact]
    public async Task WithRulers_ASettingsWriteStillHidesAndShowsThem()
    {
        await using var h = new EditorTestHost(EverythingVisible, EditorFeatures.Rulers);
        var workspace = h.AddWorkspace();

        h.Settings.Update(s => s with { View = s.View with { RulersVisible = false } });
        Assert.False(workspace.RulerTop.Visible);

        h.Settings.Update(s => s with { View = s.View with { RulersVisible = true } });
        Assert.True(workspace.RulerTop.Visible);
        Assert.True(workspace.RulerLeft.Visible);
    }

    [EditorTheory]
    [InlineData(EditorFeatures.None, 101, 101)]
    [InlineData(EditorFeatures.Grid, 100, 100)]
    public async Task SnappingToTheGridNeedsTheGridFlag(EditorFeatures features, double x, double y)
    {
        await using var h = new EditorTestHost(EverythingVisible, features);
        var workspace = h.AddWorkspace();
        await h.OpenAsync(MinimalHostTests.Fixture());

        var snapped = workspace.Tools.Context.Snap!(new PointD(101, 101));

        Assert.Equal(new PointD(x, y), snapped);
    }
}
