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
        var bones = valid.Select(v => Bones(v.Animation)).ToList();

        var files = folders.ToDictionary(f => f.Id, f => (Symbol: SymbolName(f), Files: f.Files.ToDictionary(x => x.Id)));
        var symbols = Symbols(folders, valid);
        var warnings = SharedImageNames(folders);
        var bounds = new FrameBounds(SymbolBoxes(folders, symbols), warnings);

        var anim = new AnimFile();
        int restored = 0;
        for (int i = 0; i < valid.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var (entity, animation) = valid[i];
            var restoredAnimation = restore is null
                ? null
                : ScmlRestore.Bake(restore, project, entity, animation, files, anim.Names, warnings);
            if (restoredAnimation is not null)
                restored++;
            anim.Animations.Add(
                restoredAnimation ?? BakeAnimation(scml, anim.Names, files, entity, animation, bones[i], bounds, ct)
            );
        }
        if (restore is null)
            return new ScmlBakeResult(anim, symbols, warnings, null);

        var summary = new ScmlRestoreSummary(restored, valid.Count);
        if (restored < valid.Count)
            warnings.Add(summary.Text);
        return new ScmlBakeResult(anim, restored > 0 ? ScmlRestore.Durations(symbols, restore) : symbols, warnings, summary);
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

    private sealed record BoneLine(int Id, int Parent, int[] Times, ScmlBone[] Poses);

    // import_bones (1678-1749): a bone's id and parent come from its ref in the first mainline key.
    private static List<BoneLine> Bones(ScmlAnimation animation)
    {
        var first = animation.Mainline.Count > 0 ? animation.Mainline[0] : null;
        var bones = new List<BoneLine>();
        foreach (var timeline in animation.Timelines.Where(t => IsBone(t) && t.Keys.Count > 0))
        {
            if (first?.Bones.FirstOrDefault(b => b.Timeline == timeline.Id) is not { } r)
                throw new ScmlFormatException("Bone '" + (timeline.Name ?? "") + "' doesn't exist on first key frame.");
            bones.Add(
                new BoneLine(
                    r.Id,
                    r.Parent,
                    timeline.Keys.Select(k => k.Time).ToArray(),
                    timeline.Keys.Select(k => k.Bone!).ToArray()
                )
            );
        }
        return bones;
    }

    private readonly record struct SymbolFrameBox(int Width, int Height, float X, float Y);

    // export_build (893-935) indexes each symbol's frames by position; a later folder of the same name replaces the list.
    private static Dictionary<string, SymbolFrameBox[]> SymbolBoxes(List<ScmlFolder> folders, List<ComposeSymbol> symbols)
    {
        var boxes = new Dictionary<string, SymbolFrameBox[]>(StringComparer.Ordinal);
        for (int i = 0; i < folders.Count; i++)
        {
            var frames = symbols[i].Frames;
            boxes[symbols[i].Name] = folders[i]
                .Files.Select((f, j) => new SymbolFrameBox(f.Width, f.Height, frames[j].X, frames[j].Y))
                .ToArray();
        }
        return boxes;
    }

    internal readonly record struct Key(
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

    private sealed record Line(int Index, string Layer, Key[] Keys)
    {
        public int[] Times { get; } = Keys.Select(k => k.Time).ToArray();
    }

    private static Animation BakeAnimation(
        string scml,
        KleiNameTable names,
        Dictionary<int, (string Symbol, Dictionary<int, ScmlFile> Files)> files,
        ScmlEntity entity,
        ScmlAnimation animation,
        List<BoneLine> bones,
        FrameBounds bounds,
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

        var lines = ObjectTimelines(animation, files)
            .Select((t, i) => new Line(i, ScmlLayerNames.Cut(t.Timeline.Name), t.Keys))
            .ToList();
        var forced = Forced(animation);

        int frameCount = animation.Length / FrameMs;
        var drawn = new List<(int Z, string Symbol, AnimElement Element)>(lines.Count);
        var poses = new Pose[bones.Count];
        for (int f = 0; f < frameCount; f++)
        {
            ct.ThrowIfCancellationRequested();
            int t = f * FrameMs;
            SampleBones(bones, t, animation, poses);
            drawn.Clear();
            foreach (var line in lines)
            {
                if (Sample(line, t, animation, forced) is not { } s || s.Alpha < 0.5f)
                    continue;
                if (!IsAscii(line.Layer))
                    throw NotAscii(scml, "a layer", line.Layer);
                var (a, b, c, d, tx, ty) = Matrix(OnBones(s, poses));
                drawn.Add(
                    (s.Z, s.Symbol, new AnimElement(names.Add(s.Symbol), s.Frame, names.Add(line.Layer), a, b, c, d, tx, ty, 0f))
                );
            }
            var frame = new AnimFrame();
            bounds.Measure(frame, drawn);
            // buildanimation.py sorts by max_z - z_index, stably: z descending, ties in timeline order.
            frame.Elements.AddRange(drawn.OrderByDescending(e => e.Z).Select(e => e.Element));
            AnimFrameBounds.ApplyKleiZ(frame);
            result.Frames.Add(frame);
        }
        return result;
    }

    private readonly record struct Pose(int Id, int Parent, float X, float Y, float Angle, float ScaleX, float ScaleY);

    // convert_bone_keys_to_frames (2294-2372) and flatten bones (2375-2397). Bones are never cut and the angle is in radians.
    private static void SampleBones(List<BoneLine> bones, int t, ScmlAnimation animation, Pose[] poses)
    {
        for (int i = 0; i < bones.Count; i++)
        {
            var bone = bones[i];
            var (start, end, blend) = Bracket(bone.Times, t, animation);
            var a = bone.Poses[start];
            var b = bone.Poses[end];
            poses[i] = new Pose(
                bone.Id,
                bone.Parent,
                Lerp(a.X, b.X, blend),
                Lerp(a.Y, b.Y, blend),
                LerpAngle(a.Angle, b.Angle, blend),
                Lerp(a.ScaleX, b.ScaleX, blend),
                Lerp(a.ScaleY, b.ScaleY, blend)
            );
        }
        // The first bone holding an id is its parent, as Klei's scan finds it.
        var indexOf = new Dictionary<int, int>(poses.Length);
        for (int i = 0; i < poses.Length; i++)
            indexOf.TryAdd(poses[i].Id, i);
        // 0 = not flattened, 1 = being flattened, 2 = flattened.
        var state = new byte[poses.Length];
        var chain = new Stack<int>();
        for (int i = 0; i < poses.Length; i++)
            Flatten(poses, i, state, indexOf, chain);
    }

    // flatten (1645-1676), without Klei's recursion: a hostile SCML can chain every bone to the next, and one stack frame
    // per ancestor overflows. Klei recurses forever on a parent cycle; here a bone met again while it is being flattened
    // counts as a root.
    private static void Flatten(Pose[] poses, int i, byte[] state, Dictionary<int, int> indexOf, Stack<int> chain)
    {
        // Up the ancestors not flattened yet, then back down, so every parent is flattened before its child.
        for (int k = i; state[k] == 0 && poses[k].Parent != -1; )
        {
            state[k] = 1;
            chain.Push(k);
            if (!indexOf.TryGetValue(poses[k].Parent, out k))
                break;
        }
        while (chain.TryPop(out int k))
        {
            if (indexOf.TryGetValue(poses[k].Parent, out int j))
            {
                var b = poses[k];
                var (x, y, angle, scaleX, scaleY) = InParent(b.X, b.Y, b.Angle, b.ScaleX, b.ScaleY, poses[j]);
                poses[k] = b with { X = x, Y = y, Angle = angle, ScaleX = scaleX, ScaleY = scaleY };
            }
            state[k] = 2;
        }
    }

    // apply bones to frames (2400-2452): every bone with the parent's id moves the element, on the SCML position.
    private static Key OnBones(Key s, Pose[] poses)
    {
        if (s.Parent < 0)
            return s;
        foreach (var bone in poses)
        {
            if (bone.Id != s.Parent)
                continue;
            var (x, y, angle, scaleX, scaleY) = InParent(s.X, s.Y, s.Angle, s.ScaleX, s.ScaleY, bone);
            s = s with { X = x, Y = y, Angle = angle, ScaleX = scaleX, ScaleY = scaleY };
        }
        return s;
    }

    private static (float X, float Y, float Angle, float ScaleX, float ScaleY) InParent(
        float x,
        float y,
        float angle,
        float scaleX,
        float scaleY,
        Pose parent
    )
    {
        float sx = x * parent.ScaleX,
            sy = y * parent.ScaleY;
        float sin = (float)Math.Sin(parent.Angle),
            cos = (float)Math.Cos(parent.Angle);
        return (
            parent.X + sx * cos - sy * sin,
            parent.Y + sx * sin + sy * cos,
            angle + parent.Angle,
            scaleX * parent.ScaleX,
            scaleY * parent.ScaleY
        );
    }

    // extend_bounding_box (977-1036), export_animation_frame (1053-1081) and bounding_box (72-115), defects included:
    // the box width is ceil(size - centre), not the size.
    private sealed class FrameBounds(Dictionary<string, SymbolFrameBox[]> symbols, List<string> warnings)
    {
        private readonly HashSet<(string Symbol, uint Frame)> warned = [];

        public void Measure(AnimFrame frame, List<(int Z, string Symbol, AnimElement Element)> drawn)
        {
            bool first = true;
            float cx = 0f,
                cy = 0f,
                w = 0f,
                h = 0f;
            foreach (var (_, symbol, e) in drawn)
            {
                if (!symbols.TryGetValue(symbol, out var boxes))
                    continue;
                if (e.SymbolFrame >= boxes.Length)
                {
                    if (warned.Add((symbol, e.SymbolFrame)))
                        warnings.Add(
                            $"Frame {e.SymbolFrame.ToString(CultureInfo.InvariantCulture)} of animation symbol {symbol} is being used by the animation but not defined by the build."
                        );
                    continue;
                }
                var box = boxes[e.SymbolFrame];
                float x0 = e.Tx - box.Width / 2f + box.X,
                    x1 = x0 + e.A * box.Width,
                    x2 = x0 + e.C * box.Height,
                    x3 = x0 + e.A * box.Width + e.C * box.Height;
                float y0 = e.Ty - box.Height / 2f + box.Y,
                    y1 = y0 + e.B * box.Width,
                    y2 = y0 + e.D * box.Height,
                    y3 = y0 + e.B * box.Width + e.D * box.Height;
                float left = MathF.Min(MathF.Min(x0, x1), MathF.Min(x2, x3)),
                    right = MathF.Max(MathF.Max(x0, x1), MathF.Max(x2, x3)),
                    top = MathF.Min(MathF.Min(y0, y1), MathF.Min(y2, y3)),
                    bottom = MathF.Max(MathF.Max(y0, y1), MathF.Max(y2, y3));
                if (!first)
                {
                    left = MathF.Min(left, cx - w / 2f);
                    right = MathF.Max(right, cx + w / 2f);
                    top = MathF.Min(top, cy - h / 2f);
                    bottom = MathF.Max(bottom, cy + h / 2f);
                }
                w = right - left;
                h = bottom - top;
                cx = left + w / 2f;
                cy = top + h / 2f;
                first = false;
            }
            if (first)
                return;
            int width = (int)MathF.Ceiling(w - cx),
                height = (int)MathF.Ceiling(h - cy);
            frame.X = cx;
            frame.Y = cy;
            frame.Width = (int)MathF.Ceiling(1.1f * width);
            frame.Height = (int)MathF.Ceiling(1.1f * height);
        }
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

    /// <summary>Every object timeline of a normalised animation with its keys, parallel to the timeline's keys.</summary>
    internal static List<(ScmlTimeline Timeline, Key[] Keys)> ObjectTimelines(
        ScmlAnimation animation,
        Dictionary<int, (string Symbol, Dictionary<int, ScmlFile> Files)> files
    )
    {
        var refs = animation.Mainline.SelectMany(k => k.Objects).ToList();
        var refByKey = new Dictionary<(int Timeline, int Key), ScmlObjectRef>();
        foreach (var r in refs)
            refByKey.TryAdd((r.Timeline, r.Key), r);
        return animation.Timelines.Where(t => !IsBone(t)).Select(t => (t, Keys(animation, t, refs, refByKey, files))).ToList();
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

    // convert_timeline_to_frames (633-715); null draws nothing (alpha 0). The sample's Angle is in radians.
    private static Key? Sample(Line line, int t, ScmlAnimation animation, HashSet<(int Timeline, int Key)> forced)
    {
        var keys = line.Keys;
        int m = keys.Length;
        // Klei looks the set up with the timeline's index and the key's position, though it holds SCML ids.
        if (m == 0 || (!forced.Contains((line.Index, 0)) && keys[0].Time > t))
            return null;
        if (!forced.Contains((line.Index, m - 1)) && keys[m - 1].Time + FrameMs < t && !animation.Looping)
            return null;

        var (start, end, blend) = Bracket(line.Times, t, animation);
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

    // The key scan shared by objects and bones: an equal time stops, times below advance, the first time above ends.
    private static (int Start, int End, float Blend) Bracket(int[] times, int t, ScmlAnimation animation)
    {
        int m = times.Length;
        int start = 0,
            end = 0;
        for (int i = 0; i < m; i++)
        {
            if (times[i] == t)
            {
                (start, end) = (i, i);
                break;
            }
            if (times[i] < t)
                (start, end) = (i, i);
            else
            {
                end = i;
                break;
            }
        }
        int startTime = times[start],
            endTime = times[end];
        if (start == m - 1 && animation.Looping && times[start] != t)
            (end, endTime) = (0, animation.Length);

        float blend = endTime != startTime ? (float)(t - startTime) / (endTime - startTime) : 0f;
        return (start, end, blend);
    }

    private static float Lerp(float a, float b, float blend) => a + (b - a) * blend;

    // lerp_angle (258-297): the shorter arc, in radians.
    private static float LerpAngle(float start, float end, float blend)
    {
        if (MathF.Abs(end - start) > 180f)
            end += end < start ? 360f : -360f;
        return Radians(Lerp(start, end, blend));
    }

    internal static float Radians(float degrees) => degrees * 2f * 3.14159265f / 360f;

    // create_trans_rot_scale_pivot_matrix, convert_timeline_frame_to_element_frame (588-631); the angle is in radians.
    internal static (float A, float B, float C, float D, float Tx, float Ty) Matrix(Key s)
    {
        float cos = (float)Math.Cos(s.Angle),
            sin = (float)Math.Sin(s.Angle);
        float p0 = -(s.PivotX * s.Width),
            p1 = s.PivotY * s.Height;
        float a = cos * s.ScaleX,
            b = -sin * s.ScaleX,
            c = sin * s.ScaleY,
            d = cos * s.ScaleY;
        return (a, b, c, d, s.X + a * p0 + c * p1, -s.Y + b * p0 + d * p1);
    }
}
