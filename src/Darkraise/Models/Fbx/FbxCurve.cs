namespace Darkraise.Models.Fbx;

/// <summary>
/// One FBX animation curve: keys in seconds with values, each key's interpolation to the next and its tangents, as the
/// FBX SDK evaluates them. A constant key holds its value (or, flagged <c>ConstantNext</c>, the next one's); a linear key
/// runs straight; a cubic key is a Bézier segment whose inner control points lie along the key's right slope and the
/// next key's left slope, a third of the way in time unless the key is weighted, in which case the weights place them
/// and the time is solved for. TCB keys get their slopes from tension, continuity and bias (Kochanek–Bartels).
/// </summary>
internal sealed class FbxCurve
{
    /// <summary>FBX time units per second.</summary>
    public const double TicksPerSecond = 46_186_158_000;

    private const int Constant = 0x2;
    private const int Cubic = 0x8;
    private const int Tcb = 0x200;
    private const int ConstantNext = 0x100;
    private const int WeightedRight = 0x1000000;
    private const int WeightedNextLeft = 0x2000000;
    private const float DefaultWeight = 1f / 3;

    private readonly double[] _times;
    private readonly float[] _values;
    private readonly int[] _flags;
    private readonly float[] _right;
    private readonly float[] _nextLeft;
    private readonly float[] _rightWeight;
    private readonly float[] _nextLeftWeight;

    private FbxCurve(double[] times, float[] values, int[] flags, float[] data)
    {
        _times = times;
        _values = values;
        _flags = flags;
        int count = times.Length;
        _right = new float[count];
        _nextLeft = new float[count];
        _rightWeight = new float[count];
        _nextLeftWeight = new float[count];
        for (int key = 0; key < count; key++)
        {
            float a = data[4 * key];
            float b = data[4 * key + 1];
            uint weights = BitConverter.SingleToUInt32Bits(data[4 * key + 2]);
            _rightWeight[key] = (flags[key] & WeightedRight) != 0 ? Weight(weights & 0xFFFF) : DefaultWeight;
            _nextLeftWeight[key] = (flags[key] & WeightedNextLeft) != 0 ? Weight(weights >> 16) : DefaultWeight;
            if ((flags[key] & Tcb) != 0)
                (_right[key], _nextLeft[key]) = TcbSlopes(key, a, b, data[4 * key + 2]);
            else
                (_right[key], _nextLeft[key]) = (a, b);
        }
    }

    /// <summary>The key times in seconds.</summary>
    public IReadOnlyList<double> Times => _times;

    /// <summary>Whether a segment of the curve is cubic.</summary>
    public bool HasCubic => _flags.Any(flags => (flags & Cubic) != 0);

    /// <summary>Whether <paramref name="key"/> holds a value until the next key.</summary>
    public bool IsHeld(int key) => (_flags[key] & Constant) != 0;

    /// <summary>Whether <paramref name="key"/> holds the next key's value from just after its own time.</summary>
    public bool HoldsNext(int key) => (_flags[key] & (Constant | ConstantNext)) == (Constant | ConstantNext);

    /// <summary>How many keys an <c>AnimationCurve</c> record holds, without reading them.</summary>
    public static int KeysOf(FbxNode curve) =>
        curve.Child("KeyTime") is { Properties.Length: > 0 } time && time.Properties[0] is Array keys ? keys.Length : 0;

    /// <summary>
    /// Reads an <c>AnimationCurve</c> record: <c>KeyTime</c>, <c>KeyValueFloat</c>, and the attributes
    /// (<c>KeyAttrFlags</c>, <c>KeyAttrDataFloat</c>) that <c>KeyAttrRefCount</c> spreads over consecutive keys.
    /// </summary>
    /// <returns>The curve, or null when it has no key.</returns>
    public static FbxCurve? Read(FbxNode curve)
    {
        long[] ticks = curve.Child("KeyTime") is { Properties.Length: > 0 } time ? time.Longs(0) : [];
        double[] values = curve.ChildDoubles("KeyValueFloat") ?? [];
        if (ticks.Length == 0)
            return null;
        if (values.Length != ticks.Length)
            throw FbxNode.Malformed($"an animation curve has {ticks.Length} key times and {values.Length} values");

        int count = ticks.Length;
        var times = new double[count];
        for (int key = 0; key < count; key++)
        {
            times[key] = ticks[key] / TicksPerSecond;
            if (key > 0 && times[key] < times[key - 1])
                throw FbxNode.Malformed("an animation curve's key times decrease");
        }

        int[] attributeFlags = curve.ChildInts("KeyAttrFlags") ?? [];
        double[] attributeData = curve.ChildDoubles("KeyAttrDataFloat") ?? [];
        int[] references = curve.ChildInts("KeyAttrRefCount") ?? [];
        var flags = new int[count];
        var data = new float[4 * count];
        int at = 0;
        for (int attribute = 0; attribute < references.Length && at < count; attribute++)
        {
            int keys = Math.Clamp(references[attribute], 0, count - at);
            for (int key = at; key < at + keys; key++)
            {
                flags[key] = attribute < attributeFlags.Length ? attributeFlags[attribute] : 0;
                for (int i = 0; i < 4; i++)
                    data[4 * key + i] = 4 * attribute + i < attributeData.Length ? (float)attributeData[4 * attribute + i] : 0;
            }

            at += keys;
        }

        // Keys no attribute reaches are linear.
        for (int key = at; key < count; key++)
            flags[key] = 0x4;
        return new FbxCurve(times, [.. values.Select(value => (float)value)], flags, data);
    }

