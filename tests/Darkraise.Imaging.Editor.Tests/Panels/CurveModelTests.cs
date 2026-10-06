using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Panels;

public sealed class CurveModelTests
{
    [Fact]
    public void NewModel_IsTheIdentityRamp_InTheUnitDomain()
    {
        var model = new CurveModel();

        Assert.True(model.IsIdentity);
        Assert.Equal(
            [new PointD(0, 0), new PointD(1, 1)],
            model.Points.Select(p => p.Position).ToArray()
        );
        model.ToDefinition().Validate(); // the engine's own rule, not a restatement of it
    }

    [Fact]
    public void AddPoint_StopsAtSixteen()
    {
        var model = new CurveModel();
        for (int i = 1; i <= CurveModel.MaxPoints - 2; i++)
            Assert.NotNull(model.AddPoint(new PointD(i / 20.0, 0.5)));

        Assert.Equal(CurveModel.MaxPoints, model.Points.Count);
        Assert.Null(model.AddPoint(new PointD(0.95, 0.5))); // CurveDefinition.Validate caps at 16
        Assert.Equal(CurveModel.MaxPoints, model.Points.Count);
        model.ToDefinition().Validate();
    }

    [Fact]
    public void AddPoint_RejectsADuplicateX()
    {
        var model = new CurveModel();
        Assert.NotNull(model.AddPoint(new PointD(0.5, 0.5)));

        Assert.Null(model.AddPoint(new PointD(0.5, 0.9))); // x must be strictly increasing
        // The scan stops before an equal x, so only the left-hand neighbour check sees this one.
        Assert.Null(model.AddPoint(new PointD(0.50005, 0.9)));
        Assert.Equal(3, model.Points.Count);
    }

    [Fact]
    public void AddPoint_KeepsXAndYOnTheirOwnAxes()
    {
        var model = new CurveModel();
        var id = model.AddPoint(new PointD(0.3, 0.8))!.Value;

        Assert.Equal(new PointD(0.3, 0.8), model.Points.Single(p => p.Id == id).Position);
    }

    [Fact]
    public void AddPoint_ClampsIntoTheUnitDomain()
    {
        var model = new CurveModel();

        // An x past the top of the domain clamps onto the (1,1) endpoint and is refused as a
        // duplicate; in a [0,255] editor it lands beyond it and Validate throws on mouse-up.
        Assert.Null(model.AddPoint(new PointD(5, 0.5)));

        var id = model.AddPoint(new PointD(0.3, 7))!.Value;
        Assert.Equal(new PointD(0.3, 1), model.Points.Single(p => p.Id == id).Position);
        model.ToDefinition().Validate();
    }

    [Fact]
    public void MovePoint_ClampsToTheUnitDomainAndStaysBetweenItsNeighbours()
    {
        var model = new CurveModel();
        var id = model.AddPoint(new PointD(0.25, 0.25))!.Value;
        var other = model.AddPoint(new PointD(0.75, 0.75))!.Value;

        Assert.True(model.MovePoint(id, new PointD(999, -50)));

        var moved = model.Points.Single(p => p.Id == id).Position;
        Assert.InRange(moved.X, 0, 0.75); // never past its right neighbour
        Assert.Equal(0, moved.Y); // clamped into [0,1], not [0,255]
        Assert.Equal(0.75, model.Points.Single(p => p.Id == other).Position.X);

        // The low side alone cannot see a widened domain: -50 clamps to 0 whether the ceiling is
        // 1 or 255. Cross the top of the range in both axes.
        Assert.True(model.MovePoint(id, new PointD(0.3, 5)));
        Assert.Equal(1, model.Points.Single(p => p.Id == id).Position.Y);

        var last = model.Points[^1].Id; // the (1,1) endpoint: its x ceiling is the domain's, not a neighbour's
        Assert.True(model.MovePoint(last, new PointD(999, 0.5)));
        Assert.Equal(1, model.Points.Single(p => p.Id == last).Position.X);
        model.ToDefinition().Validate();
    }

    [Fact]
    public void PointIdsSurviveInsertions()
    {
        var model = new CurveModel();
        var id = model.AddPoint(new PointD(0.6, 0.6))!.Value;
        model.AddPoint(new PointD(0.2, 0.2)); // inserted before it

        Assert.True(model.MovePoint(id, new PointD(0.6, 0.9)));
        Assert.Equal(0.9, model.Points.Single(p => p.Id == id).Position.Y);
    }

    [Fact]
    public void RemovePoint_WillNotDropBelowTwoPoints()
    {
        var model = new CurveModel();
        var id = model.AddPoint(new PointD(0.5, 0.5))!.Value;

        Assert.True(model.RemovePoint(id));
        Assert.False(model.RemovePoint(model.Points[0].Id)); // 2 is the engine's floor
        Assert.Equal(2, model.Points.Count);
    }

