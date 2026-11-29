using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

public sealed class PropertiesFollowHistoryTests
{
    private static LayerRowInfo Adjustment(BrightnessContrastParameters parameters) =>
        new(
            new LayerId(1),
            LayerId.Root,
            0,
            "Brightness/Contrast",
            IsVisible: true,
            1f,
            BlendMode.Normal,
            LayerLocks.None,
            HasMask: false,
            ClipsToBelow: false,
            EffectCount: 0,
            IsGroup: false,
            AdjustmentKind.BrightnessContrast,
            parameters
        );

    [EditorFact]
    public async Task AnUndoneAdjustmentEdit_ReachesTheOpenPropertiesPanel()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        var surface = new FakeDocumentSurface();
        surface.LayerTree.Publish([Adjustment(new BrightnessContrastParameters(50, 0))]);
        h.Documents.Add(new EditorDocument(surface, "a.png", post: action => action()));
        var properties = workspace.PropertiesModelForTest!;
        Assert.Equal(new BrightnessContrastParameters(50, 0), properties.Parameters);

        surface.LayerTree.Publish([Adjustment(new BrightnessContrastParameters(0, 0))]);

        Assert.Equal(new BrightnessContrastParameters(0, 0), properties.Parameters);
    }
}
