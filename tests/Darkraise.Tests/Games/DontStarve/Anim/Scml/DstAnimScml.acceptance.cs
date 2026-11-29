namespace Darkraise.Tests.Games.DontStarve.Anim.Scml;

using System.Security.Cryptography;
using System.Text;
using Darkraise.Games.DontStarve.Anim;
using Darkraise.Games.DontStarve.Anim.Scml;
using Darkraise.Games.DontStarve.Formats;
using Darkraise.Imaging.Formats;
using static Darkraise.Tests.Games.DontStarve.Anim.Scml.ScmlExportKit;
using static Darkraise.Tests.Games.DontStarve.Anim.Scml.ScmlImportKit;

/// <summary>
/// Acceptance tests for docs/dforge/specs/2026-11-06-dst-anim-scml-design.md, written from the spec's A-statements and
/// driven through the public Scml API only. The modder-side statements (A9-A11, A13-A15, A17, A19, A20) have no
/// framework surface and are not covered here.
/// </summary>
[Trait("Category", "Corpus")]
public sealed class DstAnimScmlAcceptance(ITestOutputHelper output)
{
    // ---- shared helpers -------------------------------------------------------------------------------------------

    private static List<string> AnimDiffs(AnimFile ours, AnimFile klei, HashSet<string> unnamedLayerAnimations)
    {
        var d = new List<string>();
        if (ours.Animations.Count != klei.Animations.Count)
        {
            d.Add($"animation count ours {ours.Animations.Count}, scml.exe {klei.Animations.Count}");
            return d;
        }
        for (int i = 0; i < klei.Animations.Count; i++)
        {
            Animation o = ours.Animations[i],
                k = klei.Animations[i];
            string at = $"animation {i} '{k.Name}'";
            if (
                o.Name != k.Name
                || o.Facing != k.Facing
                || o.BankHash != k.BankHash
                || o.FrameRate != k.FrameRate
                || o.Frames.Count != k.Frames.Count
            )
            {
                d.Add(
                    $"{at}: header ours {o.Name}/{o.Facing}/{o.BankHash:X8}/{o.FrameRate}/{o.Frames.Count} scml.exe {k.Name}/{k.Facing}/{k.BankHash:X8}/{k.FrameRate}/{k.Frames.Count}"
                );
                continue;
            }
            bool layers = !unnamedLayerAnimations.Contains(k.Name);
            for (int f = 0; f < k.Frames.Count; f++)
            {
                AnimFrame fo = o.Frames[f],
                    fk = k.Frames[f];
                string where = $"{at} frame {f}";
                if (fo.Elements.Count != fk.Elements.Count)
                {
                    d.Add($"{where}: ours {fo.Elements.Count} elements, scml.exe {fk.Elements.Count}");
                    continue;
                }
                for (int e = 0; e < fk.Elements.Count; e++)
                {
                    AnimElement a = fo.Elements[e],
                        b = fk.Elements[e];
                    if (a.SymbolHash != b.SymbolHash || a.SymbolFrame != b.SymbolFrame || (layers && a.LayerHash != b.LayerHash))
                        d.Add($"{where} element {e}: identity differs");
                    else if (
                        Math.Abs(a.A - b.A) > 1e-4f
                        || Math.Abs(a.B - b.B) > 1e-4f
                        || Math.Abs(a.C - b.C) > 1e-4f
                        || Math.Abs(a.D - b.D) > 1e-4f
                        || Math.Abs(a.Tx - b.Tx) > 1e-3f
                        || Math.Abs(a.Ty - b.Ty) > 1e-3f
                    )
                        d.Add(
                            $"{where} element {e}: matrix ours ({a.A},{a.B},{a.C},{a.D},{a.Tx},{a.Ty}) scml.exe ({b.A},{b.B},{b.C},{b.D},{b.Tx},{b.Ty})"
                        );
                }
                bool oursInitialised = fo.Width != 0 || fo.Height != 0 || fo.X != 0 || fo.Y != 0;
                if (
                    oursInitialised
                    && (
                        Math.Abs(fo.X - fk.X) > 1e-2f
                        || Math.Abs(fo.Y - fk.Y) > 1e-2f
                        || Math.Abs(fo.Width - fk.Width) > 1e-2f
                        || Math.Abs(fo.Height - fk.Height) > 1e-2f
                    )
                )
                    d.Add(
                        $"{where}: bounds ours ({fo.X},{fo.Y},{fo.Width},{fo.Height}) scml.exe ({fk.X},{fk.Y},{fk.Width},{fk.Height})"
                    );
            }
        }
        return d;
    }

    private static HashSet<string> UnnamedAnimations(ScmlProject project) =>
        project
            .Entities.SelectMany(e => e.Animations)
            .Where(a => a.Timelines.Any(t => string.IsNullOrEmpty(t.Name)))
            .Select(a => ScmlLayerNames.Facing(a.Name).Name)
            .ToHashSet();

