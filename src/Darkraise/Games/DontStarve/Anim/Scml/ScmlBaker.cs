namespace Darkraise.Games.DontStarve.Anim.Scml;

using System.Globalization;

public sealed record ScmlBakeResult(
    AnimFile Anim,
    IReadOnlyList<ComposeSymbol> Symbols,
    IReadOnlyList<string> Warnings,
    ScmlRestoreSummary? Restore
);

/// <summary>
/// Bakes a Spriter project into the anim and build symbols Klei's scml.exe writes, rule for rule with ds_mod_tools'
/// main.cpp and buildanimation.py (line numbers in comments refer to KleiReference/main.cpp).
/// </summary>
public static class ScmlBaker
{
    public const int MaxFrames = 100_000;
    public const long MaxElements = 4_000_000L;

    private const int FrameMs = 25;
    private const float FrameRate = 40f;

    public static ScmlBakeResult Bake(ScmlProject project, string buildName, ScmlRecord? restore, CancellationToken ct)
    {
        string scml = buildName + ".scml";
        var folders = ById(project.Folders.Select(f => f with { Files = ById(f.Files, x => x.Id) }), f => f.Id);
        var entities = ById(
            project.Entities.Select(e => e with { Animations = ById(e.Animations.Select(Normalise), a => a.Id) }),
            e => e.Id
        );
        var valid = entities.SelectMany(e => e.Animations.Where(IsValid).Select(a => (Entity: e, Animation: a))).ToList();

        Refuse(scml, folders, entities, valid);

        var files = folders.ToDictionary(f => f.Id, f => (Symbol: SymbolName(f), Files: f.Files.ToDictionary(x => x.Id)));
        var symbols = Symbols(folders, valid);
        var warnings = SharedImageNames(folders);

        var anim = new AnimFile();
        foreach (var (entity, animation) in valid)
        {
            ct.ThrowIfCancellationRequested();
            anim.Animations.Add(BakeAnimation(scml, anim.Names, files, entity, animation, ct));
        }
        return new ScmlBakeResult(anim, symbols, warnings, null);
    }

    // Klei keeps every collection in a std::map keyed by id: id order, first of a duplicate id.
    private static List<T> ById<T>(IEnumerable<T> items, Func<T, int> id) => items.DistinctBy(id).OrderBy(id).ToList();

    private static ScmlAnimation Normalise(ScmlAnimation a) =>
        a with
        {
            Mainline = ById(
                a.Mainline.Select(k => k with { Bones = ById(k.Bones, b => b.Id), Objects = ById(k.Objects, o => o.Id) }),
                k => k.Id
            ),
            Timelines = ById(a.Timelines.Select(t => t with { Keys = ById(t.Keys, k => k.Id) }), t => t.Id),
        };

    // is_valid_animation (1278): a bone timeline counts.
    private static bool IsValid(ScmlAnimation a) => a.Length > FrameMs && a.Timelines.Count > 0;

    private static bool IsBone(ScmlTimeline t) => t.ObjectType == "bone";

    private static string SymbolName(ScmlFolder f) =>
        f.Name.Length > 0 ? (f.Name[0] == '/' ? f.Name[1..] : f.Name) : "symbol" + f.Id.ToString(CultureInfo.InvariantCulture);

    private static bool IsAscii(string s) => s.All(c => c <= 127);

