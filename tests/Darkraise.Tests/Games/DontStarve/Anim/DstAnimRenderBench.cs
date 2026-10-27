namespace Darkraise.Tests.Games.DontStarve.Anim;

using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using Darkraise.Games.DontStarve.Anim;
using Darkraise.Games.DontStarve.Anim.Render;
using Darkraise.Games.DontStarve.Formats;

public sealed class DstAnimRenderBench
{
    internal sealed class ZipPages(ZipArchive zip, BuildFile build) : IAtlasPages
    {
        private readonly Dictionary<int, KtexLevel?> cache = [];

        public KtexLevel? Page(int index)
        {
            if (cache.TryGetValue(index, out var hit))
                return hit;
            KtexLevel? level = null;
            if (index < build.AtlasNames.Count && zip.GetEntry(build.AtlasNames[index]) is { } entry)
            {
                var file = KtexFile.Parse(DstCorpus.ReadAll(entry));
                var m = file.Mips[0];
                level = new KtexLevel(m.Width, m.Height, file.Decode(0, KtexAlpha.Premultiplied));
            }
            return cache[index] = level;
        }
    }

    internal sealed class OneBuild(BuildFile build, IAtlasPages pages) : IAnimSymbolSource
    {
        private readonly Dictionary<uint, BuildSymbol> map = build
            .Symbols.GroupBy(s => s.NameHash)
            .ToDictionary(g => g.Key, g => g.First());

        public ResolvedSymbol? Resolve(uint hash) =>
            map.TryGetValue(hash, out var s) ? new ResolvedSymbol(build, s, pages, build.Name) : null;
    }

    [Fact]
    public void DstAnimRender_bench_logs_compose_times_per_scale()
    {
        string install = DstCorpus.RequireInstall();
        string animDir = Path.Combine(install, "data", "anim");
        var snapshot = DstCorpus.Snapshot(animDir);
        var builds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in Directory.EnumerateFiles(animDir, "*.zip"))
            builds[Path.GetFileNameWithoutExtension(path)] = path;

        var rng = new Random(20261027);
        var sample = new List<(Animation Anim, int Frame, IAnimSymbolSource Src, string Zip)>();
        var open = new List<ZipArchive>();
        var animZips = Directory.EnumerateFiles(animDir, "*.zip").OrderBy(p => p, StringComparer.Ordinal).ToList();
        int uncovered = 0;
        var uncoveredDetail = new List<string>();
        while (sample.Count < 200 && animZips.Count > 0)
        {
            string path = animZips[rng.Next(animZips.Count)];
            var zip = ZipFile.OpenRead(path);
            open.Add(zip);
            if (zip.GetEntry("anim.bin") is not { } animEntry)
                continue;
            var anim = AnimBinary.Read(DstCorpus.ReadAll(animEntry));
            if (anim.Animations.Count == 0)
                continue;
            var a = anim.Animations[rng.Next(anim.Animations.Count)];
            if (a.Frames.Count == 0)
                continue;
            ZipArchive? buildZip = zip.GetEntry("build.bin") is not null ? zip : null;
            if (buildZip is null && anim.Names.TryGetName(a.BankHash, out var bank) && builds.TryGetValue(bank, out var bp))
            {
                buildZip = ZipFile.OpenRead(bp);
                open.Add(buildZip);
            }
            if (buildZip?.GetEntry("build.bin") is not { } be)
                continue;
            var build = BuildBinary.Read(DstCorpus.ReadAll(be));
            var src = new OneBuild(build, new ZipPages(buildZip, build));
            int frame = rng.Next(a.Frames.Count);
            var probe = AnimCompositor.Compose(
                new AnimRenderInput
                {
                    Animation = a,
                    Frame = frame,
                    Symbols = src,
                },
                default
            );
            foreach (var m in probe.Misses.Where(m => m.Kind == AnimMissKind.FrameUncovered))
            {
                uncovered++;
                if (uncoveredDetail.Count >= 10)
                    continue;
                var el = a.Frames[frame].Elements[m.Element];
                string symName = anim.Names.TryGetName(m.SymbolHash, out var sn) ? sn : $"#{m.SymbolHash}";
                string symFrames = string.Join(
                    ",",
                    src.Resolve(m.SymbolHash)?.Symbol.Frames.Select(f => $"{f.FrameNumber}+{f.Duration}") ?? []
                );
                uncoveredDetail.Add(
                    $"uncovered zip={Path.GetFileName(path)} anim={a.Name} frame={frame} symbol={symName} elementFrame={el.SymbolFrame} symbolFrames={symFrames}"
                );
            }
            sample.Add((a, frame, src, Path.GetFileName(path)));
        }