    private static void TryDelete(string dir)
    {
        try
        {
            Directory.Delete(dir, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static int[] Counts(ScmlImportResult r, string animation) =>
        r.Anim.Animations.Single(a => a.Name == animation).Frames.Select(f => f.Elements.Count).ToArray();

    private sealed record CorpusRun(
        string Name,
        string ScmlPath,
        ScmlProject? Project,
        ScmlImportResult? Ours,
        string? OurRefusal,
        bool OracleRefused,
        string OracleOutput,
        OracleZip? Klei
    );

    private static readonly Lazy<List<CorpusRun>> Corpus = new(RunCorpus);

    private static List<CorpusRun> RunCorpus()
    {
        var projects = ScmlCorpus.Projects();
        ScmlOracle.RequireCompiler();
        string temp = DstCorpus.TempDir("scml-accept");
        AppDomain.CurrentDomain.ProcessExit += (_, _) => TryDelete(temp);
        string compiler = ScmlOracle.CopyCompiler(temp);
        var runs = new List<CorpusRun>();
        for (int i = 0; i < projects.Count; i++)
        {
            string copy = ScmlParity.CopiedScml(ScmlCorpus.CopyProject(projects[i], temp), projects[i]);
            string modDir = Directory.CreateDirectory(Path.Combine(temp, $"out-{i}")).FullName;
            var run = ScmlOracle.Compile(compiler, copy, modDir, force: true, ignoreSelfDate: false);
            bool refused = run.ExitCode != 0 || run.ZipPath is null;
            ScmlProject? project = null;
            ScmlImportResult? ours = null;
            string? refusal = null;
            try
            {
                ours = ScmlParity.CompileFile(copy, out project);
            }
            catch (ScmlFormatException ex)
            {
                refusal = ex.Message;
            }
            runs.Add(
                new CorpusRun(
                    Path.GetFileName(projects[i]),
                    copy,
                    project,
                    ours,
                    refusal,
                    refused,
                    run.Output,
                    refused ? null : ScmlParity.ReadZip(run.ZipPath!)
                )
            );
        }
        return runs;
    }

    // ---- A1 -------------------------------------------------------------------------------------------------------

    [Fact]
    public void a1_corpus_import_matches_scml_exe_animations_elements_and_bounds()
    {
        var failures = new List<string>();
        foreach (var c in Corpus.Value)
        {
            if (c.OracleRefused)
            {
                if (c.OurRefusal is null)
                    failures.Add($"{c.Name}: scml.exe refused, ours accepted");
                else if (
                    !ScmlParity.SameCause(c.OurRefusal, ScmlParity.OracleCause(c.OracleOutput))
                    && !ScmlParity.IsNoAnimationRefusal(c.OurRefusal, c.OracleOutput)
                )
                    failures.Add(
                        $"{c.Name}: refusal causes differ: ours '{c.OurRefusal}' vs scml.exe '{ScmlParity.OracleCause(c.OracleOutput)}'"
                    );
                continue;
            }
            if (c.OurRefusal is not null)
            {
                failures.Add($"{c.Name}: ours refused ('{c.OurRefusal}'), scml.exe accepted");
                continue;
            }
            failures.AddRange(
                AnimDiffs(c.Ours!.Anim, c.Klei!.Anim, UnnamedAnimations(c.Project!)).Take(5).Select(x => $"{c.Name}: {x}")
            );
        }
        output.WriteLine($"{Corpus.Value.Count} projects, {Corpus.Value.Count(c => c.OracleRefused)} refused by scml.exe");
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures.Take(20)));
    }

    // ---- A2 -------------------------------------------------------------------------------------------------------

    [Fact]
    public void a2_corpus_build_matches_scml_exe_per_frame_and_pixels_stay_within_bound()
    {
        var failures = new List<string>();
        int skipped = 0,
            checkedFrames = 0;
        foreach (var c in Corpus.Value.Where(c => !c.OracleRefused && c.OurRefusal is null))
        {
            failures.AddRange(ScmlParity.CompareBuild(c.Ours!.Build, c.Klei!.Build).Take(5).Select(x => $"{c.Name}: {x}"));
            string dir = Path.GetDirectoryName(c.ScmlPath)!;
            var duplicates = ScmlParity.DuplicateBaseNames(c.Project!);
            foreach (
                var (build, pages) in new[]
                {
                    (c.Ours.Build, ScmlParity.PageList(c.Ours.Pages)),
                    (c.Klei.Build, ScmlParity.PageList(c.Klei.Pages)),
                }
            )
            foreach (var frame in build.Symbols.SelectMany(s => s.Frames.Select(f => (s.NameHash, Frame: f))))
            {
                var file = ScmlParity.FileOf(c.Project!, frame.NameHash, frame.Frame.FrameNumber);
                if (file is null || duplicates.Contains(ScmlParity.BaseName(file.Name)))
                {
                    skipped++;
                    continue;
                }
                byte[] png = File.ReadAllBytes(Path.Combine(dir, file.Name.Replace('/', Path.DirectorySeparatorChar)));
                var decoded = RgbaPng.Decode(png);
                if (decoded.Width != file.Width || decoded.Height != file.Height)
                {
                    skipped++;
                    continue;
                }
                checkedFrames++;
                int diff = ScmlParity.MaxPixelDifference(build, pages, frame.Frame, png);
                if (diff > ScmlParity.PixelBound)
                    failures.Add($"{c.Name} {file.Name}: pixel difference {diff} > {ScmlParity.PixelBound}");
            }
        }
        output.WriteLine(
            $"pixel clause: {checkedFrames} frames checked, {skipped} skipped (duplicate base name or size mismatch)"
        );
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures.Take(20)));
    }

    // ---- A3 -------------------------------------------------------------------------------------------------------

    private static ScmlProject LayerCutProject() =>
        Project(
            [Folder(0, "a", SFile(0, "a/a-0.png", 10, 10))],
            Entity(
                0,
                "ent",
                Clip(
                    0,
                    "cuts",
                    100,
                    true,
                    [MKey(0, 0, Ref(0, 0, 0, 0), Ref(1, 1, 0, 1), Ref(2, 2, 0, 2), Ref(3, 3, 0, 3))],
                    Line(0, "leg_0", TKey(0, 0, Obj(0, 0))),
                    Line(1, "hat1", TKey(0, 0, Obj(0, 0))),
                    Line(2, "0arm", TKey(0, 0, Obj(0, 0))),
                    Line(3, "body/torso", TKey(0, 0, Obj(0, 0)))
                )
            )
        );

    private static ScmlProject FacingProject() =>
        Project(
            [Folder(0, "a", SFile(0, "a/a-0.png", 10, 10))],
            Entity(
                0,
                "ent",
                Clip(0, "walk_upside", 100, true, [MKey(0, 0, Ref(0, 0, 0))], Line(0, "l", TKey(0, 0, Obj(0, 0)))),
                Clip(1, "plain", 100, true, [MKey(0, 0, Ref(0, 0, 0))], Line(0, "l", TKey(0, 0, Obj(0, 0)))),
                Clip(2, "run_down", 100, true, [MKey(0, 0, Ref(0, 0, 0))], Line(0, "l", TKey(0, 0, Obj(0, 0))))
            )
        );

    private static ScmlProject AlphaProject() =>
        Project(
            [Folder(0, "a", SFile(0, "a/a-0.png", 10, 10))],
            Entity(
                0,
                "ent",
                Clip(
                    0,
                    "alpha",
                    100,
                    true,
                    [MKey(0, 0, Ref(0, 0, 0, 0), Ref(1, 1, 0, 1))],
                    Line(0, "lo", TKey(0, 0, Obj(0, 0, alpha: 0.49f))),
                    Line(1, "hi", TKey(0, 0, Obj(0, 0, alpha: 0.5f)))
                )
            )
        );

    private static ScmlProject ZOrderProject() =>
        Project(
            [Folder(0, "a", SFile(0, "a/a-0.png", 10, 10))],
            Entity(
                0,
                "ent",
                Clip(
                    0,
                    "zorder",
                    100,
                    true,
                    [MKey(0, 0, Ref(0, 0, 0, 0), Ref(1, 1, 0, 5))],
                    Line(0, "back", TKey(0, 0, Obj(0, 0))),
                    Line(1, "front", TKey(0, 0, Obj(0, 0)))
                )
            )
        );

    private static ScmlProject MotionProject() =>
        Project(
            [Folder(0, "a", SFile(0, "a/a-0.png", 10, 10))],
            Entity(
                0,
                "ent",
                Clip(
                    0,
                    "loop",
                    100,
                    true,
                    [MKey(0, 0, Ref(0, 0, 0))],
                    Line(0, "l", TKey(0, 0, Obj(0, 0, 0, 0)), TKey(1, 50, Obj(0, 0, 10, 0)))
                ),
                Clip(
                    1,
                    "hold",
                    100,
                    false,
                    [MKey(0, 0, Ref(0, 0, 0))],
                    Line(0, "l", TKey(0, 0, Obj(0, 0, 0, 0)), TKey(1, 50, Obj(0, 0, 10, 0)))
                ),
                Clip(
                    2,
                    "arc",
                    125,
                    false,
                    [MKey(0, 0, Ref(0, 0, 0)), MKey(1, 100, Ref(0, 0, 1))],
                    Line(0, "l", TKey(0, 0, Obj(0, 0, angle: 350)), TKey(1, 100, Obj(0, 0, angle: 10)))
                ),
                Clip(
                    3,
                    "gap",
                    150,
                    false,
                    [MKey(0, 0, Ref(0, 0, 0)), MKey(1, 100)],
                    Line(0, "l", TKey(0, 0, Obj(0, 0)), TKey(1, 50, Obj(0, 0, 10)))
                ),
                Clip(
                    4,
                    "gap_loop",
                    150,
                    true,
                    [MKey(0, 0, Ref(0, 0, 0)), MKey(1, 100)],
                    Line(0, "l", TKey(0, 0, Obj(0, 0)), TKey(1, 50, Obj(0, 0, 10)))
                )
            )
        );

    private static ScmlProject BuildNamed(string buildAnimation) =>
        Project(
            [Folder(0, "a", SFile(0, "a/a-0.png", 10, 10), SFile(1, "a/a-1.png", 10, 10))],
            Entity(
                0,
                "ent",
                Clip(0, "idle", 100, true, [MKey(0, 0, Ref(0, 0, 0))], Line(0, "l", TKey(0, 0, Obj(0, 0)))),
                Clip(1, buildAnimation, 100, true, [MKey(0, 0, Ref(0, 0, 0))], Line(0, "l", TKey(0, 0, Obj(0, 1))))
            )
        );

    [Fact]
    public void a3_synthetic_rule_cases_compile_to_the_stated_frames_and_agree_with_scml_exe()
    {
        // gap after the last key, looping blend, hold within 25 ms, shorter arc
        var motion = Compile(MotionProject(), ImagesFor(MotionProject()), composeOnly: true);
        Assert.Equal(new[] { 1, 1, 1, 1, 0, 0 }, Counts(motion, "gap"));
        Assert.Equal(new[] { 1, 1, 1, 1, 1, 1 }, Counts(motion, "gap_loop"));
        float[] loopTx = motion.Anim.Animations.Single(a => a.Name == "loop").Frames.Select(f => f.Elements[0].Tx).ToArray();
        Assert.Equal(4, loopTx.Length);
        float[] wantLoop = [0, 5, 10, 5];
        for (int i = 0; i < 4; i++)
            Assert.InRange(loopTx[i], wantLoop[i] - 1e-3f, wantLoop[i] + 1e-3f);
        float[] holdTx = motion.Anim.Animations.Single(a => a.Name == "hold").Frames.Select(f => f.Elements[0].Tx).ToArray();
        float[] wantHold = [0, 5, 10, 10];
        for (int i = 0; i < 4; i++)
            Assert.InRange(holdTx[i], wantHold[i] - 1e-3f, wantHold[i] + 1e-3f);
        var arcMid = motion.Anim.Animations.Single(a => a.Name == "arc").Frames[2].Elements.Single();
        Assert.InRange(arcMid.A, 1 - 1e-3f, 1 + 1e-3f);
        Assert.InRange(arcMid.B, -1e-3f, 1e-3f);

        // alpha 0.49 is dropped, 0.5 is kept
        var alpha = Compile(AlphaProject(), ImagesFor(AlphaProject()), composeOnly: true);
        foreach (var frame in alpha.Anim.Animations.Single().Frames)
            Assert.Equal(KleiHash.Of("hi"), Assert.Single(frame.Elements).LayerHash);

        // layer-name cut
        var cuts = Compile(LayerCutProject(), ImagesFor(LayerCutProject()), composeOnly: true);
        var layers = cuts.Anim.Animations.Single().Frames[0].Elements.Select(e => e.LayerHash).ToHashSet();
        Assert.Equal(new[] { "leg", "ha", "0arm", "torso" }.Select(KleiHash.Of).ToHashSet(), layers);

        // _upside versus _side, no suffix, _down
        var facing = Compile(FacingProject(), ImagesFor(FacingProject()), composeOnly: true);
        var walk = facing.Anim.Animations.Single(a => a.Name == "walk");
        Assert.Equal(AnimFacing.UpLeft | AnimFacing.UpRight, walk.Facing);
        Assert.Equal((AnimFacing)255, facing.Anim.Animations.Single(a => a.Name == "plain").Facing);
        Assert.Equal(AnimFacing.Down, facing.Anim.Animations.Single(a => a.Name == "run").Facing);

        // z order: the higher z_index is front-most, element 0
        var z = Compile(ZOrderProject(), ImagesFor(ZOrderProject()), composeOnly: true);
        var order = z.Anim.Animations.Single().Frames[0].Elements.Select(e => e.LayerHash).ToArray();
        Assert.Equal(new[] { KleiHash.Of("front"), KleiHash.Of("back") }, order);

        // BUILD durations 10, BUILD_PLAYER durations 1
        foreach (var (name, duration) in new[] { ("BUILD", 10u), ("BUILD_PLAYER", 1u) })
        {
            var p = BuildNamed(name);
            var built = Compile(p, ImagesFor(p), composeOnly: true);
            var durations = built.Build.Symbols.SelectMany(s => s.Frames).Select(f => f.Duration).ToArray();
            Assert.NotEmpty(durations);
            Assert.All(durations, d => Assert.Equal(duration, d));
        }

        // scml.exe agreement for the same cases
        ScmlOracle.RequireCompiler();
        string temp = DstCorpus.TempDir("scml-accept-a3");
        var failures = new List<string>();
        try
        {
            string compiler = ScmlOracle.CopyCompiler(temp);
            var cases = new (string Name, ScmlProject Project)[]
            {
                ("motion", MotionProject()),
                ("alpha", AlphaProject()),
                ("cuts", LayerCutProject()),
                ("facing", FacingProject()),
                ("zorder", ZOrderProject()),
                ("build", BuildNamed("BUILD")),
                ("buildplayer", BuildNamed("BUILD_PLAYER")),
            };
            foreach (var (name, project) in cases)
            {
                string scml = ScmlParity.WriteProject(Path.Combine(temp, "in-" + name), project);
                string modDir = Directory.CreateDirectory(Path.Combine(temp, "out-" + name)).FullName;
                var run = ScmlOracle.Compile(compiler, scml, modDir, force: true, ignoreSelfDate: false);
                if (run.ExitCode != 0 || run.ZipPath is null)
                {
                    failures.Add($"{name}: scml.exe refused: {run.Output}");
                    continue;
                }
                var ours = ScmlParity.CompileFile(scml, out var read);
                var klei = ScmlParity.ReadZip(run.ZipPath);
                failures.AddRange(AnimDiffs(ours.Anim, klei.Anim, UnnamedAnimations(read)).Take(5).Select(x => $"{name}: {x}"));
                failures.AddRange(ScmlParity.CompareBuild(ours.Build, klei.Build).Take(5).Select(x => $"{name}: {x}"));
            }
        }
        finally
        {
            TryDelete(temp);
        }
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    // ---- A4 -------------------------------------------------------------------------------------------------------

    private static byte[]? Entry(System.IO.Compression.ZipArchive zip, string name) =>
        zip.GetEntry(name) is { } e ? DstCorpus.ReadAll(e) : null;

    private static IEnumerable<(string Label, byte[]? Anim, byte[]? Build)> VanillaZips(string install)
    {
        foreach (var (path, zip, _) in DstCorpus.Zips(Path.Combine(install, "data", "anim")))
            if (zip is not null)
                yield return (path, Entry(zip, "anim.bin"), Entry(zip, "build.bin"));
        string bundle = Path.Combine(install, "data", "databundles", "anim_dynamic.zip");
        if (!File.Exists(bundle))
            yield break;
        using var outer = System.IO.Compression.ZipFile.OpenRead(bundle);
        foreach (var entry in outer.Entries.Where(e => e.FullName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)))
        {
            using var inner = new System.IO.Compression.ZipArchive(
                new MemoryStream(DstCorpus.ReadAll(entry)),
                System.IO.Compression.ZipArchiveMode.Read
            );
            yield return (bundle + "!" + entry.FullName, Entry(inner, "anim.bin"), Entry(inner, "build.bin"));
        }
    }

    [Fact]
    public void a4_every_vanilla_anim_exports_to_scml_and_restores_with_compose_only_import()
    {
        string install = DstCorpus.RequireInstall();
        var snapshot = DstCorpus.Snapshot(Path.Combine(install, "data"));
        var builds = new Dictionary<string, BuildFile>(StringComparer.Ordinal);
        foreach (var (_, _, buildBytes) in VanillaZips(install))
        {
            if (buildBytes is null)
                continue;
            try
            {
                var b = BuildBinary.Read(buildBytes);
                b.Vertices.Clear();
                builds.TryAdd(b.Name, b);
            }
            catch (DstFormatException) { }
        }

        var failures = new List<string>();
        int zips = 0,
            animations = 0,
            elements = 0,
            skippedNoBuild = 0;
        var blank = new Dictionary<(int, int), byte[]>();
        foreach (var (label, animBytes, buildBytes) in VanillaZips(install))
        {
            if (animBytes is null)
                continue;
            AnimFile anim;
            BuildFile? build = null;
            try
            {
                anim = AnimBinary.Read(animBytes);
                if (buildBytes is not null)
                {
                    build = BuildBinary.Read(buildBytes);
                    build.Vertices.Clear();
                }
                else if (anim.Animations.Count > 0 && anim.Names.TryGetName(anim.Animations[0].BankHash, out string? bank))
                    builds.TryGetValue(bank, out build);
            }
            catch (DstFormatException)
            {
                continue;
            }
            var variants = anim.Animations.Where(a => a.Frames.Count > 0).ToList();
            if (build is null)
            {
                skippedNoBuild++;
                continue;
            }
            if (variants.Count == 0 || variants.Any(v => !float.IsFinite(v.FrameRate) || v.FrameRate <= 0))
                continue;
            string? NameOf(uint h) =>
                build.Names.TryGetName(h, out string? n) ? n
                : anim.Names.TryGetName(h, out string? m) ? m
                : null;
            var scene = new Darkraise.Games.DontStarve.Anim.Export.AnimExportScene(
                MapSource.Of(build, new PageSet([]), "corpus"),
                new HashSet<uint>(),
                new HashSet<uint>(),
                null,
                NameOf
            );
            var plan = ScmlExport.Plan(scene, build, variants, anim, "x");
            using var scml = new MemoryStream();
            ScmlWriter.Write(scml, plan.Project);
            scml.Position = 0;
            var project = ScmlReader.Read(scml, "x.scml");
            using var json = new MemoryStream();
            plan.Record.Write(json);
            json.Position = 0;
            var record = ScmlRecord.TryRead(json, out _);
            if (record is null)
            {
                failures.Add($"{label}: record unreadable");
                continue;
            }
            var ordered = variants.GroupBy(v => v.BankHash).SelectMany(g => g).ToList();
            var exported = project.Entities.SelectMany(e => e.Animations).ToList();
            if (exported.Count != ordered.Count)
            {
                failures.Add($"{label}: {exported.Count} exported animations for {ordered.Count} variants");
                continue;
            }
            var expected = ordered.Where((_, i) => exported[i].Timelines.Count > 0).ToList();
            if (expected.Count == 0)
                continue;
            var sizes = new Dictionary<string, (int, int)>(StringComparer.Ordinal);
            foreach (var file in project.Folders.SelectMany(f => f.Files))
                sizes.TryAdd(file.Name, (Math.Max(1, file.Width), Math.Max(1, file.Height)));
            ScmlImportResult result;
            try
            {
                result = ScmlImport.Compile(
                    project,
                    "x.scml",
                    path =>
                    {
                        if (!sizes.TryGetValue(path, out var s))
                            return null;
                        if (!blank.TryGetValue(s, out var png))
                            blank[s] = png = SolidPng(s.Item1, s.Item2, 0, 0, 0, 0);
                        return png;
                    },
                    record,
                    new ScmlImportOptions(ComposeOnly: true),
                    CancellationToken.None
                );
            }
            catch (ScmlFormatException ex)
            {
                failures.Add($"{label}: compile refused: {ex.Message}");
                continue;
            }
            zips++;
            if (
                result.Restore is null
                || result.Restore.Restored != result.Restore.Total
                || result.Anim.Animations.Count != expected.Count
            )
            {
                failures.Add($"{label}: restored {result.Restore?.Restored}/{result.Restore?.Total}");
                continue;
            }
            for (int i = 0; i < expected.Count && failures.Count < 200; i++)
            {
                Animation v = expected[i],
                    a = result.Anim.Animations[i];
                animations++;
                if (
                    a.Name != v.Name
                    || a.Facing != v.Facing
                    || a.BankHash != v.BankHash
                    || a.FrameRate != v.FrameRate
                    || a.Frames.Count != v.Frames.Count
                )
                {
                    failures.Add($"{label} '{v.Name}': header differs");
                    continue;
                }
                for (int f = 0; f < v.Frames.Count; f++)
                {
                    var want = Wanted(v.Frames[f], scene, out _, out _, out _);
                    var got = a.Frames[f];
                    var original = v.Frames[f];
                    if (
                        !got.Events.SequenceEqual(original.Events)
                        || Math.Abs(got.X - original.X) > 1e-4f
                        || Math.Abs(got.Y - original.Y) > 1e-4f
                        || Math.Abs(got.Width - original.Width) > 1e-4f
                        || Math.Abs(got.Height - original.Height) > 1e-4f
                        || got.Elements.Count != want.Count
                    )
                    {
                        failures.Add($"{label} '{v.Name}' frame {f}: events, bounds or element count differ");
                        continue;
                    }
                    elements += want.Count;
                    for (int e = 0; e < want.Count; e++)
                    {
                        var w = want[e];
                        var g = got.Elements[e];
                        if (
                            g.SymbolHash != w.Symbol
                            || g.SymbolFrame != w.Frame
                            || g.LayerHash != w.Layer
                            || Math.Abs(g.A - w.A) > 1.1e-4f
                            || Math.Abs(g.B - w.B) > 1.1e-4f
                            || Math.Abs(g.C - w.C) > 1.1e-4f
                            || Math.Abs(g.D - w.D) > 1.1e-4f
                            || Math.Abs(g.Tx - w.Tx) > 1e-3f
                            || Math.Abs(g.Ty - w.Ty) > 1e-3f
                        )
                        {
                            failures.Add($"{label} '{v.Name}' frame {f} element {e}: differs");
                            break;
                        }
                    }
                }
            }
            var source = build
                .Symbols.GroupBy(s => s.NameHash)
                .ToDictionary(
                    g => g.Key,
                    g =>
                        g.SelectMany(s => s.Frames)
                            .Select(fr => (fr.FrameNumber, fr.Duration))
                            .OrderBy(x => x.FrameNumber)
                            .ToArray()
                );
            var built = result
                .Build.Symbols.GroupBy(s => s.NameHash)
                .ToDictionary(
                    g => g.Key,
                    g =>
                        g.SelectMany(s => s.Frames)
                            .Select(fr => (fr.FrameNumber, fr.Duration))
                            .OrderBy(x => x.FrameNumber)
                            .ToArray()
                );
            foreach (var (hash, frames) in source.Where(s => NameOf(s.Key) is not null))
            {
                var numbers = frames.Select(fr => fr.FrameNumber).ToHashSet();
                uint[] gaps =
                    frames.Length == 0
                        ? []
                        : Enumerable
                            .Range(0, (int)frames.Max(fr => fr.FrameNumber) + 1)
                            .Select(n => (uint)n)
                            .Where(n => !numbers.Contains(n))
                            .ToArray();
                if (
                    !built.TryGetValue(hash, out var have)
                    || !have.Where(fr => numbers.Contains(fr.FrameNumber)).SequenceEqual(frames)
                    || !have.Where(fr => !numbers.Contains(fr.FrameNumber)).Select(fr => fr.FrameNumber).SequenceEqual(gaps)
                )
                    failures.Add($"{label}: build symbol {NameOf(hash)} frames differ");
            }
        }
        output.WriteLine(
            $"zips {zips}, animations {animations}, elements {elements}, no build {skippedNoBuild}, failures {failures.Count}"
        );
        Assert.True(zips > 0, "no zip exported");
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures.Take(20)));
        snapshot.AssertUnchanged();
    }

    // ---- A5 / A6 / A8 fixtures --------------------------------------------------------------------------------------

    private static Animation Retimed(Animation v, float rate)
    {
        var r = new Animation
        {
            Name = v.Name,
            Facing = v.Facing,
            BankHash = v.BankHash,
            FrameRate = rate,
        };
        r.Frames.AddRange(v.Frames);
        return r;
    }

    private static Animation[] ExportFixtures(float rate) =>
        [
            Variant(
                "shear",
                AnimFacing.Down,
                rate,
                Frame(Matrix("head", "front", 0, new AnimDecomposition(15, 1.2f, 0.8f, 20), 4, -6)),
                Frame(Matrix("head", "front", 0, new AnimDecomposition(15, 1.2f, 0.8f, 20), 8, -6)),
                Frame(Matrix("head", "front", 0, new AnimDecomposition(15, 1.2f, 0.8f, 20), 9, -6))
            ),
            Variant(
                "mirror",
                AnimFacing.Up,
                rate,
                Frame(Matrix("arm", "front", 0, new AnimDecomposition(0, 1, -1, 0), 3, 5)),
                Frame(Matrix("arm", "front", 0, new AnimDecomposition(20, 1, -1, 0), 3, 9))
            ),
            Variant(
                "switch",
                AnimFacing.Left | AnimFacing.Right,
                rate,
                Frame(El("arm", "front", 0, 10, 10)),
                Frame(El("arm", "front", 1, 12, 10)),
                Frame(El("arm", "front", 0, 14, 10))
            ),
            Variant(
                "gap",
                (AnimFacing)255,
                rate,
                Frame(El("arm", "front", 0, 1, 1), El("head", "back", 0)),
                Frame(El("arm", "front", 0, 2, 1), El("head", "back", 0)),
                Frame(El("head", "back", 0)),
                Frame(El("arm", "front", 0, 4, 1), El("head", "back", 0))
            ),
            Variant(
                "lastdraw",
                (AnimFacing)255,
                rate,
                Frame(El("head", "back", 0)),
                Frame(El("head", "back", 0)),
                Frame(El("head", "back", 0)),
                Frame(El("arm", "front", 0, 7, 7), El("head", "back", 0))
            ),
            Variant("one", (AnimFacing)255, rate, Frame(El("arm", "front", 0, 5, 5))),
            Variant(
                "noncontig",
                (AnimFacing)255,
                rate,
                Frame(El("slab", "front", 0)),
                Frame(El("slab", "front", 5)),
                Frame(El("slab", "front", 1))
            ),
        ];

    private static List<string> FrameDiffs(string where, List<ScmlWant> wanted, AnimFrame actual)
    {
        var d = new List<string>();
        if (wanted.Count != actual.Elements.Count)
        {
            d.Add($"{where}: {actual.Elements.Count} elements, expected {wanted.Count}");
            return d;
        }
        for (int i = 0; i < wanted.Count; i++)
        {
            var w = wanted[i];
            var e = actual.Elements[i];
            if (w.Symbol != e.SymbolHash || w.Frame != e.SymbolFrame)
                d.Add($"{where} element {i}: symbol/frame differs");
            else if (w.LayerName is { } name && name.IndexOfAny(['0', '1']) < 0 && w.Layer != e.LayerHash)
                d.Add($"{where} element {i}: layer differs ('{name}')");
            else if (
                Math.Abs(w.A - e.A) > 1e-4f
                || Math.Abs(w.B - e.B) > 1e-4f
                || Math.Abs(w.C - e.C) > 1e-4f
                || Math.Abs(w.D - e.D) > 1e-4f
                || Math.Abs(w.Tx - e.Tx) > 1e-3f
                || Math.Abs(w.Ty - e.Ty) > 1e-3f
            )
                d.Add(
                    $"{where} element {i}: matrix ({e.A},{e.B},{e.C},{e.D},{e.Tx},{e.Ty}) expected ({w.A},{w.B},{w.C},{w.D},{w.Tx},{w.Ty})"
                );
        }
        return d;
    }

    private static string DumpAndCompile(
        ScmlExportPlan plan,
        string temp,
        string compiler,
        string label,
        out string? zip,
        out string output
    )
    {
        var sink = new MemoryExportSink();
        ScmlExport.Write(plan, sink, CancellationToken.None);
        string dir = Path.Combine(temp, "in-" + label);
        foreach (var (path, bytes) in sink.Files)
        {
            string full = Path.Combine(dir, path.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllBytes(full, bytes);
        }
        string modDir = Directory.CreateDirectory(Path.Combine(temp, "out-" + label)).FullName;
        var run = ScmlOracle.Compile(compiler, Path.Combine(dir, "sample.scml"), modDir, force: true, ignoreSelfDate: false);
        zip = run.ExitCode == 0 ? run.ZipPath : null;
        output = run.Output;
        return dir;
    }

    // ---- A5 -------------------------------------------------------------------------------------------------------

    [Fact]
    public void a5_scml_exe_compiles_our_export_back_to_the_shear_free_originals()
    {
        ScmlOracle.RequireCompiler();
        string temp = DstCorpus.TempDir("scml-accept-a5");
        var diffs = new List<string>();
        try
        {
            string compiler = ScmlOracle.CopyCompiler(temp);
            var kit = new ScmlExportKit();
            var scene = kit.Scene();
            foreach (float rate in new[] { 40f, 30f })
            {
                var variants = ExportFixtures(rate);
                var plan = kit.Plan(variants, "sample");
                DumpAndCompile(plan, temp, compiler, "r" + rate, out string? zip, out string log);
                if (zip is null)
                {
                    diffs.Add($"{rate} fps: scml.exe refused: {log}");
                    continue;
                }
                var klei = ScmlParity.ReadZip(zip);
                var ordered = variants.GroupBy(v => v.BankHash).SelectMany(g => g).ToList();
                if (klei.Anim.Animations.Count != ordered.Count)
                {
                    diffs.Add($"{rate} fps: {klei.Anim.Animations.Count} animations, expected {ordered.Count}");
                    continue;
                }
                for (int a = 0; a < ordered.Count; a++)
                {
                    var v = ordered[a];
                    var k = klei.Anim.Animations[a];
                    var wanted = v.Frames.Select(f => Wanted(f, scene, out _, out _, out _)).ToList();
                    if (rate == 40f)
                    {
                        if (k.Frames.Count != v.Frames.Count)
                        {
                            diffs.Add($"40 fps '{v.Name}': {k.Frames.Count} frames, expected {v.Frames.Count}");
                            continue;
                        }
                        for (int f = 0; f < v.Frames.Count; f++)
                            diffs.AddRange(FrameDiffs($"40 fps '{v.Name}' frame {f}", wanted[f], k.Frames[f]));
                    }
                    else
                    {
                        diffs.AddRange(FrameDiffs($"30 fps '{v.Name}' last frame", wanted[^1], k.Frames[^1]));
                    }
                }
            }
        }
        finally
        {
            TryDelete(temp);
        }
        Assert.True(diffs.Count == 0, string.Join(Environment.NewLine, diffs.Take(20)));
    }

    // ---- A6 -------------------------------------------------------------------------------------------------------

    [Fact]
    public void a6_loss_counts_equal_counts_computed_from_the_snapshot_and_padded_exports_have_no_bounds_losses()
    {
        var kit = new ScmlExportKit();
        var scene = kit.Scene();
        var variants = new[]
        {
            Variant(
                "loss",
                (AnimFacing)255,
                40,
                Frame(
                    Matrix("head", "front", 0, new AnimDecomposition(15, 1.2f, 0.8f, 20), 4, -6),
                    El("head", "back", 0, a: 0, b: 0, c: 0, d: 0),
                    El("mystery", "back", 0)
                ),
                Frame(Matrix("head", "front", 0, new AnimDecomposition(15, 1.2f, 0.8f, 20), 5, -6), El("arm", "limb1", 0, 1, 1))
            ),
        };
        int sheared = 0,
            uncovered = 0,
            degenerate = 0;
        foreach (var frame in variants[0].Frames)
        {
            _ = Wanted(frame, scene, out int u, out int d, out int s);
            (uncovered, degenerate, sheared) = (uncovered + u, degenerate + d, sheared + s);
        }
        Assert.Equal((2, 1, 1), (sheared, degenerate, uncovered));
        var losses = kit.Plan(variants).Losses;
        Assert.Equal(sheared, losses.Sheared);
        Assert.Equal(uncovered, losses.Uncovered);
        Assert.Equal(degenerate, losses.Degenerate);
        Assert.Equal(1, losses.LayerNamesWithDigits > 0 ? 1 : 0);
        Assert.Equal(0, losses.BoundsElements);
        Assert.Contains(losses.Lines(), l => l.Contains("shear", StringComparison.OrdinalIgnoreCase));
    }

    // ---- A7 -------------------------------------------------------------------------------------------------------

    private const string Header =
        "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<spriter_data scml_version=\"1.0\" generator=\"BrashMonkey Spriter\" generator_version=\"b5\">\n";

    [Fact]
    public void a7_hostile_input_is_refused_by_name_and_nothing_is_written()
    {
        string temp = DstCorpus.TempDir("scml-accept-a7");
        try
        {
            // a missing image
            var project = OneAnimation();
            Assert.Equal(
                "Missing image 'a/a-0.png' referenced by herta.scml.",
                Refusal(() => Compile(project, new Dictionary<string, byte[]>()))
            );

            // an image path escaping the SCML folder
            Assert.NotNull(ScmlImport.ImagePathRefusal("herta.scml", "../outside.png"));
            Assert.NotNull(ScmlImport.ImagePathRefusal("herta.scml", "/rooted.png"));
            Assert.NotNull(ScmlImport.ImagePathRefusal("herta.scml", "C:/rooted.png"));
            Assert.Null(ScmlImport.ImagePathRefusal("herta.scml", "face/face-3.png"));
            var escaping = Project(
                [Folder(0, "a", SFile(0, "../evil.png", 4, 4))],
                Entity(0, "ent", Clip(0, "idle", 100, true, [MKey(0, 0, Ref(0, 0, 0))], Line(0, "l", TKey(0, 0, Obj(0, 0)))))
            );
            var reads = new List<string>();
            Assert.Throws<ScmlFormatException>(() =>
                ScmlImport.Compile(
                    escaping,
                    "herta.scml",
                    p =>
                    {
                        reads.Add(p);
                        return SolidPng(4, 4, 1, 1, 1);
                    },
                    null,
                    new ScmlImportOptions(),
                    CancellationToken.None
                )
            );
            Assert.DoesNotContain("../evil.png", reads);

            // a DTD / external entity
            string dtd =
                Header.Replace(
                    "?>\n",
                    "?>\n<!DOCTYPE spriter_data [<!ENTITY x SYSTEM \"file:///C:/Windows/win.ini\">]>\n",
                    StringComparison.Ordinal
                ) + "</spriter_data>";
            Assert.Throws<ScmlFormatException>(() =>
                ScmlReader.Read(new MemoryStream(Encoding.UTF8.GetBytes(dtd)), "herta.scml")
            );

            // an SCML over 64 MiB
            Assert.Throws<ScmlFormatException>(() => ScmlReader.Read(new SparseStream(64L * 1024 * 1024 + 1), "herta.scml"));

            // a malformed key, with its line and column
            string bad =
                Header
                + "<folder id=\"0\" name=\"a\"><file id=\"0\" name=\"a/a-0.png\" width=\"4\" height=\"4\" pivot_x=\"0.5\" pivot_y=\"0.5\"/></folder>\n"
                + "<entity id=\"0\" name=\"ent\"><animation id=\"0\" name=\"idle\" length=\"100\">\n"
                + "<mainline><key id=\"0\"><object_ref id=\"0\" timeline=\"0\" key=\"0\" z_index=\"0\"/></key></mainline>\n"
                + "<timeline id=\"0\" name=\"l\"><key id=\"0\" time=\"abc\"><object folder=\"0\" file=\"0\"/></key></timeline>\n"
                + "</animation></entity></spriter_data>";
            var ex = Assert.Throws<ScmlFormatException>(() =>
                ScmlReader.Read(new MemoryStream(Encoding.UTF8.GetBytes(bad)), "herta.scml")
            );
            Assert.Matches(@"^herta\.scml line 6, column \d+: ", ex.Message);

            // a project over the frame cap and over the element cap
            ScmlProject Long(int timelines, int length) =>
                Project(
                    [Folder(0, "a", SFile(0, "a/a-0.png", 4, 4))],
                    Entity(
                        0,
                        "ent",
                        Clip(
                            0,
                            "idle",
                            length,
                            true,
                            [MKey(0, 0, Enumerable.Range(0, timelines).Select(t => Ref(t, t, 0, t)).ToArray())],
                            Enumerable.Range(0, timelines).Select(t => Line(t, "l" + t, TKey(0, 0, Obj(0, 0)))).ToArray()
                        )
                    )
                );
            var tooManyFrames = Assert.Throws<ScmlFormatException>(() =>
                Compile(Long(1, 2_500_100), ImagesFor(Long(1, 2_500_100)))
            );
            Assert.Contains("herta.scml", tooManyFrames.Message, StringComparison.Ordinal);
            var tooManyElements = Assert.Throws<ScmlFormatException>(() =>
                Compile(Long(41, 2_499_975), ImagesFor(Long(41, 2_499_975)))
            );
            Assert.Contains("herta.scml", tooManyElements.Message, StringComparison.Ordinal);

            Assert.Empty(Directory.GetFileSystemEntries(temp));
        }
        finally
        {
            TryDelete(temp);
        }
    }

    // ---- A8 -------------------------------------------------------------------------------------------------------

    [Fact]
    public void a8_an_edited_animation_compiles_by_klei_rules_while_the_others_restore()
    {
        var kit = new ScmlExportKit();
        var variants = new[]
        {
            Variant(
                "alpha",
                (AnimFacing)255,
                30,
                Frame(El("arm", "front", 0, 1, 1)),
                Frame(El("arm", "front", 0, 2, 1)),
                Frame(El("arm", "front", 0, 3, 1))
            ),
            Variant(
                "beta",
                (AnimFacing)255,
                30,
                Frame(El("head", "back", 0, 5, 5)),
                Frame(El("head", "back", 0, 6, 5)),
                Frame(El("head", "back", 0, 7, 5))
            ),
        };
        var plan = kit.Plan(variants, "sample");
        var animations = plan.Project.Entities[0].Animations;
        var edited = animations[0];
        var timeline = edited.Timelines[0];
        var last = timeline.Keys[^1];
        var extra = new ScmlTimelineKey(
            last.Id + 1,
            last.Time + 40,
            last.Spin,
            last.Object! with
            {
                X = last.Object!.X + 9,
            },
            null
        );
        var changedTimeline = timeline with { Keys = [.. timeline.Keys, extra] };
        var changed = edited with { Timelines = [changedTimeline, .. edited.Timelines.Skip(1)] };
        var project = plan.Project with
        {
            Entities = [plan.Project.Entities[0] with { Animations = [changed, .. animations.Skip(1)] }],
        };

        var result = Compile(project, ImagesFor(project), "sample.scml", composeOnly: true, restore: plan.Record);
        Assert.Equal(new ScmlRestoreSummary(1, 2), result.Restore);
        Assert.Equal(
            "1 of 2 animations restored; 1 changed in Spriter since the export and compile like Klei's compiler.",
            result.Restore!.Text
        );
        Assert.Equal(40f, result.Anim.Animations.Single(a => a.Name == "alpha").FrameRate);
        Assert.Equal(30f, result.Anim.Animations.Single(a => a.Name == "beta").FrameRate);

        using var garbage = new MemoryStream("this is not json"u8.ToArray());
        Assert.Null(ScmlRecord.TryRead(garbage, out string? warning));
        Assert.Contains("could not be read", warning, StringComparison.Ordinal);
        Assert.Contains("Restore mode is unavailable.", warning, StringComparison.Ordinal);
    }

    // ---- A12 (framework surface: reader, import and export are read-only) -----------------------------------------

    private static Dictionary<string, (string Hash, long Ticks)> Snap(string dir) =>
        Directory
            .EnumerateFiles(dir, "*", SearchOption.AllDirectories)
            .ToDictionary(
                f => f,
                f => (Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f))), File.GetLastWriteTimeUtc(f).Ticks)
            );

    [Fact]
    public void a12_reading_and_compiling_a_project_leaves_its_files_byte_identical()
    {
        string temp = DstCorpus.TempDir("scml-accept-a12");
        try
        {
            string copy = ScmlParity.CopiedScml(ScmlCorpus.CopyProject(ScmlCorpus.Projects()[0], temp), ScmlCorpus.Projects()[0]);
            string dir = Path.GetDirectoryName(copy)!;
            var before = Snap(dir);
            Thread.Sleep(1100);
            try
            {
                _ = ScmlParity.CompileFile(copy, out _);
            }
            catch (ScmlFormatException) { }
            Assert.Equal(before, Snap(dir));
        }
        finally
        {
            TryDelete(temp);
        }
    }

    // ---- A16 ------------------------------------------------------------------------------------------------------

    private static string? FindUp(string marker)
    {
        for (string? dir = AppContext.BaseDirectory; dir is not null; dir = Path.GetDirectoryName(dir))
            if (Directory.Exists(Path.Combine(dir, marker)))
                return dir;
        return null;
    }

    [Fact]
    public void a16_no_scml_path_starts_a_process()
    {
        string frameworkRoot =
            FindUp("src/Darkraise/Games/DontStarve/Anim/Scml") ?? throw new InvalidOperationException("framework root not found");
        var files = Directory
            .EnumerateFiles(
                Path.Combine(frameworkRoot, "src/Darkraise/Games/DontStarve/Anim/Scml"),
                "*.cs",
                SearchOption.AllDirectories
            )
            .ToList();
        static bool StartsAProcess(string file)
        {
            string text = File.ReadAllText(file);
            // The needles are split so this file does not trip KraneOracleTests' own text scan.
            return text.Contains("Process" + ".Start", StringComparison.Ordinal)
                || text.Contains("Process" + "StartInfo", StringComparison.Ordinal);
        }
        Assert.True(files.Count >= 13, $"framework scan reached only {files.Count} files");
        Assert.DoesNotContain(files, StartsAProcess);

        string? modder = Environment.GetEnvironmentVariable("DARKRAISE_MODDER_ROOT");
        if (string.IsNullOrEmpty(modder))
            modder = Path.GetFullPath(Path.Combine(frameworkRoot, "..", "darkraise-modder"));
        string modderSrc = Path.Combine(modder, "src", "DarkraiseModder");
        if (!Directory.Exists(modderSrc))
            DstCorpus.SkipOrFail($"modder source not found at {modderSrc}; set DARKRAISE_MODDER_ROOT");
        files.AddRange(
            Directory
                .EnumerateFiles(modderSrc, "*.cs", SearchOption.AllDirectories)
                .Where(f =>
                {
                    string n = Path.GetFileName(f);
                    return n.Contains("Scml", StringComparison.Ordinal) || n.StartsWith("AnimExport", StringComparison.Ordinal);
                })
        );
        Assert.True(files.Count > 15, $"scan reached only {files.Count} files");
        Assert.DoesNotContain(files, StartsAProcess);
    }
}