    private static void Refuse(
        string scml,
        List<ScmlFolder> folders,
        List<ScmlEntity> entities,
        List<(ScmlEntity Entity, ScmlAnimation Animation)> valid
    )
    {
        if (folders.SelectMany(f => f.Files).FirstOrDefault(f => !f.Name.EndsWith(".png", StringComparison.Ordinal)) is { } image)
            throw new ScmlFormatException($"{scml} names {image.Name}; Klei's compiler reads only PNG images.");
        if (entities.FirstOrDefault(e => !IsAscii(e.Name)) is { } entity)
            throw NotAscii(scml, "an entity", entity.Name);
        if (folders.Select(SymbolName).FirstOrDefault(n => !IsAscii(n)) is { } symbol)
            throw NotAscii(scml, "a symbol", symbol);
        if (valid.FirstOrDefault(v => !IsAscii(v.Animation.Name)) is { Animation: { } animation })
            throw NotAscii(scml, "an animation", animation.Name);

        long frames = 0,
            elements = 0;
        foreach (var (_, a) in valid)
        {
            long n = a.Length / FrameMs;
            frames += n;
            elements += n * a.Timelines.Count(t => !IsBone(t));
        }
        if (frames > MaxFrames)
            throw new ScmlFormatException(
                $"{scml} has {frames.ToString("N0", CultureInfo.InvariantCulture)} frames; the most a project may have is 100,000."
            );
        if (elements > MaxElements)
            throw new ScmlFormatException(
                $"{scml} would make {elements.ToString("N0", CultureInfo.InvariantCulture)} elements; the most a project may have is 4,000,000."
            );
    }

    private static ScmlFormatException NotAscii(string scml, string what, string name) =>
        new($"{scml} names {what} '{name}'; Klei's compiler accepts only ASCII names.");

    // import_symbol (477-520), convert_symbol_frame_pivots_to_build_pivots (1932-1948), durations (2466-2492).
    private static List<ComposeSymbol> Symbols(List<ScmlFolder> folders, List<(ScmlEntity Entity, ScmlAnimation Animation)> valid)
    {
        string? build = valid.Select(v => v.Animation.Name).FirstOrDefault(n => n.StartsWith("BUILD", StringComparison.Ordinal));
        uint duration = build is not null && build != "BUILD_PLAYER" ? 10u : 1u;
        return folders
            .Select(f => new ComposeSymbol(
                SymbolName(f),
                f.Files.Select(x =>
                    {
                        float w = x.Width,
                            h = x.Height;
                        return new ComposeFrame((uint)x.Id, duration, w / 2f - x.PivotX * w, -(h / 2f - x.PivotY * h), x.Name);
                    })
                    .ToList()
            ))
            .ToList();
    }

    private static List<string> SharedImageNames(List<ScmlFolder> folders)
    {
        var groups = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var order = new List<List<string>>();
        foreach (var file in folders.SelectMany(f => f.Files))
        {
            string key = ImageBaseName(file.Name);
            if (!groups.TryGetValue(key, out var names))
            {
                groups[key] = names = [];
                order.Add(names);
            }
            if (!names.Contains(file.Name, StringComparer.Ordinal))
                names.Add(file.Name);
        }
        return order
            .SelectMany(names =>
                names
                    .Skip(1)
                    .Select(other => $"{names[0]} and {other} share a file name; Klei's compiler uses one image for both.")
            )
            .ToList();
    }

    // convert_image_path_to_name: after the last '/', without the last extension.
    private static string ImageBaseName(string path)
    {
        string name = path[(path.LastIndexOf('/') + 1)..];
        int dot = name.LastIndexOf('.');
        return dot >= 0 ? name[..dot] : name;
    }

    private readonly record struct Key(
        int Time,
        float X,
        float Y,
        float PivotX,
        float PivotY,
        float Angle,
        float ScaleX,
        float ScaleY,
        float Alpha,
        string Symbol,
        uint Frame,
        int Width,
        int Height,
        int Z,
        int Parent
    );

    private sealed record Line(int Index, string Layer, Key[] Keys);

