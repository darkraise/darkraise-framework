namespace Darkraise.Games.DontStarve.Anim.Scml;

using System.Globalization;
using System.Security.Cryptography;
using Darkraise.Games.DontStarve.Anim.Export;
using Darkraise.Games.DontStarve.Anim.Render;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Pixels;

public sealed record ScmlExportPlan(
    ScmlProject Project,
    ScmlRecord Record,
    IReadOnlyList<ScmlExportImage> Images,
    ScmlLosses Losses
)
{
    internal AnimExportScene? Scene { get; init; }
    internal string Stem { get; init; } = "";
}

/// <summary>
/// One PNG of the project: the pixels of symbol frame <paramref name="FrameNumber"/>. A number the symbol holds no
/// frame for is transparent padding, written as a 1 × 1 transparent image.
/// </summary>
public sealed record ScmlExportImage(string RelativePath, uint SymbolHash, uint FrameNumber);

public sealed record ScmlExportResult(int Images, ScmlLosses Losses);

/// <summary>Maps exported animations to a Spriter project that Klei's scml.exe compiles back (spec R5).</summary>
public static class ScmlExport
{
    private const AnimFacing AllFacings = (AnimFacing)255;
    private const float MatrixTolerance = 1e-4f;
    private const int MaxFolderFiles = 65_535;
    private static readonly char[] Invalid = ['\\', '/', ':', '*', '?', '"', '<', '>', '|'];

    public static ScmlExportPlan Plan(
        AnimExportScene scene,
        BuildFile mainBuild,
        IReadOnlyList<Animation> variants,
        AnimFile source,
        string stem
    )
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(mainBuild);
        ArgumentNullException.ThrowIfNull(variants);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(stem);
        foreach (var v in variants)
        {
            if (!float.IsFinite(v.FrameRate) || v.FrameRate <= 0)
                throw new ScmlFormatException(
                    $"{v.Name} has frame rate {v.FrameRate.ToString("R", CultureInfo.InvariantCulture)}; Spriter projects need a positive rate."
                );
        }

        var exported = variants.Where(v => v.Frames.Count > 0).ToList();
        var names = new Names(scene, source);
        var counts = new Counts();
        var folders = Folders(scene, mainBuild, exported, names, counts);
        var byHash = folders.ToDictionary(f => f.Hash);

        var entities = new List<ScmlEntity>();
        var recordEntities = new List<ScmlRecordEntity>();
        var hashOnly = new HashSet<uint>();
        var trackNames = new HashSet<(uint Layer, uint Symbol)>();
        var animationNames = new List<string>();
        foreach (var bank in exported.Select(v => v.BankHash).Distinct())
        {
            if (names.Of(bank) is null)
                hashOnly.Add(bank);
            var animations = new List<ScmlAnimation>();
            var entry = new ScmlRecordEntity { Id = entities.Count, Name = names.Of(bank) };
            var used = new HashSet<string>(StringComparer.Ordinal);
            foreach (var v in exported.Where(v => v.BankHash == bank))
            {
                string name = Unique(v.Name + Suffix(v.Facing, counts), used, out bool renamed);
                if (renamed)
                    counts.DuplicateNames++;
                animationNames.Add(name);
                var (animation, recordAnimation) = Animation(animations.Count, name, v, scene, byHash, names, counts);
                foreach (var t in recordAnimation.Timelines)
                {
                    trackNames.Add((t.LayerHash, t.SymbolHash));
                    if (t.LayerName is null)
                        hashOnly.Add(t.LayerHash);
                }
                animations.Add(animation);
                entry.Animations.Add(recordAnimation);
            }
            entities.Add(new ScmlEntity(entities.Count, names.Show(bank), animations));
            recordEntities.Add(entry);
        }

        var project = new ScmlProject("b5", [.. folders.Select(f => f.Folder)], entities);
        for (int e = 0; e < entities.Count; e++)
        {
            for (int a = 0; a < entities[e].Animations.Count; a++)
                recordEntities[e].Animations[a].Fingerprint = ScmlRecord.Fingerprint(
                    project,
                    entities[e],
                    entities[e].Animations[a]
                );
        }

