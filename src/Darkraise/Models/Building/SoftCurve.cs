using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Models.Building;

/// <summary>
/// A curve through every given value that never swings past two neighbours (Fritsch and Carlson's monotone cubic). Before
/// the first and behind the last place it keeps their values, unless it goes round.
/// </summary>
[Experimental("DRMODEL001")]
internal sealed class SoftCurve
{
    private readonly double[] _at;
    private readonly double[] _values;
    private readonly double[] _slopes;
    private readonly double _period;

    /// <param name="at">The places, ascending, none twice.</param>
    /// <param name="values">The value at each place.</param>
    /// <param name="period">Above 0 when the curve goes round: the length of a round, longer than the places span.</param>
    public SoftCurve(ReadOnlySpan<double> at, ReadOnlySpan<double> values, double period = 0)
    {
        _period = period;
        int count = at.Length;
        if (period > 0)
        {
            // Two neighbours beyond either end give the ends the slopes they have in the middle of a round.
            int more = Math.Min(2, count);
            _at = new double[count + (2 * more)];
            _values = new double[_at.Length];
            for (int i = 0; i < _at.Length; i++)
            {
                int source = i - more;
                int round = source < 0 ? -1 : (source >= count ? 1 : 0);
                source -= round * count;
                _at[i] = at[source] + (round * period);
                _values[i] = values[source];
            }

            First = at[0];
        }
        else
        {
            _at = at.ToArray();
            _values = values.ToArray();
        }

        _slopes = Slopes(_at, _values);
    }

    private double First { get; }

    /// <summary>The first given place, and the way from there to the last; for a curve that does not go round.</summary>
    public (double From, double Length) Span => (_at[0], _at[^1] - _at[0]);

    public double At(double z)
    {
        if (_period > 0)
            z = First + Remainder(z - First);
        if (_at.Length == 1 || z <= _at[0])
            return _values[0];
        if (z >= _at[^1])
            return _values[^1];
        int next = Array.BinarySearch(_at, z);
        if (next >= 0)
            return _values[next];
        next = ~next;
        int k = next - 1;
        double h = _at[next] - _at[k];
        double t = (z - _at[k]) / h;
        double left = 1 - t;
        return (_values[k] * (1 + (2 * t)) * left * left)
            + (h * _slopes[k] * t * left * left)
            + (_values[next] * t * t * (3 - (2 * t)))
            + (h * _slopes[next] * t * t * (t - 1));
    }

    private static double[] Slopes(double[] at, double[] values)
    {
        var slopes = new double[at.Length];
        if (at.Length < 2)
            return slopes;
        for (int k = 0; k < at.Length; k++)
        {
            if (k == 0 || k == at.Length - 1)
            {
                int from = k == 0 ? 0 : k - 1;
                slopes[k] = (values[from + 1] - values[from]) / (at[from + 1] - at[from]);
                continue;
            }

            double before = at[k] - at[k - 1];
            double behind = at[k + 1] - at[k];
            double up = (values[k] - values[k - 1]) / before;
            double on = (values[k + 1] - values[k]) / behind;
            if (up * on <= 0)
                continue;
            double a = (2 * behind) + before;
            double b = behind + (2 * before);
            slopes[k] = (a + b) / ((a / up) + (b / on));
        }

        return slopes;
    }

    private double Remainder(double z)
    {
        double rest = z % _period;
        return rest < 0 ? rest + _period : rest;
    }
}