    private static Animation BakeAnimation(
        string scml,
        KleiNameTable names,
        Dictionary<int, (string Symbol, Dictionary<int, ScmlFile> Files)> files,
        ScmlEntity entity,
        ScmlAnimation animation,
        CancellationToken ct
    )
    {
        var (name, facing) = ScmlLayerNames.Facing(animation.Name);
        var result = new Animation
        {
            Name = name,
            Facing = facing,
            BankHash = names.Add(entity.Name),
            FrameRate = FrameRate,
        };

        var refs = animation.Mainline.SelectMany(k => k.Objects).ToList();
        var refByKey = new Dictionary<(int Timeline, int Key), ScmlObjectRef>();
        foreach (var r in refs)
            refByKey.TryAdd((r.Timeline, r.Key), r);
        var lines = animation
            .Timelines.Where(t => !IsBone(t))
            .Select((t, i) => new Line(i, ScmlLayerNames.Cut(t.Name), Keys(animation, t, refs, refByKey, files)))
            .ToList();
        var forced = Forced(animation);

        int frameCount = animation.Length / FrameMs;
        var drawn = new List<(int Z, AnimElement Element)>(lines.Count);
        for (int f = 0; f < frameCount; f++)
        {
            ct.ThrowIfCancellationRequested();
            int t = f * FrameMs;
            drawn.Clear();
            foreach (var line in lines)
            {
                if (Sample(line, t, animation, forced) is not { } s || s.Alpha < 0.5f)
                    continue;
                if (!IsAscii(line.Layer))
                    throw NotAscii(scml, "a layer", line.Layer);
                var (a, b, c, d, tx, ty) = Matrix(s);
                drawn.Add((s.Z, new AnimElement(names.Add(s.Symbol), s.Frame, names.Add(line.Layer), a, b, c, d, tx, ty, 0f)));
            }
            var frame = new AnimFrame();
            // buildanimation.py sorts by max_z - z_index, stably: z descending, ties in timeline order.
            frame.Elements.AddRange(drawn.OrderByDescending(e => e.Z).Select(e => e.Element));
            AnimFrameBounds.ApplyKleiZ(frame);
            result.Frames.Add(frame);
        }
        return result;
    }

    // import_mainline (1321-1368): the refs of the first mainline key whose time is the largest above 0.
    private static HashSet<(int Timeline, int Key)> Forced(ScmlAnimation animation)
    {
        int maxTime = 0;
        ScmlMainlineKey? max = null;
        foreach (var k in animation.Mainline)
        {
            if (k.Time > maxTime)
                (maxTime, max) = (k.Time, k);
        }
        return max is null ? [] : max.Objects.Select(o => (o.Timeline, o.Key)).ToHashSet();
    }

    // import_mainline_key, import_timeline_maps, import_timelines and the apply_* steps (2119-2231).
    private static Key[] Keys(
        ScmlAnimation animation,
        ScmlTimeline timeline,
        List<ScmlObjectRef> refs,
        Dictionary<(int Timeline, int Key), ScmlObjectRef> refByKey,
        Dictionary<int, (string Symbol, Dictionary<int, ScmlFile> Files)> files
    )
    {
        if (timeline.Keys.Count == 0)
            return [];
        ScmlObjectRef? RefFor(int keyId) => refByKey.TryGetValue((timeline.Id, keyId), out var r) ? r : refs.FirstOrDefault();

        var first = timeline.Keys[0];
        var (p0x, p0y) = OwnPivot(first, files);
        if (RefFor(first.Id) is { } firstRef && PointedKey(animation, firstRef) is { } pointed)
            (p0x, p0y) = OwnPivot(pointed, files);

        var keys = new Key[timeline.Keys.Count];
        for (int k = 0; k < keys.Length; k++)
        {
            var key = timeline.Keys[k];
            var o = key.Object!;
            var (symbol, folderFiles) = files[o.Folder];
            var file = folderFiles[o.File];
            var r = RefFor(key.Id);
            keys[k] = new Key(
                key.Time,
                o.X ?? 0f,
                o.Y ?? 0f,
                (o.PivotX ?? p0x) - file.PivotX,
                (o.PivotY ?? p0y) - file.PivotY,
                o.Angle,
                o.ScaleX,
                o.ScaleY,
                o.Alpha,
                symbol,
                (uint)o.File,
                file.Width,
                file.Height,
                r?.ZIndex ?? 0,
                r?.Parent ?? -1
            );
        }
        return keys;
    }

