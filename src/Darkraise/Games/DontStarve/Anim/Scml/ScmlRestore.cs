namespace Darkraise.Games.DontStarve.Anim.Scml;

using System.Globalization;

/// <summary>
/// Spec R4's Restore mode: an animation whose record entry still matches compiles at its recorded rate with one frame
/// per mainline key, each element drawn with the exact values of the timeline key the mainline references.
/// </summary>
internal static class ScmlRestore
{
    internal const int MaxEventsPerFrame = 1024;
    internal const int MaxTimelines = 100_000;

    /// <summary>The restored animation, or null when it compiles by R1 instead; a matched entry that is not valid adds
    /// a warning to <paramref name="warnings"/>.</summary>
    /// <remarks><paramref name="entity"/> and <paramref name="animation"/> are the baker's normalised ones: mainline
    /// keys, refs and timelines in id order.</remarks>
    public static Animation? Bake(
        ScmlRecord record,
        ScmlProject project,
        ScmlEntity entity,
        ScmlAnimation animation,
        Dictionary<int, (string Symbol, Dictionary<int, ScmlFile> Files)> files,
        KleiNameTable names,
        List<string> warnings
    )
    {
        // The fingerprint reads document order, so it is taken on the project's own entity and animation.
        var sourceEntity = project.Entities.First(e => e.Id == entity.Id);
        var source = sourceEntity.Animations.First(a => a.Id == animation.Id);
        if (record.MatchedEntry(project, sourceEntity, source) is not { } entry)
            return null;
        // The record is a file anyone can edit: a matching entry that could not have come from our export compiles by R1.
        if (Invalid(entry) is { } reason)
        {
            warnings.Add($"The record entry for {source.Name} has {reason}; it compiles like Klei's compiler.");
            return null;
        }
        if (entry.Frames.Count != animation.Mainline.Count)
            return null;

        var timelines = ScmlBaker.ObjectTimelines(animation, files).ToDictionary(t => t.Timeline.Id);
        var recorded = entry.Timelines.DistinctBy(t => t.Id).ToDictionary(t => t.Id);
        var result = new Animation
        {
            Name = entry.Name,
            Facing = (AnimFacing)entry.Facing,
            BankHash = entry.BankHash,
            FrameRate = entry.FrameRate,
        };
        for (int f = 0; f < animation.Mainline.Count; f++)
        {
            var bounds = entry.Frames[f];
            var frame = new AnimFrame
            {
                X = bounds.X,
                Y = bounds.Y,
                Width = bounds.Width,
                Height = bounds.Height,
            };
            frame.Events.AddRange(bounds.Events);
            foreach (var r in animation.Mainline[f].Objects.OrderByDescending(o => o.ZIndex))
            {
                if (!recorded.TryGetValue(r.Timeline, out var line) || !timelines.TryGetValue(r.Timeline, out var timeline))
                    return null;
                int k = IndexOfKey(timeline.Timeline, r.Key);
                if (k < 0)
                    return null;
                var key = timeline.Keys[k];
                var (a, b, c, d, tx, ty) = ScmlBaker.Matrix(key with { Angle = ScmlBaker.Radians(key.Angle) });
                frame.Elements.Add(new AnimElement(line.SymbolHash, key.Frame, line.LayerHash, a, b, c, d, tx, ty, 0f));
            }
            AnimFrameBounds.ApplyKleiZ(frame);
            result.Frames.Add(frame);
        }

        if (entry.BankName is { } bank)
            names.Add(bank);
        foreach (var line in entry.Timelines)
        {
            if (line.LayerName is { } layer)
                names.Add(layer);
            if (line.SymbolName is { } symbol)
                names.Add(symbol);
        }
        return result;
    }

    private static string? Invalid(ScmlRecordAnimation entry)
    {
        if (!float.IsFinite(entry.FrameRate) || entry.FrameRate <= 0)
            return "frame rate " + entry.FrameRate.ToString("R", CultureInfo.InvariantCulture);
        if (
            entry.Timelines is null
            || entry.Frames is null
            || entry.Timelines.Any(t => t is null)
            || entry.Frames.Any(f => f is null || f.Events is null)
        )
            return "a missing frame";
        string?[] named = [entry.Name, entry.BankName, .. entry.Timelines.SelectMany(t => new[] { t.LayerName, t.SymbolName })];
        if (named.Any(n => n is not null && !n.All(char.IsAscii)))
            return "non-ASCII name";
        if (entry.Timelines.Count > MaxTimelines)
            return FormattableString.Invariant($"more than {MaxTimelines:N0} timelines");
        if (entry.Frames.Any(f => f.Events.Count > MaxEventsPerFrame))
            return FormattableString.Invariant($"more than {MaxEventsPerFrame:N0} events");
        return null;
    }

    /// <summary>The symbols with each frame's duration taken from the record where it holds that symbol and frame.</summary>
    public static List<ComposeSymbol> Durations(List<ComposeSymbol> symbols, ScmlRecord record)
    {
        var recorded = record.Symbols.Where(s => s is { Frames: not null }).DistinctBy(s => s.Hash).ToDictionary(s => s.Hash);
        return symbols
            .Select(s =>
                recorded.TryGetValue(KleiHash.Of(s.Name), out var r)
                    ? s with
                    {
                        Frames = s
                            .Frames.Select(f =>
                                r.Frames.FirstOrDefault(x => x is not null && x.Number == f.FrameNumber) is { } rf
                                    ? f with
                                    {
                                        Duration = rf.Duration,
                                    }
                                    : f
                            )
                            .ToList(),
                    }
                    : s
            )
            .ToList();
    }

    private static int IndexOfKey(ScmlTimeline timeline, int keyId)
    {
        for (int i = 0; i < timeline.Keys.Count; i++)
        {
            if (timeline.Keys[i].Id == keyId)
                return i;
        }
        return -1;
    }
}
