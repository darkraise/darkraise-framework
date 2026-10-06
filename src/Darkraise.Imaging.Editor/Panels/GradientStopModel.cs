using System.Collections.Immutable;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Primitives;
using GradientSpec = Darkraise.Imaging.Ops.Paint.GradientSpec;

namespace Darkraise.Imaging.Editor.Panels;

/// <summary>A stable handle for one stop; indices shift as stops are inserted, ids do not.</summary>
public readonly record struct GradientStopId(int Value);

/// <summary>One stop on either track: where it sits, what it carries, and its skew toward the next.</summary>
public readonly record struct GradientStop<TValue>(
    GradientStopId Id,
    double Position,
    TValue Value,
    double Midpoint
);

/// <summary>
/// One track of the gradient editor — the colour stops or the alpha stops, which the engine keeps
/// INDEPENDENT of one another (they need not share positions, and are combined multiplicatively at
/// evaluation).
///
/// <para>Modelled on <see cref="CurveModel"/> and for its reason: the invariants live here rather than
/// in the control, so an invalid gradient cannot be constructed by dragging. Positions are 0..1 and
/// strictly increasing; a track never falls below two stops, because a gradient between one colour and
/// nothing is not a gradient.</para>
/// </summary>
public sealed class GradientStopTrack<TValue>
{
    public const int MaxStops = 16;
    public const int MinStops = 2;

    /// <summary>
    /// Two stops cannot share a position. Far below one pixel of a rendered ramp, so it never blocks a
    /// real drag; it only keeps the sequence strictly increasing — <see cref="CurveModel"/>'s own rule.
    /// </summary>
    private const double MinSeparation = 1e-4;

    private readonly List<GradientStop<TValue>> _stops = [];
    private int _nextId;

    public GradientStopTrack(TValue first, TValue last)
    {
        _stops.Add(new GradientStop<TValue>(new GradientStopId(_nextId++), 0.0, first, 0.5));
        _stops.Add(new GradientStop<TValue>(new GradientStopId(_nextId++), 1.0, last, 0.5));
    }

    public IReadOnlyList<GradientStop<TValue>> Stops => _stops;

    public event Action? Changed;

    /// <summary>Null when the track is full or the position collides with a neighbour.</summary>
    public GradientStopId? Add(double position, TValue value)
    {
        if (_stops.Count >= MaxStops)
            return null;
        double p = Math.Clamp(position, 0.0, 1.0);
        int index = 0;
        while (index < _stops.Count && _stops[index].Position < p)
            index++;
        if (Collides(index - 1, p) || Collides(index, p))
            return null;
        var id = new GradientStopId(_nextId++);
        _stops.Insert(index, new GradientStop<TValue>(id, p, value, 0.5));
        Changed?.Invoke();
        return id;
    }

    /// <summary>
    /// Moves a stop, keeping the track sorted. The stop is re-seated rather than merely re-valued, so
    /// dragging one stop past another reorders the track instead of corrupting it.
    /// </summary>
    public bool Move(GradientStopId id, double position)
    {
        int from = IndexOf(id);
        if (from < 0)
            return false;
        double p = Math.Clamp(position, 0.0, 1.0);

        // Checked against every OTHER stop BEFORE anything is removed, so a refused move needs no
        // rollback. Removing first and undoing on collision is how a refused drag loses the position it
        // was refusing to leave.
        for (int i = 0; i < _stops.Count; i++)
            if (i != from && Math.Abs(_stops[i].Position - p) < MinSeparation)
                return false;

        var stop = _stops[from] with { Position = p };
        _stops.RemoveAt(from);
        int index = 0;
        while (index < _stops.Count && _stops[index].Position < p)
            index++;
        _stops.Insert(index, stop);
        Changed?.Invoke();
        return true;
    }

