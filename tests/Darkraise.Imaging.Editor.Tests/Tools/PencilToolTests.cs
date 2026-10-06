using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Tools;

/// <summary>
/// FR-TOOL-02's pencil clause: "brush, pencil (hard-edged, no anti-aliasing), and eraser".
///
/// <para>
/// <b>What was actually missing.</b> The M1 audit recorded the pencil as "fully built in the engine, no
/// app-side path", which implies a rail slot waiting to be wired. There was no slot: <c>ToolId</c> had
/// eighteen members and none of them was <c>Pencil</c>. The engine half was real —
/// <c>BrushToolKind.Pencil</c> routes to <c>PencilApplier</c> on the layer path and the mask path
/// alike, and the engine suite already proves the hard edge
/// (<c>BrushStrokeTests.Pencil_DiagonalStroke_ProducesNoIntermediateEdgePixels</c> and a golden). So
/// nothing here re-proves the pixels; what these pin is the SEAM, which is the part that can be silently
/// wrong.
/// </para>
/// </summary>
public sealed class PencilToolTests
{
    private static CanvasPointerEvent At(double x, double y) =>
        new(new PointD(x, y), new PointD(x, y), PointerButton.Left, KeyModifiers.None, 1);

    private static ToolManager NewManager()
    {
        var view = new CanvasViewState(1.0, new PointD(0, 0));
        return new ToolManager(
            new CommandDispatcher(),
            new ToolContext(() => view, _ => { }, new ToolColorState(), () => null, () => null)
        );
    }

    /// <summary>
    /// Photoshop pairs the pencil with the brush under B, and the rail's <c>Variants</c> mechanism —
    /// already carrying marquee and lasso — is what expresses that. A repeat press advances, which is
    /// the only way the pencil is reachable, so it is asserted rather than assumed.
    /// </summary>
    [Fact]
    public void ThePencilSharesTheBrushGroup_AndARepeatPressOfBReachesIt()
    {
        var mgr = NewManager();
        var group = mgr.Rail.Single(g => g.Key == "B");

        // .ToArray() deliberately: comparing against the ImmutableArray directly picks an xUnit overload
        // that reports "Collections differ" while printing two identical sequences.
        Assert.Equal([ToolId.Brush, ToolId.Pencil], group.Variants.ToArray());

        mgr.SelectGroup("B");
        Assert.Equal(ToolId.Brush, mgr.Active.Id);
        mgr.SelectGroup("B");
        Assert.Equal(ToolId.Pencil, mgr.Active.Id);
    }

    /// <summary>
    /// The assertion the whole change rests on. Every other test in this file passes just as well with
    /// the pencil wired to <c>BrushToolKind.Brush</c> — the rail slot would be there, the options would
    /// persist, the tool would paint — and the person would get an anti-aliased brush under a pencil
    /// icon. This reads the kind off the stroke the port was actually asked for.
    /// </summary>
    [Fact]
    public void SelectingThePencil_SendsThePencilKindToThePaintPort_NotTheBrushKind()
    {
        var port = new RecordingPaintPort();
        var tool = new BrushToolController(
            ToolId.Pencil,
            BrushToolKind.Pencil,
            new BrushOptionsViewModel(ToolId.Pencil)
        );
        tool.Activate(
            new ToolContext(
                () => new CanvasViewState(1.0, new PointD(0, 0)),
                _ => { },
                new ToolColorState(),
                () => port,
                () => new LayerId(3)
            )
        );

        tool.PointerDown(At(10, 10));
        tool.PointerMove(At(20, 15));
        tool.PointerUp(At(20, 15));

        Assert.NotNull(port.LastSpec);
        Assert.Equal(BrushToolKind.Pencil, port.LastSpec!.Tool);
    }

    /// <summary>
    /// The manager builds the controller, so the mapping is worth pinning separately from the controller
    /// above: a rail slot that resolved to <c>PlaceholderToolController</c> would satisfy the rail test
    /// and paint nothing at all.
    /// </summary>
    [Fact]
    public void TheManagerGivesThePencilARealBrushController_NotAPlaceholder()
    {
        var mgr = NewManager();

        mgr.SelectGroup("B");
        mgr.SelectGroup("B");

        Assert.IsType<BrushToolController>(mgr.Active, exactMatch: false);
    }

    /// <summary>
    /// Hardness is meaningless for a pencil: <c>PencilApplier</c> stamps through
    /// <c>TipStamp.Run(antiAliased: false)</c>, which takes <c>DabTip.Threshold</c> and never reads
    /// <c>TipHardness</c>. A slider that moves and changes nothing is the defect class this project
    /// keeps removing, so the view-model says so and the options bar asks it.
    /// </summary>
    [Theory]
    [InlineData(ToolId.Brush, true)]
    [InlineData(ToolId.Eraser, true)]
    [InlineData(ToolId.Pencil, false)]
    public void OnlyTheAntiAliasedToolsOfferHardness(ToolId id, bool expected) =>
        Assert.Equal(expected, new BrushOptionsViewModel(id).SupportsHardness);
}
