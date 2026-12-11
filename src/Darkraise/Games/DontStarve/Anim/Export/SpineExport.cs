namespace Darkraise.Games.DontStarve.Anim.Export;

using System.Text.Json;
using Darkraise.Games.DontStarve.Anim.Render;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Pixels;

/// <summary>
/// <paramref name="Bones"/> counts the tracks (each a bone and a slot), not the root bone; <paramref name="Misses"/> is the
/// largest number of elements not drawn in any one frame of any variant.
/// </summary>
public sealed record SpineExportResult(int Images, int Bones, int Misses);

/// <summary>
/// Writes animations as one Spine 4.2 project: a bone and a slot per track (the k-th element of a frame with a given
/// symbol and layer), stepped keys per frame, and one PNG per symbol frame shown, under <c>images/</c>.
/// </summary>
public static class SpineExport
{
    private const string Root = "root";
    private const double DefaultFrameRate = 30;

    public static IReadOnlyList<string> AnimationNames(IReadOnlyList<Animation> variants)
    {
        ArgumentNullException.ThrowIfNull(variants);
        var facings = new Dictionary<string, HashSet<AnimFacing>>(StringComparer.Ordinal);
        foreach (var v in variants)
        {
            if (!facings.TryGetValue(v.Name, out var set))
                facings[v.Name] = set = [];
            set.Add(v.Facing);
        }
        var used = new HashSet<string>(StringComparer.Ordinal);
        var names = new List<string>(variants.Count);
        foreach (var v in variants)
        {
            string name =
                facings[v.Name].Count > 1
                    ? v.Name + (AnimFacingNames.Suffix(v.Facing) ?? FormattableString.Invariant($"_f{(byte)v.Facing}"))
                    : v.Name;
            names.Add(Unique(name, used));
        }
        return names;
    }

    public static SpineExportResult Write(
        AnimExportScene scene,
        IReadOnlyList<Animation> variants,
        string jsonName,
        IExportSink sink,
        CancellationToken ct,
        Action<int>? frameDone = null
    )
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(variants);
        ArgumentNullException.ThrowIfNull(jsonName);
        ArgumentNullException.ThrowIfNull(sink);
        if (variants.Count == 0)
            throw new ArgumentException("Choose at least one animation.", nameof(variants));

        var images = new SpineImages(scene, sink, ct);
        var tracks = new SpineTracks(scene);
        var frames = new List<Shown[][]>(variants.Count);
        int misses = 0;
        int done = 0;
        foreach (var v in variants)
        {
            var perFrame = new Shown[v.Frames.Count][];
            for (int f = 0; f < perFrame.Length; f++)
            {
                ct.ThrowIfCancellationRequested();
                var seen = new Dictionary<(uint, uint), int>();
                var shown = new List<Shown>();
                int frameMisses = 0;
                foreach (var el in v.Frames[f].Elements)
                {
                    int k = seen.GetValueOrDefault((el.SymbolHash, el.LayerHash));
                    seen[(el.SymbolHash, el.LayerHash)] = k + 1;
                    if (scene.HiddenSymbols.Contains(el.SymbolHash) || scene.HiddenLayers.Contains(el.LayerHash))
                        continue;
                    int track = tracks.Of(el.SymbolHash, el.LayerHash, k);
                    var pose = SpineBoneMath.Decompose(el);
                    string? attachment = null;
                    if (pose is not null)
                    {
                        if (images.Attachment(el) is { } shownAttachment)
                        {
                            attachment = shownAttachment.Name;
                            tracks.Shows(track, shownAttachment.Name, shownAttachment.Region);
                        }
                        else
                            frameMisses++;
                    }
                    shown.Add(new Shown(track, el, pose, attachment));
                }
                misses = Math.Max(misses, frameMisses);
                perFrame[f] = [.. shown];
                frameDone?.Invoke(++done);
            }
            frames.Add(perFrame);
        }

