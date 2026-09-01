namespace Darkraise.Win32UI.Controls;

/// <summary>
/// Where parallel runs sit across a corridor. <see cref="Spread"/> is the even spacing
/// <c>SpreadStepEdges</c> has always used; <see cref="Assign"/> adds what the router needs:
/// fixed lanes (a port run stays at its port), a usable sub-range per lane (the part of the
/// corridor its neighbours also cover), a preferred coordinate for a lone run, and a guarantee
/// that no two lanes coincide — the spacing halves until the runs fit, and as a last resort
/// consecutive lanes differ by a hundredth of a unit.
/// </summary>
internal static class LaneSpacing
{
    internal readonly record struct Lane(float? Fixed, float? Preferred, float UsableLo, float UsableHi);

    private const int Halvings = 6;

    private const float LastResort = 0.01f;

    internal static float Spread(float lo, float hi, int index, int count) => lo + ((hi - lo) * (index + 1) / (count + 1));

    internal static float[] Assign(IReadOnlyList<Lane> lanes, float lo, float hi, float spacing)
    {
        int n = lanes.Count;
        var positions = new float[n];
        if (n == 0)
            return positions;

        int free = 0;
        for (int i = 0; i < n; i++)
            if (lanes[i].Fixed is null)
                free++;

        if (
            free == 1
            && n == 1
            && lanes[0].Preferred is { } preferred
            && preferred >= lanes[0].UsableLo
            && preferred <= lanes[0].UsableHi
        )
        {
            positions[0] = preferred;
            return positions;
        }

        // Desired coordinates: fixed lanes at their own, free lanes spread over the corridor in
        // input order; then everything is handled in coordinate order.
        var desired = new float[n];
        int k = 0;
        for (int i = 0; i < n; i++)
        {
            if (lanes[i].Fixed is { } at)
                desired[i] = at;
            else
                desired[i] = Math.Clamp(Spread(lo, hi, k++, free), lanes[i].UsableLo, lanes[i].UsableHi);
        }

        var order = Enumerable.Range(0, n).OrderBy(i => desired[i]).ThenBy(i => i).ToArray();
        var pos = new float[n];
        float s = spacing;
        for (int attempt = 0; attempt < Halvings; attempt++)
        {
            for (int o = 0; o < n; o++)
                pos[o] = desired[order[o]];

            for (int o = 1; o < n; o++)
            {
                var lane = lanes[order[o]];
                if (lane.Fixed is not null)
                    continue;
                pos[o] = Math.Clamp(MathF.Max(pos[o], pos[o - 1] + s), lane.UsableLo, lane.UsableHi);
            }

            for (int o = n - 2; o >= 0; o--)
            {
                var lane = lanes[order[o]];
                if (lane.Fixed is not null)
                    continue;
                pos[o] = Math.Clamp(MathF.Min(pos[o], pos[o + 1] - s), lane.UsableLo, lane.UsableHi);
            }

            for (int o = 1; o < n; o++)
            {
                var lane = lanes[order[o]];
                if (lane.Fixed is not null)
                    continue;
                pos[o] = Math.Clamp(MathF.Max(pos[o], pos[o - 1] + s), lane.UsableLo, lane.UsableHi);
            }

            bool apart = true;
            for (int o = 1; o < n && apart; o++)
                apart = pos[o] - pos[o - 1] >= s * 0.999f;
            if (apart)
                break;
            s /= 2f;
        }

        for (int o = 1; o < n; o++)
            if (lanes[order[o]].Fixed is null && pos[o] <= pos[o - 1])
                pos[o] = pos[o - 1] + LastResort;

        for (int o = 0; o < n; o++)
            positions[order[o]] = pos[o];
        return positions;
    }
}
