using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Editor.Panels;

/// <summary>A stable handle for one control point; indices shift as points are inserted, ids do not.</summary>
public readonly record struct CurvePointId(int Value);

/// <summary>
/// One channel of the Curves editor, modelled in the engine's own domain so an invalid curve cannot be
/// constructed: CurveDefinition.Validate enforces 2..16 points, X and Y in [0,1] and strictly
/// increasing X, and it runs at commit time — an editor working in [0,255] or tolerating a duplicate
/// X throws in the user's face on mouse-up. Pixel coordinates exist only in the D1 painter.
/// </summary>
public sealed class CurveModel
{
    public const int MaxPoints = 16;

    // Two points cannot share an X. The gap is far below one pixel of a rendered curve, so it never
    // blocks a legitimate drag; it only keeps the sequence strictly increasing.
    private const double MinSeparation = 1e-4;

    private readonly List<(CurvePointId Id, PointD Position)> _points =
    [
        (new CurvePointId(0), new PointD(0, 0)),
        (new CurvePointId(1), new PointD(1, 1)),
    ];
    private int _nextId = 2;

    public IReadOnlyList<(CurvePointId Id, PointD Position)> Points => _points;

    public bool IsIdentity =>
        _points.Count == 2
        && _points[0].Position == new PointD(0, 0)
        && _points[1].Position == new PointD(1, 1);

    public event Action? Changed;

    /// <summary>Returns null when the curve is full or the x would collide with a neighbour.</summary>
    public CurvePointId? AddPoint(PointD position)
    {
        if (_points.Count >= MaxPoints)
            return null;
        double x = Math.Clamp(position.X, 0, 1);
        double y = Math.Clamp(position.Y, 0, 1);
        int index = 0;
        while (index < _points.Count && _points[index].Position.X < x)
            index++;
        if (Collides(index - 1, x) || Collides(index, x))
            return null;
        var id = new CurvePointId(_nextId++);
        _points.Insert(index, (id, new PointD(x, y)));
        Changed?.Invoke();
        return id;
    }

    /// <summary>
    /// Clamps into [0,1] and between the point's immediate neighbours, so the list stays sorted and
    /// strictly increasing without a re-sort — which is what invalidated the old model's handles.
    /// </summary>
    public bool MovePoint(CurvePointId id, PointD position)
    {
        int index = IndexOf(id);
        if (index < 0)
            return false;
        double lo = index == 0 ? 0 : _points[index - 1].Position.X + MinSeparation;
        double hi = index == _points.Count - 1 ? 1 : _points[index + 1].Position.X - MinSeparation;
        if (lo > hi)
            return false;
        _points[index] = (
            id,
            new PointD(Math.Clamp(position.X, lo, hi), Math.Clamp(position.Y, 0, 1))
        );
        Changed?.Invoke();
        return true;
    }

    public bool RemovePoint(CurvePointId id)
    {
        int index = IndexOf(id);
        if (index < 0 || _points.Count <= 2)
            return false;
        _points.RemoveAt(index);
        Changed?.Invoke();
        return true;
    }

    /// <summary>Seeds the editor from a layer's current parameters; null restores the identity ramp.</summary>
    public void LoadFrom(CurveDefinition? definition)
    {
        _points.Clear();
        if (definition is null)
        {
            _points.Add((new CurvePointId(_nextId++), new PointD(0, 0)));
            _points.Add((new CurvePointId(_nextId++), new PointD(1, 1)));
        }
        else
        {
            foreach (var point in definition.Points)
                _points.Add((new CurvePointId(_nextId++), point));
        }
        Changed?.Invoke();
    }

    public CurveDefinition ToDefinition() => new([.. _points.Select(p => p.Position)]);

    private bool Collides(int index, double x) =>
        index >= 0
        && index < _points.Count
        && Math.Abs(_points[index].Position.X - x) < MinSeparation;

    private int IndexOf(CurvePointId id)
    {
        for (int i = 0; i < _points.Count; i++)
            if (_points[i].Id == id)
                return i;
        return -1;
    }
}
