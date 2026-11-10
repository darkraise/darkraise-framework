namespace Darkraise.Tests.Games.DontStarve.Anim;

using System.Globalization;
using System.IO.Compression;
using System.Text;
using Darkraise.Games.DontStarve.Anim;
using Darkraise.Games.DontStarve.Formats;

[Trait("Category", "Corpus")]
public class DstAnimCorpusAssetTests(ITestOutputHelper output)
{
    private const int ModZipPagesFloor = 1183;

    // Spec A11 rejects trailing bytes; these mod textures carry bytes after the last mip (a stray byte, or leftover data).
    private static readonly string[] PaddedMods =
    [
        "2399658326/images/avatars/avatar_wilba.tex",
        "2399658326/images/avatars/self_inspect_wilba.tex",
        "3368953349/anim/logos_chronologydruse.zip!atlas-0.tex",
        "3368953349/anim/logos_weepdruse.zip!atlas-0.tex",
        "3368953349/anim/sanguinarch_ep.zip!atlas-0.tex",
        "3517636982/anim/bloodthirsty.zip!atlas-0.tex",
        "3517636982/anim/ghost_kind_mita_build.zip!atlas-0.tex",
        "3517636982/anim/kind_mita.zip!atlas-0.tex",
        "3517636982/anim/mad_mita.zip!atlas-0.tex",
        "3517636982/anim/mad_mita_coco.zip!atlas-0.tex",
        "3517636982/anim/mad_mita_knife.zip!atlas-0.tex",
        "3517636982/anim/mad_mita_real_face_fx.zip!atlas-0.tex",
        "3517636982/anim/miside_chairs.zip!atlas-0.tex",
        "3517636982/anim/miside_error_room_door.zip!atlas-0.tex",
        "3517636982/anim/miside_error_room_wall.zip!atlas-0.tex",
        "3517636982/anim/miside_pink_wall_build.zip!atlas-0.tex",
        "3517636982/anim/miside_wardrobe.zip!atlas-0.tex",
        "3517636982/anim/miside_wood_floor_build.zip!atlas-0.tex",
        "3517636982/anim/miside_wood_floor_build2.zip!atlas-0.tex",
        "3517636982/anim/spell_icons_mad_mita_old.zip!atlas-0.tex",
        "3517636982/anim/swap_mad_mita_knife.zip!atlas-0.tex",
        "mods/workshop-728459184/preview.tex",
    ];

    private static bool IsPaddedMod(string where)
    {
        string normal = where.Replace('\\', '/');
        return PaddedMods.Any(p => normal.EndsWith(p, StringComparison.OrdinalIgnoreCase));
    }

    private static string? CheckTex(byte[] data)
    {
        try
        {
            var file = KtexFile.Parse(data);
            if (!file.ToBytes().AsSpan().SequenceEqual(data))
                return "container does not write back byte-identical";
            for (int i = 0; i < file.Mips.Count; i++)
            {
                file.Decode(i, KtexAlpha.Premultiplied);
                file.Decode(i, KtexAlpha.Straight);
            }
            return null;
        }
        catch (Exception ex) when (ex is DstFormatException or NotSupportedException)
        {
            return ex.Message;
        }
    }

    private void Verdict(string name, Dictionary<string, (int Total, int Ok, int Floor)> groups, StringBuilder failures)
    {
        string head = string.Join("; ", groups.Select(g => $"{g.Key} {g.Value.Ok}/{g.Value.Total} (floor {g.Value.Floor})"));
        DstCorpus.WriteReport(name, head + Environment.NewLine + failures);
        output.WriteLine(head);
        Assert.True(groups.Values.All(g => g.Ok == g.Total && g.Total >= g.Floor), head + Environment.NewLine + failures);
    }

