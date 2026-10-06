using System;
using System.Collections.Generic;

namespace Darkraise.Games.SpaceRanger.Quests.Formula;

/// <summary>The randomness a formula or the player draws from: upstream's <c>RandomFunc</c>.</summary>
public interface IQuestRandom
{
    /// <summary>An integer in [0, <paramref name="count"/>), as a double.</summary>
    double Next(double count);
}

/// <summary>
/// Port of upstream <c>alea.ts</c> (Johannes Baagøe's Alea). A seeded instance produces upstream's exact sequence,
/// which needs every step in double arithmetic and the seed hashed per UTF-16 code unit.
/// </summary>
public sealed class AleaRandom : IQuestRandom
{
    private const double TwoToMinus32 = 2.3283064365386963e-10;

    private double _s0;
    private double _s1;
    private double _s2;
    private double _c = 1;

    public AleaRandom(string seed)
    {
        var mash = new Mash();
        _s0 = mash.Next(" ");
        _s1 = mash.Next(" ");
        _s2 = mash.Next(" ");
        foreach (char unit in seed)
        {
            string one = unit.ToString();
            _s0 -= mash.Next(one);
            if (_s0 < 0)
                _s0 += 1;
            _s1 -= mash.Next(one);
            if (_s1 < 0)
                _s1 += 1;
            _s2 -= mash.Next(one);
            if (_s2 < 0)
                _s2 += 1;
        }
    }

    public AleaRandom(IReadOnlyList<double> state)
    {
        _s0 = OrZero(state[0]);
        _s1 = OrZero(state[1]);
        _s2 = OrZero(state[2]);
        _c = OrZero(state[3]);
    }

    public double NextDouble()
    {
        double t = 2091639 * _s0 + _c * TwoToMinus32;
        _s0 = _s1;
        _s1 = _s2;
        _c = (int)t;
        _s2 = t - _c;
        return _s2;
    }

    public double Next(double count) => Math.Floor(NextDouble() * count);

    public IReadOnlyList<double> ExportState() => [_s0, _s1, _s2, _c];

    private static double OrZero(double value) => double.IsNaN(value) ? 0 : value;

    private sealed class Mash
    {
        private double _n = 0xefc8249d;

        public double Next(string data)
        {
            foreach (char unit in data)
            {
                _n += unit;
                double h = 0.02519603282416938 * _n;
                _n = ToUint32(h);
                h -= _n;
                h *= _n;
                _n = ToUint32(h);
                h -= _n;
                _n += h * 0x100000000;
            }
            return ToUint32(_n) * TwoToMinus32;
        }

        // JavaScript's `x >>> 0` for the non-negative values Mash produces.
        private static double ToUint32(double x) => unchecked((uint)(long)Math.Truncate(x));
    }
}