        var record = new ScmlRecord
        {
            BuildName = mainBuild.Name,
            AnimBinHash = Hex(AnimBinary.Write(source)),
            BuildBinHash = Hex(BuildBinary.Write(mainBuild)),
            Symbols =
            [
                .. folders.Select(f => new ScmlRecordSymbol
                {
                    Hash = f.Hash,
                    Name = names.Of(f.Hash),
                    Frames =
                    [
                        .. f.Frames.Select(x => new ScmlRecordSymbolFrame { Number = x.FrameNumber, Duration = x.Duration }),
                    ],
                }),
            ],
            Entities = recordEntities,
        };

        foreach (var f in folders.Where(f => names.Of(f.Hash) is null))
            hashOnly.Add(f.Hash);
        // main.cpp 2466-2492: the first animation whose name starts with BUILD sets every symbol frame's duration.
        string? buildAnimation = animationNames.FirstOrDefault(n => n.StartsWith("BUILD", StringComparison.Ordinal));
        uint kleiDuration = buildAnimation is not null && buildAnimation != "BUILD_PLAYER" ? 10u : 1u;
        float? otherRate = exported.Select(v => (float?)v.FrameRate).FirstOrDefault(r => r != 40f);
        var losses = new ScmlLosses(
            counts.Sheared,
            counts.Uncovered,
            counts.Degenerate,
            counts.ZeroSizeFrames,
            counts.DuplicateNames,
            trackNames
                .Where(t => names.Of(t.Layer) is not null)
                .Where(t => ScmlLayerNames.Cut($"{names.Show(t.Layer)}_0_{names.Show(t.Symbol)}") != names.Show(t.Layer))
                .Select(t => t.Layer)
                .Distinct()
                .Count(),
            hashOnly.Count,
            counts.UnmappedFacings,
            folders.Sum(f => f.Own.Values.Count(x => x.Duration != kleiDuration)),
            exported.Sum(v => v.Frames.Sum(x => x.Events.Count)),
            otherRate,
            counts.BoundsElements,
            exported.Count(v => v.FrameRate == otherRate),
            exported.Count
        );