    [Fact]
    public void Textures_ParseWriteBackAndDecodeEveryMip()
    {
        string install = DstCorpus.RequireInstall();
        string data = Path.Combine(install, "data"),
            mods = Path.Combine(install, "mods");
        string? workshop = DstCorpus.Workshop(install);
        var snap = DstCorpus.Snapshot(data, mods, workshop);
        var groups = new Dictionary<string, (int, int, int)>();
        var failures = new StringBuilder();
        void Count(string group, int floor, string where, byte[] bytes)
        {
            var (total, ok, _) = groups.GetValueOrDefault(group);
            string? error = CheckTex(bytes);
            if (error is not null && error.Contains("trailing bytes", StringComparison.Ordinal) && IsPaddedMod(where))
            {
                failures.AppendLine(CultureInfo.InvariantCulture, $"{where}: excluded — {error}");
                groups[group] = (total, ok, floor);
                return;
            }
            if (error is not null)
                failures.AppendLine(CultureInfo.InvariantCulture, $"{where}: {error}");
            groups[group] = (total + 1, ok + (error is null ? 1 : 0), floor);
        }
        foreach (var (path, zip, _) in DstCorpus.Zips(Path.Combine(data, "anim")))
        foreach (var e in zip?.Entries.Where(e => e.Name.EndsWith(".tex", StringComparison.OrdinalIgnoreCase)) ?? [])
            Count("anim pages", 3307, path + "!" + e.FullName, DstCorpus.ReadAll(e));
        // ModZipPagesFloor: set to the count of the first green run, in the same commit (constraints.md, floors).
        foreach (var (path, zip, _) in DstCorpus.Zips(mods, workshop))
        foreach (var e in zip?.Entries.Where(e => e.Name.EndsWith(".tex", StringComparison.OrdinalIgnoreCase)) ?? [])
            Count("mod zip pages", ModZipPagesFloor, path + "!" + e.FullName, DstCorpus.ReadAll(e));
        foreach (string f in Directory.EnumerateFiles(Path.Combine(data, "images"), "*.tex", SearchOption.AllDirectories))
            Count("images", 1007, f, File.ReadAllBytes(f));
        using (var images = ZipFile.OpenRead(Path.Combine(data, "databundles", "images.zip")))
            foreach (var e in images.Entries.Where(e => e.Name.EndsWith(".tex", StringComparison.OrdinalIgnoreCase)))
                Count("images.zip", 68, e.FullName, DstCorpus.ReadAll(e));
        foreach (string root in new[] { mods, workshop }.OfType<string>())
        foreach (string f in Directory.EnumerateFiles(root, "*.tex", SearchOption.AllDirectories))
            Count("mod loose", 1514, f, File.ReadAllBytes(f));
        foreach (string dyn in Directory.EnumerateFiles(Path.Combine(data, "anim", "dynamic"), "*.dyn"))
        {
            using var zip = new ZipArchive(new MemoryStream(DynCodec.Decode(File.ReadAllBytes(dyn))), ZipArchiveMode.Read);
            foreach (var e in zip.Entries.Where(e => e.Name.EndsWith(".tex", StringComparison.OrdinalIgnoreCase)))
                Count("dyn pages", 3680, dyn + "!" + e.FullName, DstCorpus.ReadAll(e));
        }
        Verdict("textures", groups, failures);
        snap.AssertUnchanged();
    }