        var report = new StringBuilder();
        report.AppendLine(
            CultureInfo.InvariantCulture,
            $"frames={sample.Count} uncovered-elements={uncovered} cores={Environment.ProcessorCount}"
        );
        foreach (string line in uncoveredDetail)
            report.AppendLine(line);
        const long PopulationBytes = (48L << 20) / 7;
        var scale1Bytes = new long[sample.Count];
        foreach (float scale in new[] { 1f, 1.5f, 2f, 3f, 4f })
        foreach (int bands in new[] { 1, Environment.ProcessorCount })
        {
            var times = new List<double>();
            var perFrame = new List<(int I, long Bytes, int W, int H, double Ms)>();
            long bytes = 0;
            for (int i = 0; i < sample.Count; i++)
            {
                if (scale > 1f && scale1Bytes[i] > PopulationBytes)
                    continue;
                var (a, f, src, _) = sample[i];
                var input = new AnimRenderInput
                {
                    Animation = a,
                    Frame = f,
                    Symbols = src,
                    Scale = scale,
                    Bands = bands,
                };
                var sw = Stopwatch.StartNew();
                var r = AnimCompositor.Compose(input, default);
                double ms = sw.Elapsed.TotalMilliseconds;
                times.Add(ms);
                perFrame.Add((i, r.Bgra.LongLength, r.Width, r.Height, ms));
                if (scale == 1f && bands == 1)
                    scale1Bytes[i] = r.Bgra.LongLength;
                bytes = Math.Max(bytes, r.Bgra.LongLength);
                if (bands > 1)
                    Assert.Equal(
                        AnimCompositor
                            .Compose(
                                new AnimRenderInput
                                {
                                    Animation = a,
                                    Frame = f,
                                    Symbols = src,
                                    Scale = scale,
                                },
                                default
                            )
                            .Bgra,
                        r.Bgra
                    );
            }
            times.Sort();
            report.AppendLine(
                CultureInfo.InvariantCulture,
                $"scale={scale} bands={bands} median={times[times.Count / 2]:F2}ms p95={times[(int)(times.Count * 0.95)]:F2}ms maxBytes={bytes}"
            );
            var pop = perFrame.Where(p => scale1Bytes[p.I] <= PopulationBytes).Select(p => p.Ms).OrderBy(m => m).ToList();
            long popMax = perFrame.Where(p => scale1Bytes[p.I] <= PopulationBytes).Max(p => p.Bytes);
            report.AppendLine(
                CultureInfo.InvariantCulture,
                $"scale={scale} bands={bands} population={pop.Count} medianP={pop[pop.Count / 2]:F2}ms p95P={pop[(int)(pop.Count * 0.95)]:F2}ms maxBytesP={popMax}"
            );
            if (scale == 1f && bands == Environment.ProcessorCount)
                foreach (var p in perFrame.OrderByDescending(x => x.Ms))
                {
                    var (a, f, _, zipName) = sample[p.I];
                    report.AppendLine(
                        CultureInfo.InvariantCulture,
                        $"frame zip={zipName} anim={a.Name} facing={a.Facing} f={f} elements={a.Frames[f].Elements.Count} w={p.W} h={p.H} bytes={p.Bytes} ms={p.Ms:F2}"
                    );
                }
        }

        using (var wz = ZipFile.OpenRead(Path.Combine(animDir, "wilson.zip")))
        using (var pz = ZipFile.OpenRead(Path.Combine(animDir, "player_basic.zip")))
        {
            var wbuild = BuildBinary.Read(DstCorpus.ReadAll(wz.GetEntry("build.bin")!));
            var wsrc = new OneBuild(wbuild, new ZipPages(wz, wbuild));
            var panim = AnimBinary.Read(DstCorpus.ReadAll(pz.GetEntry("anim.bin")!));
            var anchorFrames = panim
                .Animations.Where(an => an.Name is "run_loop" or "idle_loop")
                .SelectMany(an => Enumerable.Range(0, an.Frames.Count).Select(fr => (an, fr)))
                .ToList();
            Assert.True(anchorFrames.Count > 0, "anchor animations not found");
            AnimRenderInput Anchor(Animation an, int fr) =>
                new()
                {
                    Animation = an,
                    Frame = fr,
                    Symbols = wsrc,
                    Scale = 1f,
                    Bands = Environment.ProcessorCount,
                };
            foreach (var (an, fr) in anchorFrames)
                AnimCompositor.Compose(Anchor(an, fr), default);
            var anchorTimes = new List<double>();
            long anchorBytes = 0;
            foreach (var (an, fr) in anchorFrames)
            {
                var sw = Stopwatch.StartNew();
                var r = AnimCompositor.Compose(Anchor(an, fr), default);
                anchorTimes.Add(sw.Elapsed.TotalMilliseconds);
                anchorBytes = Math.Max(anchorBytes, r.Bgra.LongLength);
            }
            anchorTimes.Sort();
            report.AppendLine(
                CultureInfo.InvariantCulture,
                $"anchor frames={anchorTimes.Count} median={anchorTimes[anchorTimes.Count / 2]:F2}ms p95={anchorTimes[(int)(anchorTimes.Count * 0.95)]:F2}ms maxBytes={anchorBytes}"
            );
        }
        foreach (var z in open)
            z.Dispose();
        DstCorpus.WriteReport("dst-anim-render-bench.txt", report.ToString());
        snapshot.AssertUnchanged();
        Assert.True(sample.Count >= 150, $"only {sample.Count} frames sampled");
    }

    [Fact]
    public void DstAnimRender_banded_equals_single_threaded_on_vanilla_frames()
    {
        string install = DstCorpus.RequireInstall();
        string wilson = Path.Combine(install, "data", "anim", "wilson.zip");
        string basic = Path.Combine(install, "data", "anim", "player_basic.zip");
        using var bz = ZipFile.OpenRead(wilson);
        using var az = ZipFile.OpenRead(basic);
        var build = BuildBinary.Read(DstCorpus.ReadAll(bz.GetEntry("build.bin")!));
        var src = new OneBuild(build, new ZipPages(bz, build));
        var anim = AnimBinary.Read(DstCorpus.ReadAll(az.GetEntry("anim.bin")!));
        foreach (var a in anim.Animations.Take(20))
        {
            var one = AnimCompositor.Compose(
                new AnimRenderInput
                {
                    Animation = a,
                    Symbols = src,
                    Scale = 2.5f,
                    WantPick = true,
                },
                default
            );
            var many = AnimCompositor.Compose(
                new AnimRenderInput
                {
                    Animation = a,
                    Symbols = src,
                    Scale = 2.5f,
                    WantPick = true,
                    Bands = 7,
                },
                default
            );
            Assert.Equal(one.Bgra, many.Bgra);
            Assert.Equal(one.Pick, many.Pick);
        }
    }
}