    private static ScmlTimelineKey? PointedKey(ScmlAnimation animation, ScmlObjectRef r) =>
        animation.Timelines.FirstOrDefault(t => t.Id == r.Timeline)?.Keys.FirstOrDefault(k => k.Id == r.Key)
            is { Object: not null } key
            ? key
            : null;

    private static (float X, float Y) OwnPivot(
        ScmlTimelineKey key,
        Dictionary<int, (string Symbol, Dictionary<int, ScmlFile> Files)> files
    )
    {
        var o = key.Object!;
        var file = files[o.Folder].Files[o.File];
        return (o.PivotX ?? file.PivotX, o.PivotY ?? file.PivotY);
    }

    // convert_timeline_to_frames (633-715); null draws nothing (alpha 0).
    private static Key? Sample(Line line, int t, ScmlAnimation animation, HashSet<(int Timeline, int Key)> forced)
    {
        var keys = line.Keys;
        int m = keys.Length;
        // Klei looks the set up with the timeline's index and the key's position, though it holds SCML ids.
        if (m == 0 || (!forced.Contains((line.Index, 0)) && keys[0].Time > t))
            return null;
        if (!forced.Contains((line.Index, m - 1)) && keys[m - 1].Time + FrameMs < t && !animation.Looping)
            return null;

        int start = 0,
            end = 0;
        for (int i = 0; i < m; i++)
        {
            if (keys[i].Time == t)
            {
                (start, end) = (i, i);
                break;
            }
            if (keys[i].Time < t)
                (start, end) = (i, i);
            else
            {
                end = i;
                break;
            }
        }
        int startTime = keys[start].Time,
            endTime = keys[end].Time;
        if (start == m - 1 && animation.Looping && keys[start].Time != t)
            (end, endTime) = (0, animation.Length);

        float blend = endTime != startTime ? (float)(t - startTime) / (endTime - startTime) : 0f;
        var a = keys[start];
        var b = keys[end];
        return a with
        {
            X = Lerp(a.X, b.X, blend),
            Y = Lerp(a.Y, b.Y, blend),
            PivotX = Lerp(a.PivotX, b.PivotX, blend),
            PivotY = Lerp(a.PivotY, b.PivotY, blend),
            ScaleX = Lerp(a.ScaleX, b.ScaleX, blend),
            ScaleY = Lerp(a.ScaleY, b.ScaleY, blend),
            Angle = LerpAngle(a.Angle, b.Angle, blend),
            Alpha = Lerp(a.Alpha, b.Alpha, blend),
        };
    }

    private static float Lerp(float a, float b, float blend) => a + (b - a) * blend;

    // lerp_angle (258-297): the shorter arc; Klei converts the result to radians, which Matrix does here.
    private static float LerpAngle(float start, float end, float blend)
    {
        if (MathF.Abs(end - start) > 180f)
            end += end < start ? 360f : -360f;
        return Lerp(start, end, blend);
    }

    // create_trans_rot_scale_pivot_matrix, convert_timeline_frame_to_element_frame (588-631).
    private static (float A, float B, float C, float D, float Tx, float Ty) Matrix(Key s)
    {
        float radians = s.Angle * 2f * 3.14159265f / 360f;
        float cos = (float)Math.Cos(radians),
            sin = (float)Math.Sin(radians);
        float p0 = -(s.PivotX * s.Width),
            p1 = s.PivotY * s.Height;
        float a = cos * s.ScaleX,
            b = -sin * s.ScaleX,
            c = sin * s.ScaleY,
            d = cos * s.ScaleY;
        return (a, b, c, d, s.X + a * p0 + c * p1, -s.Y + b * p0 + d * p1);
    }
}