    public bool SetValue(GradientStopId id, TValue value)
    {
        int index = IndexOf(id);
        if (index < 0)
            return false;
        _stops[index] = _stops[index] with { Value = value };
        Changed?.Invoke();
        return true;
    }

    /// <summary>
    /// The skew toward the NEXT stop: 0.5 is an even blend. Clamped to the range
    /// <c>GradientSampler</c> itself clamps to, so what the editor shows is what the renderer will do.
    /// </summary>
    public bool SetMidpoint(GradientStopId id, double midpoint)
    {
        int index = IndexOf(id);
        if (index < 0)
            return false;
        _stops[index] = _stops[index] with { Midpoint = Math.Clamp(midpoint, 0.001, 0.999) };
        Changed?.Invoke();
        return true;
    }

    /// <summary>False at the floor: a track of one stop is a flat colour, not a gradient.</summary>
    public bool Remove(GradientStopId id)
    {
        if (_stops.Count <= MinStops)
            return false;
        int index = IndexOf(id);
        if (index < 0)
            return false;
        _stops.RemoveAt(index);
        Changed?.Invoke();
        return true;
    }

    public void Reset(IEnumerable<(double Position, TValue Value, double Midpoint)> stops)
    {
        ArgumentNullException.ThrowIfNull(stops);
        var ordered = stops.OrderBy(s => s.Position).ToList();
        if (ordered.Count < MinStops)
            return;
        _stops.Clear();
        foreach (var (position, value, midpoint) in ordered.Take(MaxStops))
            _stops.Add(
                new GradientStop<TValue>(
                    new GradientStopId(_nextId++),
                    Math.Clamp(position, 0.0, 1.0),
                    value,
                    Math.Clamp(midpoint, 0.001, 0.999)
                )
            );
        Changed?.Invoke();
    }

    private int IndexOf(GradientStopId id)
    {
        for (int i = 0; i < _stops.Count; i++)
            if (_stops[i].Id == id)
                return i;
        return -1;
    }

    private bool Collides(int index, double position) =>
        index >= 0
        && index < _stops.Count
        && Math.Abs(_stops[index].Position - position) < MinSeparation;
}

/// <summary>
/// The gradient the editor is editing (FR-TOOL-06): two independent tracks and the spec they build.
///
/// <para><b>It edits a VALUE, not a document.</b> Nothing here issues a command or touches a port, which
/// is what keeps the whole editor testable headlessly and keeps a gradient drag to the one undo step its
/// commit already spends.</para>
/// </summary>
public sealed class GradientStopModel
{
    public GradientStopModel(ColorRgba from, ColorRgba to)
    {
        Colors = new GradientStopTrack<ColorRgba>(from, to);
        Alphas = new GradientStopTrack<double>(1.0, 1.0);
        Colors.Changed += () => Changed?.Invoke();
        Alphas.Changed += () => Changed?.Invoke();
    }

    public GradientStopTrack<ColorRgba> Colors { get; }

    public GradientStopTrack<double> Alphas { get; }

    public event Action? Changed;

    /// <summary>
    /// The engine's own type — <c>Ops.Paint.GradientSpec</c>, the one the renderer consumes. Positions
    /// and midpoints narrow to float here because that is what the stop records carry; the editor works
    /// in double so a drag does not quantize on its way through.
    /// </summary>
    public GradientSpec BuildSpec()
    {
        var colors = ImmutableArray.CreateBuilder<ColorStop>(Colors.Stops.Count);
        foreach (var stop in Colors.Stops)
            colors.Add(new ColorStop((float)stop.Position, stop.Value, (float)stop.Midpoint));

        var alphas = ImmutableArray.CreateBuilder<AlphaStop>(Alphas.Stops.Count);
        foreach (var stop in Alphas.Stops)
            alphas.Add(
                new AlphaStop((float)stop.Position, (float)stop.Value, (float)stop.Midpoint)
            );

        return new GradientSpec(colors.ToImmutable(), alphas.ToImmutable());
    }
}