    [Fact]
    public void VanillaPage_PatchKeepsUntouchedBlocks_AndPremultipliedDecodeIsRaw()
    {
        string install = DstCorpus.RequireInstall();
        string anim = Path.Combine(install, "data", "anim");
        KtexFile? page = null;
        foreach (var (_, zip, _) in DstCorpus.Zips(anim))
        {
            var e = zip?.Entries.FirstOrDefault(x => x.Name.EndsWith(".tex", StringComparison.OrdinalIgnoreCase));
            if (e is null)
                continue;
            var f = KtexFile.Parse(DstCorpus.ReadAll(e));
            if (
                f.Format == KtexPixelFormat.Dxt5
                && f.Mips.Count > 2
                && int.IsPow2(f.Mips[0].Width)
                && int.IsPow2(f.Mips[0].Height)
                && f.Mips[0].Width >= 64
            )
            {
                page = f;
                break;
            }
        }
        Assert.NotNull(page);
        var m0 = page.Mips[0];
        byte[] premultiplied = page.Decode(0, KtexAlpha.Premultiplied);
        Assert.Equal(
            KtexPixels.Flip(BlockCompression.DecodeBc3(m0.Data, m0.Width, m0.Height), m0.Width, m0.Height),
            premultiplied
        );
        for (int y = 20; y < 36; y++)
            premultiplied.AsSpan((y * m0.Width + 20) * 4, 16 * 4).Fill(255);
        var patched = KtexBlockPatch.Apply(page, premultiplied);
        int bx0 = (m0.Width + 3) / 4;
        var changed = new bool[bx0 * ((m0.Height + 3) / 4)];
        for (int y = 20; y < 36; y++)
        for (int x = 20; x < 36; x++)
            changed[(m0.Height - 1 - y) / 4 * bx0 + x / 4] = true;
        KtexBlockPatchTests.AssertUntouchedBlocksKept(page, patched, changed, m0.Width, m0.Height, everyMip: true);
    }