    [Fact]
    public void EditorState_EmitsNullForUntouchedChannels()
    {
        var state = new CurvesEditorState();
        Assert.Null(state.ToParameters().Composite);

        state.ActiveChannel = CurveChannel.Red;
        state.Active.AddPoint(new PointD(0.4, 0.6));

        var parameters = state.ToParameters();
        Assert.NotNull(parameters.Red);
        Assert.Null(parameters.Composite);
        Assert.Null(parameters.Green);
        Assert.Null(parameters.Blue);
        parameters.Validate();
    }

    [Fact]
    public void EditorState_KeepsTheFourChannelsOnTheirOwnSlots()
    {
        // CurvesParameters' four nullable slots and CurvesEditorState's four CurveModel properties are
        // adjacent and same-typed in the same order, so a swap anywhere along the mapping is silent:
        // the user edits Green and the engine receives Blue. Every channel therefore gets a curve that
        // is distinct in both axes, and every channel is asserted on both legs of the round trip.
        var state = new CurvesEditorState();
        state.LoadFrom(
            new CurvesParameters(Bend(0.1, 0.9), Bend(0.2, 0.8), Bend(0.3, 0.7), Bend(0.4, 0.6))
        );

        Assert.Equal(new PointD(0.1, 0.9), state.Composite.Points[1].Position);
        Assert.Equal(new PointD(0.2, 0.8), state.Red.Points[1].Position);
        Assert.Equal(new PointD(0.3, 0.7), state.Green.Points[1].Position);
        Assert.Equal(new PointD(0.4, 0.6), state.Blue.Points[1].Position);

        var round = state.ToParameters();
        Assert.Equal(new PointD(0.1, 0.9), round.Composite!.Points[1]);
        Assert.Equal(new PointD(0.2, 0.8), round.Red!.Points[1]);
        Assert.Equal(new PointD(0.3, 0.7), round.Green!.Points[1]);
        Assert.Equal(new PointD(0.4, 0.6), round.Blue!.Points[1]);
        round.Validate();
    }

    [Fact]
    public void EditorState_ActiveFollowsEveryChannel()
    {
        // Seeded with four distinct curves so a mis-routed arm names the channel it actually reached
        // instead of printing two indistinguishable identity ramps.
        var state = new CurvesEditorState();
        state.LoadFrom(
            new CurvesParameters(Bend(0.1, 0.9), Bend(0.2, 0.8), Bend(0.3, 0.7), Bend(0.4, 0.6))
        );

        Assert.Equal(new PointD(0.1, 0.9), state.Active.Points[1].Position); // the default
        Assert.Same(state.Composite, state.Active);

        state.ActiveChannel = CurveChannel.Red;
        Assert.Equal(new PointD(0.2, 0.8), state.Active.Points[1].Position);
        Assert.Same(state.Red, state.Active);

        state.ActiveChannel = CurveChannel.Green;
        Assert.Equal(new PointD(0.3, 0.7), state.Active.Points[1].Position);
        Assert.Same(state.Green, state.Active);

        state.ActiveChannel = CurveChannel.Blue;
        Assert.Equal(new PointD(0.4, 0.6), state.Active.Points[1].Position);
        Assert.Same(state.Blue, state.Active);

        state.ActiveChannel = CurveChannel.Composite;
        Assert.Same(state.Composite, state.Active);
    }

    [Fact]
    public void EveryAcceptedMutation_RaisesChangedExactlyOnce()
    {
        // The D1 curve painter repaints off this event; a dropped raise leaves a stale curve on screen.
        var model = new CurveModel();
        int raised = 0;
        model.Changed += () => raised++;

        var id = model.AddPoint(new PointD(0.4, 0.7))!.Value;
        Assert.Equal(1, raised);

        Assert.True(model.MovePoint(id, new PointD(0.45, 0.75)));
        Assert.Equal(2, raised);

        Assert.True(model.RemovePoint(id));
        Assert.Equal(3, raised);

        model.LoadFrom(Bend(0.6, 0.2));
        Assert.Equal(4, raised);
    }

    [Fact]
    public void ARefusedMutation_RaisesNothing()
    {
        var model = new CurveModel();
        model.LoadFrom(Bend(0.6, 0.2));
        int raised = 0;
        model.Changed += () => raised++;

        Assert.Null(model.AddPoint(new PointD(0.6, 0.9))); // duplicate x
        Assert.False(model.MovePoint(new CurvePointId(9999), new PointD(0.5, 0.5))); // unknown id
        Assert.False(model.RemovePoint(new CurvePointId(9999)));

        Assert.Equal(0, raised);
    }

    private static CurveDefinition Bend(double x, double y) =>
        new([new PointD(0, 0), new PointD(x, y), new PointD(1, 1)]);
}