        int[] setup = SetupOrder(frames, tracks.Count);
        var bounds = Union(AnimExportBounds.Measure(scene, variants, ct), variants);
        using (var stream = sink.Create(jsonName))
        using (var json = new Utf8JsonWriter(stream))
        {
            json.WriteStartObject();
            WriteSkeleton(json, bounds);
            WriteBones(json, tracks);
            WriteSlots(json, tracks, setup);
            WriteSkin(json, tracks, setup);
            json.WriteStartObject("animations");
            var names = AnimationNames(variants);
            for (int i = 0; i < variants.Count; i++)
                WriteAnimation(json, names[i], variants[i], frames[i], tracks, setup);
            json.WriteEndObject();
            json.WriteEndObject();
        }
        return new SpineExportResult(images.Written, tracks.Count, misses);
    }

    /// <summary>One present track in a frame; <paramref name="Pose"/> is null for a degenerate element.</summary>
    private readonly record struct Shown(int Track, AnimElement Element, SpineBonePose? Pose, string? Attachment);

    private sealed record SpineRegion(string Path, double X, double Y, double Width, double Height);

    private static string Unique(string name, HashSet<string> used)
    {
        string candidate = name;
        for (int n = 2; !used.Add(candidate); n++)
            candidate = FormattableString.Invariant($"{name}_{n}");
        return candidate;
    }

    private static string Show(AnimExportScene scene, uint hash) =>
        scene.NameOf(hash) ?? FormattableString.Invariant($"0x{hash:X8}");

    // The first exported frame's tracks back to front, then every other track in first-appearance order.
    private static int[] SetupOrder(List<Shown[][]> frames, int trackCount)
    {
        var first = frames.SelectMany(f => f).FirstOrDefault() ?? [];
        var order = new List<int>(trackCount);
        for (int i = first.Length - 1; i >= 0; i--)
            order.Add(first[i].Track);
        var placed = new HashSet<int>(order);
        for (int t = 0; t < trackCount; t++)
            if (!placed.Contains(t))
                order.Add(t);
        return [.. order];
    }

    private static AnimBoundsF Union(AnimExportBounds measured, IReadOnlyList<Animation> variants)
    {
        float left = float.MaxValue,
            top = float.MaxValue,
            right = float.MinValue,
            bottom = float.MinValue;
        bool any = false;
        foreach (var v in variants)
            for (int f = 0; f < v.Frames.Count; f++)
            {
                var b = measured.Frame(v, f);
                if (b.IsEmpty)
                    continue;
                any = true;
                left = Math.Min(left, b.Left);
                top = Math.Min(top, b.Top);
                right = Math.Max(right, b.Right);
                bottom = Math.Max(bottom, b.Bottom);
            }
        return any ? new AnimBoundsF(left, top, right, bottom) : default;
    }

    private static void WriteSkeleton(Utf8JsonWriter json, AnimBoundsF bounds)
    {
        int left = 0,
            top = 0,
            right = 0,
            bottom = 0;
        if (!bounds.IsEmpty)
            (left, top, right, bottom) = (
                (int)MathF.Floor(bounds.Left),
                (int)MathF.Floor(bounds.Top),
                (int)MathF.Ceiling(bounds.Right),
                (int)MathF.Ceiling(bounds.Bottom)
            );
        json.WriteStartObject("skeleton");
        json.WriteString("spine", "4.2.00");
        json.WriteNumber("x", left);
        json.WriteNumber("y", -bottom);
        json.WriteNumber("width", right - left);
        json.WriteNumber("height", bottom - top);
        json.WriteString("images", "./images/");
        json.WriteEndObject();
    }

    private static void WriteBones(Utf8JsonWriter json, SpineTracks tracks)
    {
        json.WriteStartArray("bones");
        json.WriteStartObject();
        json.WriteString("name", Root);
        json.WriteEndObject();
        for (int t = 0; t < tracks.Count; t++)
        {
            json.WriteStartObject();
            json.WriteString("name", tracks.Name(t));
            json.WriteString("parent", Root);
            json.WriteEndObject();
        }
        json.WriteEndArray();
    }

    private static void WriteSlots(Utf8JsonWriter json, SpineTracks tracks, int[] setup)
    {
        json.WriteStartArray("slots");
        foreach (int t in setup)
        {
            json.WriteStartObject();
            json.WriteString("name", tracks.Name(t));
            json.WriteString("bone", tracks.Name(t));
            json.WriteEndObject();
        }
        json.WriteEndArray();
    }

    private static void WriteSkin(Utf8JsonWriter json, SpineTracks tracks, int[] setup)
    {
        json.WriteStartArray("skins");
        json.WriteStartObject();
        json.WriteString("name", "default");
        json.WriteStartObject("attachments");
        foreach (int t in setup)
        {
            var shown = tracks.Attachments(t);
            if (shown.Count == 0)
                continue;
            json.WriteStartObject(tracks.Name(t));
            foreach (var (name, region) in shown)
            {
                json.WriteStartObject(name);
                json.WriteString("path", region.Path);
                json.WriteNumber("x", region.X);
                json.WriteNumber("y", region.Y);
                json.WriteNumber("width", region.Width);
                json.WriteNumber("height", region.Height);
                json.WriteEndObject();
            }
            json.WriteEndObject();
        }
        json.WriteEndObject();
        json.WriteEndObject();
        json.WriteEndArray();
    }

    private static void WriteAnimation(
        Utf8JsonWriter json,
        string name,
        Animation v,
        Shown[][] frames,
        SpineTracks tracks,
        int[] setup
    )
    {
        double rate = v.FrameRate > 0 ? v.FrameRate : DefaultFrameRate;
        var byTrack = new Shown?[frames.Length][];
        for (int f = 0; f < frames.Length; f++)
        {
            byTrack[f] = new Shown?[tracks.Count];
            foreach (var s in frames[f])
                byTrack[f][s.Track] = s;
        }

        json.WriteStartObject(name);
        json.WriteStartObject("slots");
        if (frames.Length > 0)
            foreach (int t in setup)
            {
                json.WriteStartObject(tracks.Name(t));
                json.WriteStartArray("attachment");
                string? previous = null;
                for (int f = 0; f < frames.Length; f++)
                {
                    string? attachment = byTrack[f][t]?.Attachment;
                    if (f == 0 || attachment != previous)
                        WriteAttachmentKey(json, f / rate, attachment);
                    previous = attachment;
                }
                // Spine takes the duration from the latest key: this one makes it n / rate, so the last frame shows for a
                // full frame when the animation loops, as on the canvas.
                WriteAttachmentKey(json, frames.Length / rate, previous);
                json.WriteEndArray();
                json.WriteEndObject();
                json.Flush();
            }
        json.WriteEndObject();

        json.WriteStartObject("bones");
        if (frames.Length > 0)
            for (int t = 0; t < tracks.Count; t++)
            {
                var poses = new SpineBonePose[frames.Length];
                for (int f = 0; f < frames.Length; f++)
                    poses[f] = byTrack[f][t] switch
                    {
                        null => new SpineBonePose(0, 0, 0, 1, 1, 0, 0),
                        { Pose: { } pose } => pose,
                        { Element: var el } => new SpineBonePose(el.Tx, -(double)el.Ty + 0.0, 0, 0, 0, 0, 0),
                    };
                json.WriteStartObject(tracks.Name(t));
                WriteKeys(json, "translate", poses, rate, p => (p.X, p.Y), "x", "y");
                WriteKeys(json, "rotate", poses, rate, p => (p.Rotation, 0), "value", null);
                WriteKeys(json, "scale", poses, rate, p => (p.ScaleX, p.ScaleY), "x", "y");
                WriteKeys(json, "shear", poses, rate, p => (p.ShearX, p.ShearY), "x", "y");
                json.WriteEndObject();
                // The writer holds everything it has written until flushed; a whole bank keys every track on every frame.
                json.Flush();
            }
        json.WriteEndObject();

        WriteDrawOrder(json, frames, tracks, setup, rate);
        json.WriteEndObject();
    }

    private static void WriteAttachmentKey(Utf8JsonWriter json, double time, string? attachment)
    {
        json.WriteStartObject();
        json.WriteNumber("time", time);
        if (attachment is not null)
            json.WriteString("name", attachment);
        json.WriteEndObject();
    }

    private static void WriteKeys(
        Utf8JsonWriter json,
        string timeline,
        SpineBonePose[] poses,
        double rate,
        Func<SpineBonePose, (double First, double Second)> values,
        string first,
        string? second
    )
    {
        json.WriteStartArray(timeline);
        for (int f = 0; f < poses.Length; f++)
        {
            var (a, b) = values(poses[f]);
            json.WriteStartObject();
            json.WriteNumber("time", f / rate);
            json.WriteNumber(first, a);
            if (second is not null)
                json.WriteNumber(second, b);
            json.WriteString("curve", "stepped");
            json.WriteEndObject();
        }
        json.WriteEndArray();
    }

    // A frame's order keeps absent tracks at their setup positions and fills the positions its present tracks hold
    // with those tracks back to front. A key goes wherever that order differs from the one in effect.
    private static void WriteDrawOrder(Utf8JsonWriter json, Shown[][] frames, SpineTracks tracks, int[] setup, double rate)
    {
        var setupIndex = new int[setup.Length];
        for (int i = 0; i < setup.Length; i++)
            setupIndex[setup[i]] = i;
        int[] inEffect = setup;
        bool open = false;
        for (int f = 0; f < frames.Length; f++)
        {
            var positions = frames[f].Select(s => setupIndex[s.Track]).Order().ToArray();
            int[] order = (int[])setup.Clone();
            for (int i = 0; i < positions.Length; i++)
                order[positions[i]] = frames[f][frames[f].Length - 1 - i].Track;
            if (order.AsSpan().SequenceEqual(inEffect))
                continue;
            inEffect = order;
            if (!open)
            {
                json.WriteStartArray("drawOrder");
                open = true;
            }
            json.WriteStartObject();
            json.WriteNumber("time", f / rate);
            if (!order.AsSpan().SequenceEqual(setup))
            {
                var positionOf = new int[order.Length];
                for (int i = 0; i < order.Length; i++)
                    positionOf[order[i]] = i;
                json.WriteStartArray("offsets");
                for (int s = 0; s < setup.Length; s++)
                {
                    int offset = positionOf[setup[s]] - s;
                    if (offset == 0)
                        continue;
                    json.WriteStartObject();
                    json.WriteString("slot", tracks.Name(setup[s]));
                    json.WriteNumber("offset", offset);
                    json.WriteEndObject();
                }
                json.WriteEndArray();
            }
            json.WriteEndObject();
        }
        if (open)
            json.WriteEndArray();
    }

    private sealed class SpineTracks(AnimExportScene scene)
    {
        private readonly Dictionary<(uint, uint, int), int> index = [];
        private readonly List<string> names = [];
        private readonly HashSet<string> used = new(StringComparer.Ordinal) { Root };
        private readonly List<List<(string Name, SpineRegion Region)>> attachments = [];

        public int Count => names.Count;

        public string Name(int track) => names[track];

        public List<(string Name, SpineRegion Region)> Attachments(int track) => attachments[track];

        public int Of(uint symbol, uint layer, int k)
        {
            if (index.TryGetValue((symbol, layer, k), out int track))
                return track;
            track = names.Count;
            index[(symbol, layer, k)] = track;
            names.Add(Unique(FormattableString.Invariant($"{Show(scene, symbol)}_{Show(scene, layer)}_{k}"), used));
            attachments.Add([]);
            return track;
        }

        public void Shows(int track, string attachment, SpineRegion region)
        {
            var list = attachments[track];
            if (!list.Exists(a => a.Name == attachment))
                list.Add((attachment, region));
        }
    }

    /// <summary>The images of the symbol frames shown, each extracted and written the first time it is used.</summary>
    private sealed class SpineImages(AnimExportScene scene, IExportSink sink, CancellationToken ct)
    {
        private static readonly char[] Invalid = ['\\', '/', ':', '*', '?', '"', '<', '>', '|'];

        private sealed record Pages(IReadOnlyList<BuildPagePixels?> List, float Scale);

        private readonly Dictionary<BuildFile, Pages> pagesOf = new(ReferenceEqualityComparer.Instance);

        // Null marks a symbol frame whose image cannot be made, so it is never retried.
        private readonly Dictionary<(uint Symbol, uint Frame), SpineRegion?> regions = [];
        private readonly HashSet<string> paths = new(StringComparer.OrdinalIgnoreCase);

        public int Written { get; private set; }

        /// <summary>The attachment the element shows, or null for a miss.</summary>
        public (string Name, SpineRegion Region)? Attachment(AnimElement el)
        {
            if (scene.Symbols.Resolve(el.SymbolHash) is not { } resolved)
                return null;
            var frame = resolved.Symbol.Frames.FirstOrDefault(f =>
                f.FrameNumber <= el.SymbolFrame && el.SymbolFrame <= f.FrameNumber + Math.Max(f.Duration, 1u) - 1
            );
            if (frame is null)
                return null;
            var key = (el.SymbolHash, frame.FrameNumber);
            if (!regions.TryGetValue(key, out var region))
                regions[key] = region = Make(resolved, frame, el.SymbolHash);
            return region is null
                ? null
                : (FormattableString.Invariant($"{Show(scene, el.SymbolHash)}-{frame.FrameNumber}"), region);
        }

        private SpineRegion? Make(ResolvedSymbol resolved, BuildSymbolFrame frame, uint symbol)
        {
            ct.ThrowIfCancellationRequested();
            var pages = PagesOf(resolved);
            var vertices = resolved.Build.Vertices;
            long start = Math.Min(frame.VertexStart, vertices.Count),
                end = Math.Min((long)frame.VertexStart + frame.VertexCount, vertices.Count);
            for (long i = start; i < end; i++)
            {
                float w = vertices[(int)i].W;
                if (!float.IsFinite(w) || w < 0 || w >= pages.List.Count || pages.List[(int)w] is null)
                    return null;
            }

            FramePixels image;
            try
            {
                image = BuildFrameImage.Extract(resolved.Build, frame, pages.List, pages.Scale);
            }
            catch (InvalidDataException)
            {
                return null;
            }
            if (image.Width == 0 || image.Height == 0)
                return null;

            byte[] bgra = BuildAlpha.ToStraight(image.Premultiplied);
            for (int i = 0; i < bgra.Length; i += 4)
                (bgra[i], bgra[i + 2]) = (bgra[i + 2], bgra[i]);
            string dir = SafeName(Show(scene, symbol));
            string stem = FormattableString.Invariant($"{dir}/{dir}-{frame.FrameNumber}");
            string path = stem;
            for (int n = 2; !paths.Add(path); n++)
                path = FormattableString.Invariant($"{stem}_{n}");
            using var png = new MemoryStream();
            using (var buffer = PixelBuffer.Wrap(bgra, image.Width, image.Height, PixelFormat.Bgra8, image.Width * 4))
                new PngCodec().Encode(
                    [new EncodeFrame(buffer)],
                    png,
                    new PngEncoderOptions { ColorType = PngColorType.Rgba, BitDepth = 8 },
                    ct
                );
            using (var file = sink.Create($"images/{path}.png"))
                png.WriteTo(file);
            Written++;
            return new SpineRegion(path, frame.X, -(double)frame.Y + 0.0, frame.Width, frame.Height);
        }

        private Pages PagesOf(ResolvedSymbol resolved)
        {
            if (pagesOf.TryGetValue(resolved.Build, out var known))
                return known;
            // W comes from the build file unchecked, so the page list is never longer than the pages the build names.
            // A build made in memory names none and draws from page 0 only.
            int limit = Math.Max(1, resolved.Build.AtlasNames.Count);
            int count = 0;
            foreach (var v in resolved.Build.Vertices)
                if (float.IsFinite(v.W) && v.W >= 0 && v.W < limit)
                    count = Math.Max(count, (int)v.W + 1);
            var list = new BuildPagePixels?[count];
            var sizes = new (int Width, int Height)?[count];
            for (int i = 0; i < count; i++)
            {
                if (
                    resolved.Pages.Page(i) is { } level
                    && level.Width >= 1
                    && level.Height >= 1
                    && level.Rgba is { } rgba
                    && rgba.LongLength == (long)level.Width * level.Height * 4
                )
                {
                    list[i] = new BuildPagePixels(level.Width, level.Height, rgba);
                    sizes[i] = (level.Width, level.Height);
                }
            }
            var pages = new Pages(list, BuildTextureScale.Measure(resolved.Build, sizes).Scale);
            pagesOf[resolved.Build] = pages;
            return pages;
        }

        private static string SafeName(string name)
        {
            var chars = name.ToCharArray();
            for (int i = 0; i < chars.Length; i++)
                if (char.IsControl(chars[i]) || Array.IndexOf(Invalid, chars[i]) >= 0)
                    chars[i] = '_';
            string safe = new(chars);
            return safe.Trim('.', ' ').Length == 0 ? "_" : safe;
        }
    }
}