        return new ScmlExportPlan(project, record, [.. folders.SelectMany(f => f.Images)], losses) { Scene = scene, Stem = stem };
    }

    public static ScmlExportResult Write(ScmlExportPlan plan, IExportSink sink, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(sink);
        var scene = plan.Scene ?? throw new InvalidOperationException("The plan was not made by ScmlExport.Plan.");
        ct.ThrowIfCancellationRequested();
        using (var scml = sink.Create($"{plan.Stem}.scml"))
            ScmlWriter.Write(scml, plan.Project);

        var pagesOf = new Dictionary<BuildFile, FramePages>(ReferenceEqualityComparer.Instance);
        var made = new Dictionary<(uint Symbol, uint Frame), (byte[] Png, string Hash)>();
        var hashes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var image in plan.Images)
        {
            ct.ThrowIfCancellationRequested();
            var key = (image.SymbolHash, image.FrameNumber);
            if (!made.TryGetValue(key, out var written))
            {
                var pixels = Extract(scene, image, pagesOf);
                written = (Encode(pixels, ct), ScmlRecord.PixelHash(pixels));
                made[key] = written;
            }
            hashes[image.RelativePath] = written.Hash;
            using var file = sink.Create(image.RelativePath);
            file.Write(written.Png);
        }

        // Last, because the record's pixel hashes are known only once every image is extracted.
        plan.Record.FrameHashes = hashes;
        using (var json = sink.Create(ScmlRecord.FileNameFor($"{plan.Stem}.scml")))
            plan.Record.Write(json);
        return new ScmlExportResult(plan.Images.Count, plan.Losses);
    }

    private sealed record FramePages(IReadOnlyList<BuildPagePixels?> List, float Scale);

    private static readonly FramePixels Transparent = new(1, 1, new byte[4]);

    private static byte[] Encode(FramePixels pixels, CancellationToken ct)
    {
        byte[] bgra = BuildAlpha.ToStraight(pixels.Premultiplied);
        for (int i = 0; i < bgra.Length; i += 4)
            (bgra[i], bgra[i + 2]) = (bgra[i + 2], bgra[i]);
        using var buffer = PixelBuffer.Wrap(bgra, pixels.Width, pixels.Height, PixelFormat.Bgra8, pixels.Width * 4);
        using var output = new MemoryStream();
        new PngCodec().Encode(
            [new EncodeFrame(buffer)],
            output,
            new PngEncoderOptions { ColorType = PngColorType.Rgba, BitDepth = 8 },
            ct
        );
        return output.ToArray();
    }

    /// <summary>The image's pixels; the transparent 1 × 1 image for padding (a number the symbol holds no frame for) and
    /// for a frame with no width or height. A frame whose pixels cannot be extracted is refused, never written blank.</summary>
    private static FramePixels Extract(AnimExportScene scene, ScmlExportImage image, Dictionary<BuildFile, FramePages> pagesOf)
    {
        string symbol = scene.NameOf(image.SymbolHash) ?? FormattableString.Invariant($"0x{image.SymbolHash:X8}");
        string Refusal(string reason) =>
            FormattableString.Invariant($"Symbol {symbol} frame {image.FrameNumber} cannot be extracted: {reason}");

        if (scene.Symbols.Resolve(image.SymbolHash) is not { } resolved)
            throw new InvalidDataException(Refusal("no build holds the symbol."));
        var frame = resolved.Symbol.Frames.FirstOrDefault(f => f.FrameNumber == image.FrameNumber);
        if (frame is null)
            return Transparent;
        if (!pagesOf.TryGetValue(resolved.Build, out var pages))
            pagesOf[resolved.Build] = pages = PagesOf(resolved);
        var vertices = resolved.Build.Vertices;
        long start = Math.Min(frame.VertexStart, vertices.Count),
            end = Math.Min((long)frame.VertexStart + frame.VertexCount, vertices.Count);
        for (long i = start; i < end; i++)
        {
            float w = vertices[(int)i].W;
            if (!float.IsFinite(w) || w < 0 || w >= pages.List.Count || pages.List[(int)w] is null)
                throw new InvalidDataException(
                    Refusal(FormattableString.Invariant($"its atlas page {w} is missing or does not decode."))
                );
        }

        FramePixels pixels;
        try
        {
            pixels = BuildFrameImage.Extract(resolved.Build, frame, pages.List, pages.Scale);
        }
        catch (InvalidDataException ex)
        {
            throw new InvalidDataException(Refusal(ex.Message), ex);
        }
        return pixels.Width == 0 || pixels.Height == 0 ? Transparent : pixels;
    }

    private static FramePages PagesOf(ResolvedSymbol resolved)
    {
        // W comes from the build file unchecked, so the page list is never longer than the pages the build names.
        // A build made in memory names none and draws from page 0 only.
        int limit = Math.Max(1, resolved.Build.AtlasNames.Count);
        int count = 0;
        foreach (var v in resolved.Build.Vertices)
        {
            if (float.IsFinite(v.W) && v.W >= 0 && v.W < limit)
                count = Math.Max(count, (int)v.W + 1);
        }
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
        return new FramePages(list, BuildTextureScale.Measure(resolved.Build, sizes).Scale);
    }

    private static List<FolderSymbol> Folders(
        AnimExportScene scene,
        BuildFile mainBuild,
        List<Animation> exported,
        Names names,
        Counts counts
    )
    {
        var symbols = new List<(uint Hash, IReadOnlyList<BuildSymbolFrame> Frames)>();
        var seen = new HashSet<uint>();
        foreach (var s in mainBuild.Symbols)
        {
            if (seen.Add(s.NameHash))
                symbols.Add((s.NameHash, scene.Symbols.Resolve(s.NameHash) is { } resolved ? resolved.Symbol.Frames : s.Frames));
        }
        foreach (var el in exported.SelectMany(v => v.Frames).SelectMany(f => f.Elements))
        {
            if (!seen.Contains(el.SymbolHash) && scene.Symbols.Resolve(el.SymbolHash) is { } resolved)
            {
                seen.Add(el.SymbolHash);
                symbols.Add((el.SymbolHash, resolved.Symbol.Frames));
            }
        }

        var dirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var folders = new List<FolderSymbol>(symbols.Count);
        foreach (var (hash, frames) in symbols)
        {
            string dir = Unique(SafeName(names.Show(hash)), dirs, out _);
            var own = new Dictionary<uint, BuildSymbolFrame>();
            foreach (var frame in frames)
                own.TryAdd(frame.FrameNumber, frame);
            var files = new List<ScmlFile>();
            var images = new List<ScmlExportImage>();
            long max = frames.Count == 0 ? -1 : frames.Max(f => (long)f.FrameNumber);
            // Every number up to the largest is padded, and a hostile build.bin can store a frame number up to 2^32 - 1.
            if (max >= MaxFolderFiles)
                throw new ScmlFormatException(
                    FormattableString.Invariant(
                        $"Symbol {names.Show(hash)} has frame number {max:N0}; a Spriter folder holds at most {MaxFolderFiles:N0} files."
                    )
                );
            for (int n = 0; n <= max; n++)
            {
                uint number = (uint)n;
                string path = FormattableString.Invariant($"{dir}/{dir}-{number}.png");
                if (own.TryGetValue(number, out var frame))
                {
                    int w = Round(frame.Width),
                        h = Round(frame.Height);
                    if (w == 0 || h == 0)
                        counts.ZeroSizeFrames++;
                    float pivotX = w == 0 ? 0.5f : (float)(0.5 - frame.X / (double)w);
                    float pivotY = h == 0 ? 0.5f : (float)(0.5 + frame.Y / (double)h);
                    files.Add(new ScmlFile(n, path, w, h, pivotX, pivotY, 0, 0));
                    images.Add(new ScmlExportImage(path, hash, number));
                }
                else if (Covering(frames, number) is { } covering)
                {
                    var copy = files[(int)covering.FrameNumber];
                    files.Add(copy with { Id = n, Name = path });
                    images.Add(new ScmlExportImage(path, hash, covering.FrameNumber));
                }
                else
                {
                    files.Add(new ScmlFile(n, path, 1, 1, 0.5f, 0.5f, 0, 0));
                    images.Add(new ScmlExportImage(path, hash, number));
                }
            }
            folders.Add(new FolderSymbol(hash, frames, own, new ScmlFolder(folders.Count, names.Show(hash), files), images));
        }
        return folders;
    }

    private static (ScmlAnimation Animation, ScmlRecordAnimation Record) Animation(
        int id,
        string name,
        Animation v,
        AnimExportScene scene,
        Dictionary<uint, FolderSymbol> byHash,
        Names names,
        Counts counts
    )
    {
        int last = v.Frames.Count - 1;
        int[] times = new int[v.Frames.Count];
        for (int i = 0; i < times.Length; i++)
            times[i] = (int)Math.Ceiling(i * 1000.0 / v.FrameRate);

        var drawn = new List<Drawn>[v.Frames.Count];
        for (int f = 0; f < drawn.Length; f++)
        {
            drawn[f] = [];
            var seen = new Dictionary<(uint, uint), int>();
            foreach (var el in v.Frames[f].Elements)
            {
                int k = seen.GetValueOrDefault((el.SymbolHash, el.LayerHash));
                seen[(el.SymbolHash, el.LayerHash)] = k + 1;
                switch (Classify(el, scene, byHash, out var folder, out uint file, out var d))
                {
                    case Shown.Uncovered:
                        counts.Uncovered++;
                        break;
                    case Shown.Degenerate:
                        counts.Degenerate++;
                        break;
                    case Shown.Drawn:
                        var (a, b, c, dd) = AnimMatrix.Compose(d with { SkewDegrees = 0 });
                        if (
                            Math.Abs(a - el.A) > MatrixTolerance
                            || Math.Abs(b - el.B) > MatrixTolerance
                            || Math.Abs(c - el.C) > MatrixTolerance
                            || Math.Abs(dd - el.D) > MatrixTolerance
                        )
                            counts.Sheared++;
                        // Klei looks the file up by position (main.cpp 986-991); padded folders always pass.
                        var files = folder!.Folder.Files;
                        bool atIndex = file < files.Count && files[(int)file].Id == file;
                        if (!atIndex)
                            counts.BoundsElements++;
                        var picture = atIndex ? files[(int)file] : files.First(x => x.Id == file);
                        var o = new ScmlObject(
                            folder.Folder.Id,
                            (int)file,
                            el.Tx,
                            -el.Ty + 0f,
                            picture.PivotX,
                            picture.PivotY,
                            -d.RotationDegrees + 0f,
                            d.ScaleX,
                            d.ScaleY,
                            1f
                        );
                        drawn[f].Add(new Drawn(new ScmlTrackKey(el.SymbolHash, el.LayerHash, k), o));
                        break;
                }
            }
        }

        var runs = ScmlTracks.Runs(v, el => Classify(el, scene, byHash, out _, out _, out _) == Shown.Drawn);
        var timelines = new List<ScmlTimeline>(runs.Count);
        var recordTimelines = new List<ScmlRecordTimeline>(runs.Count);
        var keyOf = new Dictionary<(ScmlTrackKey, int Frame), (int Timeline, int Key)>();
        var timelineNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var run in runs)
        {
            int timeline = timelines.Count;
            var (symbol, layer, k) = run.Key;
            string timelineName = FormattableString.Invariant($"{names.Show(layer)}_0_{names.Show(symbol)}");
            if (k > 0)
                timelineName += FormattableString.Invariant($"_{k}");
            if (run.Run > 1)
                timelineName += FormattableString.Invariant($"_r{run.Run}");
            var keys = new List<ScmlTimelineKey>();
            ScmlObject Object(int frame) => drawn[frame].First(x => x.Key == run.Key).Object;
            if (run.FirstFrame == last && times[last] > 0)
                keys.Add(new ScmlTimelineKey(keys.Count, times[last] - 1, 1, Object(last) with { Alpha = 0f }, null));
            for (int f = run.FirstFrame; f <= run.LastFrame; f++)
            {
                keyOf[(run.Key, f)] = (timeline, keys.Count);
                keys.Add(new ScmlTimelineKey(keys.Count, times[f], 1, Object(f), null));
            }
            if (run.LastFrame < last)
                keys.Add(
                    new ScmlTimelineKey(keys.Count, times[run.LastFrame] + 1, 1, Object(run.LastFrame) with { Alpha = 0f }, null)
                );
            timelines.Add(new ScmlTimeline(timeline, Unique(timelineName, timelineNames, out _), "sprite", keys));
            recordTimelines.Add(
                new ScmlRecordTimeline
                {
                    Id = timeline,
                    LayerHash = layer,
                    LayerName = names.Of(layer),
                    SymbolHash = symbol,
                    SymbolName = names.Of(symbol),
                }
            );
        }

        var mainline = new List<ScmlMainlineKey>(v.Frames.Count);
        for (int f = 0; f < v.Frames.Count; f++)
        {
            var refs = new List<ScmlObjectRef>(drawn[f].Count);
            for (int j = 0; j < drawn[f].Count; j++)
            {
                var (timeline, key) = keyOf[(drawn[f][j].Key, f)];
                refs.Add(new ScmlObjectRef(j, -1, timeline, key, drawn[f].Count - 1 - j));
            }
            mainline.Add(new ScmlMainlineKey(f, times[f], [], refs));
        }

        int interval = (int)Math.Round(1000.0 / v.FrameRate, MidpointRounding.AwayFromZero);
        int length = (times[last] + 24) / 25 * 25 + 26;
        var animation = new ScmlAnimation(id, name, length, false, interval, mainline, timelines);
        var record = new ScmlRecordAnimation
        {
            Id = id,
            Name = v.Name,
            Facing = (byte)v.Facing,
            BankHash = v.BankHash,
            BankName = names.Of(v.BankHash),
            FrameRate = v.FrameRate,
            Timelines = recordTimelines,
            Frames =
            [
                .. v.Frames.Select(f => new ScmlRecordFrame
                {
                    X = f.X,
                    Y = f.Y,
                    Width = f.Width,
                    Height = f.Height,
                    Events = [.. f.Events],
                }),
            ],
        };
        return (animation, record);
    }

    /// <summary>
    /// Drawn elements write the frame's own number when the symbol has it, else the covering frame's (the viewer's
    /// inclusive range rule), never a padding file's.
    /// </summary>
    private static Shown Classify(
        AnimElement el,
        AnimExportScene scene,
        Dictionary<uint, FolderSymbol> byHash,
        out FolderSymbol? folder,
        out uint file,
        out AnimDecomposition decomposition
    )
    {
        folder = null;
        file = 0;
        decomposition = default;
        if (scene.HiddenSymbols.Contains(el.SymbolHash) || scene.HiddenLayers.Contains(el.LayerHash))
            return Shown.Hidden;
        if (
            scene.Symbols.Resolve(el.SymbolHash) is not { } resolved
            || Covering(resolved.Symbol.Frames, el.SymbolFrame) is not { } covering
        )
            return Shown.Uncovered;
        if (AnimMatrix.Decompose(el.A, el.B, el.C, el.D) is not { } d)
            return Shown.Degenerate;
        folder = byHash[el.SymbolHash];
        file = folder.Own.ContainsKey(el.SymbolFrame) ? el.SymbolFrame : covering.FrameNumber;
        decomposition = d;
        return Shown.Drawn;
    }

    // In long, so a symbol frame ending at uint.MaxValue cannot wrap to cover nothing.
    private static BuildSymbolFrame? Covering(IReadOnlyList<BuildSymbolFrame> frames, uint number) =>
        frames.FirstOrDefault(f => f.FrameNumber <= number && number <= (long)f.FrameNumber + Math.Max(f.Duration, 1u) - 1);

    private static string Suffix(AnimFacing facing, Counts counts)
    {
        if (facing == AllFacings)
            return "";
        if (AnimFacingNames.Suffix(facing) is { } suffix)
            return suffix;
        counts.UnmappedFacings++;
        return FormattableString.Invariant($"_f{(byte)facing}");
    }

    private static int Round(float size) => (int)Math.Round((double)size, MidpointRounding.AwayFromZero);

    private static string Unique(string name, HashSet<string> used, out bool renamed)
    {
        string candidate = name;
        for (int n = 2; !used.Add(candidate); n++)
            candidate = FormattableString.Invariant($"{name}_{n}");
        renamed = candidate != name;
        return candidate;
    }

    private static string SafeName(string name)
    {
        var chars = name.ToCharArray();
        for (int i = 0; i < chars.Length; i++)
        {
            if (char.IsControl(chars[i]) || Array.IndexOf(Invalid, chars[i]) >= 0)
                chars[i] = '_';
        }
        string safe = new(chars);
        return safe.Trim('.', ' ').Length == 0 ? "_" : safe;
    }

    private static string Hex(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private enum Shown
    {
        Hidden,
        Uncovered,
        Degenerate,
        Drawn,
    }

    private readonly record struct Drawn(ScmlTrackKey Key, ScmlObject Object);

    /// <summary><paramref name="Own"/> maps each frame number to the first frame stored with it, the frame its file shows.</summary>
    private sealed record FolderSymbol(
        uint Hash,
        IReadOnlyList<BuildSymbolFrame> Frames,
        Dictionary<uint, BuildSymbolFrame> Own,
        ScmlFolder Folder,
        List<ScmlExportImage> Images
    );

    private sealed class Counts
    {
        public int Sheared;
        public int Uncovered;
        public int Degenerate;
        public int ZeroSizeFrames;
        public int DuplicateNames;
        public int UnmappedFacings;
        public int BoundsElements;
    }

    /// <summary>A hash's name from the scene, else from the source anim's table; <see cref="Show"/> falls back to 0x hex.</summary>
    private sealed class Names(AnimExportScene scene, AnimFile source)
    {
        public string? Of(uint hash) => scene.NameOf(hash) ?? (source.Names.TryGetName(hash, out string name) ? name : null);

        public string Show(uint hash) => Of(hash) ?? FormattableString.Invariant($"0x{hash:X8}");
    }
}
