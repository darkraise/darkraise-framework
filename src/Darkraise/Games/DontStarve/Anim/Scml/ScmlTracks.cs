namespace Darkraise.Games.DontStarve.Anim.Scml;

/// <summary>A track: the <paramref name="K"/>-th element (0-based, in element order) of a frame with this symbol and layer.</summary>
public readonly record struct ScmlTrackKey(uint Symbol, uint Layer, int K);

/// <summary>A track present on every frame from <paramref name="FirstFrame"/> to <paramref name="LastFrame"/>;
/// <paramref name="Run"/> counts the track's runs from 1.</summary>
public sealed record ScmlTrackRun(ScmlTrackKey Key, int Run, int FirstFrame, int LastFrame);

public static class ScmlTracks
{
    public static IReadOnlyList<ScmlTrackRun> Runs(Animation variant) => Runs(variant, _ => true);

    /// <summary>
    /// The runs in the order they open. Every element counts towards its track's occurrence, as in the Spine export; a
    /// track is present on a frame only when its element passes <paramref name="drawn"/>.
    /// </summary>
    public static IReadOnlyList<ScmlTrackRun> Runs(Animation variant, Func<AnimElement, bool> drawn)
    {
        ArgumentNullException.ThrowIfNull(variant);
        ArgumentNullException.ThrowIfNull(drawn);
        var opened = new List<(ScmlTrackKey Key, int Run, int FirstFrame)>();
        var lastFrames = new List<int>();
        var open = new Dictionary<ScmlTrackKey, int>();
        var runCounts = new Dictionary<ScmlTrackKey, int>();
        var seen = new Dictionary<(uint, uint), int>();
        var present = new HashSet<ScmlTrackKey>();
        var closed = new List<ScmlTrackKey>();
        for (int f = 0; f < variant.Frames.Count; f++)
        {
            seen.Clear();
            present.Clear();
            foreach (var el in variant.Frames[f].Elements)
            {
                int k = seen.GetValueOrDefault((el.SymbolHash, el.LayerHash));
                seen[(el.SymbolHash, el.LayerHash)] = k + 1;
                if (!drawn(el))
                    continue;
                var key = new ScmlTrackKey(el.SymbolHash, el.LayerHash, k);
                present.Add(key);
                if (open.TryGetValue(key, out int index))
                {
                    lastFrames[index] = f;
                    continue;
                }
                int run = runCounts.GetValueOrDefault(key) + 1;
                runCounts[key] = run;
                open[key] = opened.Count;
                opened.Add((key, run, f));
                lastFrames.Add(f);
            }
            closed.Clear();
            foreach (var key in open.Keys)
            {
                if (!present.Contains(key))
                    closed.Add(key);
            }
            foreach (var key in closed)
                open.Remove(key);
        }
        var runs = new ScmlTrackRun[opened.Count];
        for (int i = 0; i < runs.Length; i++)
            runs[i] = new ScmlTrackRun(opened[i].Key, opened[i].Run, opened[i].FirstFrame, lastFrames[i]);
        return runs;
    }
}
