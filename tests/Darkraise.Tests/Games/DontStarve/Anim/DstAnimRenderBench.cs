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
    private sealed class ZipPages(ZipArchive zip, BuildFile build) : IAtlasPages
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

    private sealed class OneBuild(BuildFile build, IAtlasPages pages) : IAnimSymbolSource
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
        var sample = new List<(Animation Anim, int Frame, IAnimSymbolSource Src)>();
        var open = new List<ZipArchive>();
        var animZips = Directory.EnumerateFiles(animDir, "*.zip").OrderBy(p => p, StringComparer.Ordinal).ToList();
        int uncovered = 0;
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
            uncovered += AnimCompositor
                .Compose(
                    new AnimRenderInput
                    {
                        Animation = a,
                        Frame = frame,
                        Symbols = src,
                    },
                    default
                )
                .Misses.Count(m => m.Kind == AnimMissKind.FrameUncovered);
            sample.Add((a, frame, src));
        }

        var report = new StringBuilder();
        report.AppendLine(
            CultureInfo.InvariantCulture,
            $"frames={sample.Count} uncovered-elements={uncovered} cores={Environment.ProcessorCount}"
        );
        foreach (float scale in new[] { 1f, 1.5f, 2f, 3f, 4f })
        foreach (int bands in new[] { 1, Environment.ProcessorCount })
        {
            var times = new List<double>();
            long bytes = 0;
            foreach (var (a, f, src) in sample)
            {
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
                times.Add(sw.Elapsed.TotalMilliseconds);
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
