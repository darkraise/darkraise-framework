namespace Darkraise.Models.Polygons;

/// <summary>A set of planes with weights, summed so that the squared distances of any place to all of them are one short sum.</summary>
internal struct PlaneSum
{
    private double _xx;
    private double _xy;
    private double _xz;
    private double _yy;
    private double _yz;
    private double _zz;
    private Double3 _toward;
    private double _rest;

    /// <summary>Adds the plane through <paramref name="place"/> that <paramref name="normal"/>, of length 1, stands on.</summary>
    public void Add(Double3 normal, Double3 place, double weight)
    {
        double away = -Double3.Dot(normal, place);
        Double3 heavy = normal * weight;
        _xx += heavy.X * normal.X;
        _xy += heavy.X * normal.Y;
        _xz += heavy.X * normal.Z;
        _yy += heavy.Y * normal.Y;
        _yz += heavy.Y * normal.Z;
        _zz += heavy.Z * normal.Z;
        _toward += heavy * away;
        _rest += weight * away * away;
    }

    public static PlaneSum operator +(PlaneSum a, PlaneSum b) =>
        new()
        {
            _xx = a._xx + b._xx,
            _xy = a._xy + b._xy,
            _xz = a._xz + b._xz,
            _yy = a._yy + b._yy,
            _yz = a._yz + b._yz,
            _zz = a._zz + b._zz,
            _toward = a._toward + b._toward,
            _rest = a._rest + b._rest,
        };

    /// <summary>The squared distances to the planes, each times its weight.</summary>
    public readonly double At(Double3 place) =>
        Math.Max(0, Double3.Dot(place, Times(place)) + (2 * Double3.Dot(place, _toward)) + _rest);

    /// <summary>How far along the way from one place to another the sum is least, from 0 to 1; null where it is the same all along.</summary>
    public readonly double? LeastBetween(Double3 from, Double3 to)
    {
        Double3 way = to - from;
        double bend = Double3.Dot(way, Times(way));
        double share = -Double3.Dot(way, Times(from) + _toward) / bend;
        return double.IsFinite(share) && bend > 1e-9 * (_xx + _yy + _zz) * Double3.Dot(way, way) ? Math.Clamp(share, 0, 1) : null;
    }

    /// <summary>The place where the sum is least; null where the planes leave a line or a plane of such places.</summary>
    public readonly Double3? Least()
    {
        var a = new Double3(_xx, _xy, _xz);
        var b = new Double3(_xy, _yy, _yz);
        var c = new Double3(_xz, _yz, _zz);
        Double3 bc = Double3.Cross(b, c);
        double size = Double3.Dot(a, bc);
        double spread = _xx + _yy + _zz;
        if (!(size > 1e-6 * spread * spread * spread))
            return null;
        Double3 place = (bc * _toward.X) + (Double3.Cross(c, a) * _toward.Y) + (Double3.Cross(a, b) * _toward.Z);
        return place * (-1 / size);
    }

    private readonly Double3 Times(Double3 v) =>
        new(
            (_xx * v.X) + (_xy * v.Y) + (_xz * v.Z),
            (_xy * v.X) + (_yy * v.Y) + (_yz * v.Z),
            (_xz * v.X) + (_yz * v.Y) + (_zz * v.Z)
        );
}