    /// <summary>The curve's value at <paramref name="time"/> seconds; before the first key its value, after the last the last.</summary>
    public float Evaluate(double time)
    {
        int last = _times.Length - 1;
        if (time <= _times[0])
            return _values[0];
        if (time >= _times[last])
            return _values[last];

        int key = Array.BinarySearch(_times, time);
        if (key >= 0)
            return _values[key];
        key = ~key - 1;
        double t0 = _times[key];
        double t1 = _times[key + 1];
        float v0 = _values[key];
        float v1 = _values[key + 1];
        int flags = _flags[key];
        if ((flags & Constant) != 0)
            return (flags & ConstantNext) != 0 ? v1 : v0;
        double span = t1 - t0;
        double u = (time - t0) / span;
        if ((flags & Cubic) == 0)
            return (float)(v0 + (v1 - v0) * u);

        double rightWeight = _rightWeight[key];
        double nextLeftWeight = _nextLeftWeight[key];
        double y1 = v0 + _right[key] * rightWeight * span;
        double y2 = v1 - _nextLeft[key] * nextLeftWeight * span;
        if (rightWeight != DefaultWeight || nextLeftWeight != DefaultWeight)
            u = SolveTime(u, rightWeight, 1 - nextLeftWeight);
        return (float)Bezier(v0, y1, y2, v1, u);
    }

    private static double Bezier(double p0, double p1, double p2, double p3, double u)
    {
        double v = 1 - u;
        return v * v * v * p0 + 3 * v * v * u * p1 + 3 * v * u * u * p2 + u * u * u * p3;
    }

    // The Bézier parameter whose time, between 0 and 1 with inner control points at x1 and x2, is x; time rises with the
    // parameter when the weights lie between 0 and 1, so bisection finds it.
    private static double SolveTime(double x, double x1, double x2)
    {
        double low = 0;
        double high = 1;
        for (int step = 0; step < 48; step++)
        {
            double middle = (low + high) / 2;
            if (Bezier(0, x1, x2, 1, middle) < x)
                low = middle;
            else
                high = middle;
        }

        return (low + high) / 2;
    }

    private static float Weight(uint packed) => Math.Clamp(packed / 9999f, 0f, 1f);

    // Kochanek–Bartels slopes from the neighbours, per second: the outgoing slope at this key and the incoming slope at
    // the next, each from that key's own tension, continuity and bias.
    private (float Right, float NextLeft) TcbSlopes(int key, float tension, float continuity, float bias)
    {
        float right = Outgoing(key, tension, continuity, bias);
        float nextLeft = key + 1 < _times.Length ? Incoming(key + 1, tension, continuity, bias) : right;
        return (right, nextLeft);
    }

    private float Outgoing(int key, float tension, float continuity, float bias) =>
        Slope(key, (1 - tension) * (1 + bias) * (1 - continuity) / 2, (1 - tension) * (1 - bias) * (1 + continuity) / 2);

    private float Incoming(int key, float tension, float continuity, float bias) =>
        Slope(key, (1 - tension) * (1 + bias) * (1 + continuity) / 2, (1 - tension) * (1 - bias) * (1 - continuity) / 2);

    private float Slope(int key, float before, float after)
    {
        int previous = Math.Max(0, key - 1);
        int next = Math.Min(_times.Length - 1, key + 1);
        double incoming = key > previous ? (_values[key] - _values[previous]) / (_times[key] - _times[previous]) : 0;
        double outgoing = next > key ? (_values[next] - _values[key]) / (_times[next] - _times[key]) : 0;
        if (key == previous)
            incoming = outgoing;
        if (key == next)
            outgoing = incoming;
        return (float)(before * incoming + after * outgoing);
    }
}