    [Fact]
    public void AtlasXml_EveryFileRoundTripsAndPatchesLocally()
    {
        string install = DstCorpus.RequireInstall();
        string data = Path.Combine(install, "data"),
            mods = Path.Combine(install, "mods");
        string? workshop = DstCorpus.Workshop(install);
        var snap = DstCorpus.Snapshot(data, mods, workshop);
        var groups = new Dictionary<string, (int, int, int)>();
        var failures = new StringBuilder();
        void Check(string group, int floor, string where, byte[] bytes)
        {
            if (!Encoding.UTF8.GetString(bytes).Contains("<Atlas", StringComparison.Ordinal))
                return;
            var (total, ok, _) = groups.GetValueOrDefault(group);
            string? error = null;
            try
            {
                var atlas = AtlasXml.Parse(bytes);
                if (!atlas.ToBytes().AsSpan().SequenceEqual(bytes))
                    error = "unedited write differs";
                else if (atlas.Count > 0)
                {
                    var uv = atlas.UvAt(0);
                    atlas.Set(0, uv with { U1 = uv.U1 + 0.001 });
                    byte[] edited = atlas.ToBytes();
                    int prefix = 0;
                    while (prefix < Math.Min(edited.Length, bytes.Length) && edited[prefix] == bytes[prefix])
                        prefix++;
                    int suffix = 0;
                    while (
                        suffix < Math.Min(edited.Length, bytes.Length) - prefix && edited[^(suffix + 1)] == bytes[^(suffix + 1)]
                    )
                        suffix++;
                    string changed = Encoding.UTF8.GetString(bytes, prefix, bytes.Length - prefix - suffix);
                    if (changed.Contains('<') || changed.Contains('>'))
                        error = "an edit of one value changed text beyond that value";
                }
            }
            catch (DstFormatException ex)
            {
                error = ex.Message;
            }
            if (error is not null)
                failures.AppendLine(CultureInfo.InvariantCulture, $"{where}: {error}");
            groups[group] = (total + 1, ok + (error is null ? 1 : 0), floor);
        }
        foreach (string root in new[] { Path.Combine(data, "images"), mods, workshop }.OfType<string>())
        foreach (string f in Directory.EnumerateFiles(root, "*.xml", SearchOption.AllDirectories))
            Check("loose", 1843, f, File.ReadAllBytes(f));
        using (var images = ZipFile.OpenRead(Path.Combine(data, "databundles", "images.zip")))
            foreach (var e in images.Entries.Where(e => e.Name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)))
                Check("images.zip", 681, e.FullName, DstCorpus.ReadAll(e));
        // Inset detection on mod atlases, most of which Klei's tool did not write.
        int insetKnown = 0,
            insetUnknown = 0;
        foreach (string root in new[] { mods, workshop }.OfType<string>())
        foreach (string f in Directory.EnumerateFiles(root, "*.xml", SearchOption.AllDirectories))
        {
            byte[] bytes = File.ReadAllBytes(f);
            if (!Encoding.UTF8.GetString(bytes).Contains("<Atlas", StringComparison.Ordinal))
                continue;
            string tex;
            AtlasXml atlas;
            KtexMip m0;
            try
            {
                atlas = AtlasXml.Parse(bytes);
                tex = Path.Combine(Path.GetDirectoryName(f)!, atlas.TextureFilename);
                if (atlas.Count == 0 || !File.Exists(tex))
                    continue;
                m0 = KtexFile.Parse(File.ReadAllBytes(tex)).Mips[0];
            }
            catch (DstFormatException)
            {
                continue; // already reported by the round-trip checks above
            }
            var uvs = Enumerable.Range(0, atlas.Count).Select(atlas.UvAt).ToList();
            double inset = AtlasRegion.DetectInset(uvs, m0.Width, m0.Height);
            if (double.IsNaN(inset))
            {
                insetUnknown++;
                continue;
            }
            insetKnown++;
            foreach (var uv in uvs)
            {
                // Only an element whose four edges sit on the detected grid is held to an exact round trip.
                if (
                    !new[] { uv.U1 * m0.Width, uv.U2 * m0.Width, uv.V1 * m0.Height, uv.V2 * m0.Height }.All(e => OnGrid(e, inset))
                )
                {
                    failures.AppendLine(
                        CultureInfo.InvariantCulture,
                        $"{f}: region {uv} is off the inset-{inset} grid (reported only)"
                    );
                    continue;
                }
                var back = AtlasRegion.ToUv(AtlasRegion.FromUv(uv, m0.Width, m0.Height, inset), m0.Width, m0.Height, inset);
                bool same =
                    Math.Abs(back.U1 - uv.U1) * m0.Width <= 0.05
                    && Math.Abs(back.U2 - uv.U2) * m0.Width <= 0.05
                    && Math.Abs(back.V1 - uv.V1) * m0.Height <= 0.05
                    && Math.Abs(back.V2 - uv.V2) * m0.Height <= 0.05;
                var (gridTotal, gridOk, _) = groups.GetValueOrDefault("inset round trip");
                groups["inset round trip"] = (gridTotal + 1, gridOk + (same ? 1 : 0), 0);
                if (!same)
                    failures.AppendLine(
                        CultureInfo.InvariantCulture,
                        $"{f}: region {uv} does not round-trip through pixels at inset {inset}"
                    );
            }
        }
        // The detection rate is reported, not asserted (no measured rate exists); on-grid elements are asserted through the "inset round trip" group.
        failures.AppendLine(CultureInfo.InvariantCulture, $"inset detected {insetKnown}, unknown {insetUnknown}");

        static bool OnGrid(double edge, double inset)
        {
            double frac = edge - Math.Floor(edge);
            return inset == 0.5 ? Math.Abs(frac - 0.5) < 0.05 : frac < 0.05 || frac > 0.95;
        }
        Verdict("atlas-xml", groups, failures);
        snap.AssertUnchanged();
    }

    [Fact]
    public void Dyn_EveryBundleDecodesToAZip()
    {
        string install = DstCorpus.RequireInstall();
        int total = 0,
            ok = 0;
        var failures = new StringBuilder();
        foreach (string dyn in Directory.EnumerateFiles(Path.Combine(install, "data", "anim", "dynamic"), "*.dyn"))
        {
            total++;
            try
            {
                using var zip = new ZipArchive(new MemoryStream(DynCodec.Decode(File.ReadAllBytes(dyn))), ZipArchiveMode.Read);
                _ = zip.Entries.Count;
                ok++;
            }
            catch (InvalidDataException ex)
            {
                failures.AppendLine(CultureInfo.InvariantCulture, $"{dyn}: {ex.Message}");
            }
        }
        Verdict("dyn", new() { ["dyn"] = (total, ok, 3524) }, failures);
    }
}
