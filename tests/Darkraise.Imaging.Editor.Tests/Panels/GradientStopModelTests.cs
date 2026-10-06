using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Panels;

/// <summary>
/// The gradient stop editor's model (FR-TOOL-06). Every invariant lives here rather than in the control,
/// for <c>CurveModel</c>'s reason: an invalid gradient must be unconstructable by dragging, not merely
/// rejected once something tries to render it.
/// </summary>
public sealed class GradientStopModelTests
{
    private static readonly ColorRgba Black = new(0, 0, 0, 255);
    private static readonly ColorRgba White = new(255, 255, 255, 255);
    private static readonly ColorRgba Red = new(255, 0, 0, 255);

    private static GradientStopModel New() => new(Black, White);

    [Fact]
    public void ItStartsAsATwoStopRampBetweenTheColoursItWasGiven()
    {
        var model = New();

        Assert.Equal(2, model.Colors.Stops.Count);
        Assert.Equal(0.0, model.Colors.Stops[0].Position);
        Assert.Equal(Black, model.Colors.Stops[0].Value);
        Assert.Equal(1.0, model.Colors.Stops[1].Position);
        Assert.Equal(White, model.Colors.Stops[1].Value);
        // The alpha track starts fully opaque at both ends, which is a gradient that hides nothing.
        Assert.Equal(2, model.Alphas.Stops.Count);
        Assert.All(model.Alphas.Stops, s => Assert.Equal(1.0, s.Value));
    }

    [Fact]
    public void AStopIsInsertedInPositionOrder()
    {
        var model = New();

        var id = model.Colors.Add(0.5, Red);

        Assert.NotNull(id);
        Assert.Equal([0.0, 0.5, 1.0], model.Colors.Stops.Select(s => s.Position));
        Assert.Equal(Red, model.Colors.Stops[1].Value);
    }

    /// <summary>
    /// Dragging one stop past another must REORDER the track, not corrupt it. An implementation that
    /// only rewrote the position in place would leave the list unsorted, and every consumer of it —
    /// the sampler included — assumes sorted.
    /// </summary>
    [Fact]
    public void DraggingAStopPastAnotherReordersTheTrack()
    {
        var model = New();
        var middle = model.Colors.Add(0.25, Red)!.Value;
        // A stop to CROSS. Without one, moving to 0.75 leaves the list sorted by luck, and an
        // implementation that only rewrote the position in place would pass.
        model.Colors.Add(0.5, White);

        Assert.True(model.Colors.Move(middle, 0.75));

        Assert.Equal([0.0, 0.5, 0.75, 1.0], model.Colors.Stops.Select(s => s.Position));
        Assert.Equal(Red, model.Colors.Stops[2].Value);
    }

    /// <summary>
    /// A refused move must leave the stop exactly where it was. Removing first and undoing on collision
    /// is how a refused drag loses the position it was refusing to leave.
    /// </summary>
    [Fact]
    public void ARefusedMoveLeavesTheStopWhereItWas()
    {
        var model = New();
        var middle = model.Colors.Add(0.5, Red)!.Value;

        Assert.False(model.Colors.Move(middle, 1.0)); // collides with the end stop

        Assert.Equal([0.0, 0.5, 1.0], model.Colors.Stops.Select(s => s.Position));
    }

    [Fact]
    public void TwoStopsCannotShareAPosition()
    {
        var model = New();

        Assert.Null(model.Colors.Add(0.0, Red));
        Assert.Null(model.Colors.Add(1.0, Red));
        Assert.Equal(2, model.Colors.Stops.Count);
    }

    [Fact]
    public void ATrackNeverFallsBelowTwoStops()
    {
        var model = New();
        var middle = model.Colors.Add(0.5, Red)!.Value;

        Assert.True(model.Colors.Remove(middle));
        Assert.False(model.Colors.Remove(model.Colors.Stops[0].Id));
        Assert.False(model.Colors.Remove(model.Colors.Stops[1].Id));
        Assert.Equal(2, model.Colors.Stops.Count);
    }

    [Fact]
    public void ATrackNeverGrowsBeyondItsCap()
    {
        var model = New();
        for (int i = 1; i < GradientStopTrack<ColorRgba>.MaxStops - 1; i++)
            Assert.NotNull(model.Colors.Add(i / 20.0, Red));

        Assert.Equal(GradientStopTrack<ColorRgba>.MaxStops, model.Colors.Stops.Count);
        Assert.Null(model.Colors.Add(0.99, Red));
    }

    /// <summary>
    /// Clamped to the range <c>GradientSampler</c> itself clamps to, so what the editor shows is what
    /// the renderer will do rather than something it will quietly correct.
    /// </summary>
    [Fact]
    public void TheMidpointIsClampedToWhatTheSamplerAccepts()
    {
        var model = New();
        var first = model.Colors.Stops[0].Id;

        Assert.True(model.Colors.SetMidpoint(first, 5.0));
        Assert.Equal(0.999, model.Colors.Stops[0].Midpoint, 6);

        Assert.True(model.Colors.SetMidpoint(first, -1.0));
        Assert.Equal(0.001, model.Colors.Stops[0].Midpoint, 6);
    }

    [Fact]
    public void TheTwoTracksAreIndependent()
    {
        var model = New();

        model.Colors.Add(0.5, Red);

        // Adding a colour stop must not invent an alpha stop: the engine combines the tracks
        // multiplicatively and they need not share positions.
        Assert.Equal(3, model.Colors.Stops.Count);
        Assert.Equal(2, model.Alphas.Stops.Count);
    }

    [Fact]
    public void EveryEditRaisesChangedOnce()
    {
        var model = New();
        int changes = 0;
        model.Changed += () => changes++;

        var id = model.Colors.Add(0.5, Red)!.Value;
        Assert.Equal(1, changes);
        model.Colors.Move(id, 0.6);
        Assert.Equal(2, changes);
        model.Colors.SetValue(id, White);
        Assert.Equal(3, changes);
        model.Colors.SetMidpoint(id, 0.3);
        Assert.Equal(4, changes);
        model.Alphas.Add(0.5, 0.5);
        Assert.Equal(5, changes);
        model.Colors.Remove(id);
        Assert.Equal(6, changes);
    }

    [Fact]
    public void TheSpecItBuildsCarriesBothTracks()
    {
        var model = New();
        model.Colors.Add(0.5, Red);
        model.Alphas.Add(0.25, 0.0);

        var spec = model.BuildSpec();

        Assert.Equal(3, spec.ColorStops.Length);
        Assert.Equal(3, spec.AlphaStops.Length);
        Assert.Equal(0.5f, spec.ColorStops[1].Position);
        Assert.Equal(Red, spec.ColorStops[1].Color);
        Assert.Equal(0.25f, spec.AlphaStops[1].Position);
        Assert.Equal(0f, spec.AlphaStops[1].Alpha);
    }

    [Fact]
    public void ResetSortsWhateverItIsGiven()
    {
        var model = New();

        model.Colors.Reset([(0.9, Red, 0.5), (0.1, Black, 0.25), (0.5, White, 0.75)]);

        Assert.Equal([0.1, 0.5, 0.9], model.Colors.Stops.Select(s => s.Position));
        Assert.Equal(0.25, model.Colors.Stops[0].Midpoint, 6);
    }

    [Fact]
    public void ResetRefusesATrackThatWouldNotBeAGradient()
    {
        var model = New();

        model.Colors.Reset([(0.5, Red, 0.5)]);

        Assert.Equal(2, model.Colors.Stops.Count);
        Assert.Equal(Black, model.Colors.Stops[0].Value);
    }
}
