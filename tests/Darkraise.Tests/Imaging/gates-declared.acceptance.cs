using System.Reflection;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Darkraise.Imaging.Tests.Architecture;
using Xunit;

namespace Darkraise.Imaging.Tests;

// Acceptance tests for the gates-declared spec's C# statements (A10, A15, A20, A21), written from its text.
// The Python statements are in tools/tests/test_gates_declared_acceptance.py.
public sealed class GatesDeclaredAcceptance
{
    private const string FuzzingFolder = "tests/Darkraise.Imaging.Testing/Fuzzing";

    private static readonly string[] OriginRoots = ["src", "tools", "tests", "samples"];

    private static readonly string[] OriginExtensions = [".cs", ".c", ".cc", ".cpp", ".h"];

    private static string Repo() => Path.GetFullPath(Path.Combine(VerificationAssets.LocateRoot(), "..", "..", ".."));

    [Fact]
    public void a10_every_non_selftest_target_hashes_its_own_file_and_not_the_fuzzing_directory()
    {
        FuzzTarget[] targets = [.. FuzzTargets.All.Where(t => !t.SelfTest)];
        Assert.True(targets.Length >= 4, $"{targets.Length} non-self-test targets");
        foreach (FuzzTarget target in targets)
        {
            Type type = target.Run.Method.DeclaringType!;
            while (type.DeclaringType is not null)
                type = type.DeclaringType;
            string own = $"{FuzzingFolder}/{type.Name}.cs";

            Assert.True(File.Exists(Path.Combine(Repo(), own)), $"{own} does not exist");
            Assert.Contains(
                target.SourcePaths,
                p => p.Trim('/') == own || own.StartsWith(p.TrimEnd('/') + "/", StringComparison.Ordinal)
            );
            Assert.DoesNotContain(target.SourcePaths, p => p.Trim('/') == FuzzingFolder);
        }
    }

    private static string[] AttestationLines()
    {
        string[] header = [.. File.ReadLines(Path.Combine(Repo(), "tools", "fuzz", "libfuzzer-dotnet.cc")).Take(5)];
        return [header[3], header[4]];
    }

    private static string[] Header(string origin = "https://github.com/Metalnem/libfuzzer-dotnet/blob/main/x.cc")
    {
        string[] attestation = AttestationLines();
        return
        [
            $"// Origin: {origin}",
            "// Version: commit 0, vendored unpatched below this header.",
            "// Licence: MIT (THIRD-PARTY-NOTICES.md).",
            attestation[0],
            attestation[1],
        ];
    }

    private const string Noticed = "[libfuzzer-dotnet](https://github.com/Metalnem/libfuzzer-dotnet) at commit\n";

    private static void Convicts(string[] lines, string notices) =>
        new PortedFileHeaderTests().The_header_rules_convict("qa", lines, notices);

    [Fact]
    public void a15_the_scan_passes_every_current_origin_header()
    {
        new PortedFileHeaderTests().Every_origin_header_is_complete_and_noticed();

        string repository = Repo();
        string notices = File.ReadAllText(Path.Combine(repository, "THIRD-PARTY-NOTICES.md"));
        string[] attestation = AttestationLines();
        int scanned = 0;
        foreach (string root in OriginRoots)
        {
            string directory = Path.Combine(repository, root);
            if (!Directory.Exists(directory))
                continue;
            foreach (string file in Files(directory))
            {
                string[] lines = [.. File.ReadLines(file).Take(5)];
                if (lines.Length == 0 || !lines[0].StartsWith("// Origin: ", StringComparison.Ordinal))
                    continue;
                scanned++;
                string name = Path.GetRelativePath(repository, file);
                if (name.Replace('\\', '/').StartsWith("src/Darkraise/Data/", StringComparison.Ordinal))
                    continue;
                Assert.True(lines.Length == 5, $"{name}: {lines.Length} lines");
                Assert.StartsWith("// Version: ", lines[1], StringComparison.Ordinal);
                Assert.StartsWith("// Licence: ", lines[2], StringComparison.Ordinal);
                Assert.EndsWith(" (THIRD-PARTY-NOTICES.md).", lines[2], StringComparison.Ordinal);
                Assert.Equal(attestation[0], lines[3]);
                Assert.Equal(attestation[1], lines[4]);
                string origin = lines[0]["// Origin: ".Length..].Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
                string[] segments = origin.Split('/');
                string link = origin.StartsWith("https://github.com/", StringComparison.Ordinal)
                    ? string.Join('/', segments.Take(5))
                    : origin;
                Assert.True(notices.Contains(link, StringComparison.Ordinal), $"{name}: THIRD-PARTY-NOTICES.md lacks {link}");
            }
        }

        Assert.True(scanned >= 13, $"{scanned} origin headers found");
    }

    [Fact]
    public void a15_the_scan_fails_naming_the_file_on_a_bad_header_or_an_unnoticed_origin()
    {
        string[] valid = Header();
        Assert.ThrowsAny<Exception>(() => Convicts(valid, Noticed));

        (string Why, string[] Lines, string Notices)[] bad =
        [
            ("line 5 missing", [.. valid.Take(4)], Noticed),
            ("line 4 missing", [valid[0], valid[1], valid[2], valid[4]], Noticed),
            ("lines 2 and 3 swapped", [valid[0], valid[2], valid[1], valid[3], valid[4]], Noticed),
            ("lines 4 and 5 swapped", [valid[0], valid[1], valid[2], valid[4], valid[3]], Noticed),
            ("no Version line", [valid[0], "// Ver: x", valid[2], valid[3], valid[4]], Noticed),
            ("licence without the notices pointer", [valid[0], valid[1], "// Licence: MIT", valid[3], valid[4]], Noticed),
            ("origin not in the notices", valid, "nothing about it here\n"),
            (
                "link only a prefix of a longer link",
                valid,
                "[libfuzzer-dotnet-ng](https://github.com/Metalnem/libfuzzer-dotnet-ng) at commit\n"
            ),
            ("link followed by more of a path segment", valid, "see https://github.com/Metalnem/libfuzzer-dotnetx for it\n"),
            ("a non-GitHub origin that is not noticed", Header("https://example.org/spec/1 (section 4)"), Noticed),
        ];
        foreach ((string why, string[] lines, string notices) in bad)
        {
            try
            {
                Convicts(lines, notices);
            }
            catch (Exception ex)
            {
                Assert.Fail($"{why}: the scan did not convict it ({ex.GetType().Name}: {ex.Message})");
            }
        }

        Assert.ThrowsAny<Exception>(() =>
            Convicts(Header("https://example.org/spec/1 (section 4)"), "the text is at https://example.org/spec/1 for reading\n")
        );
    }

    private static IEnumerable<string> Files(string directory)
    {
        foreach (string file in Directory.EnumerateFiles(directory))
        {
            if (OriginExtensions.Contains(Path.GetExtension(file), StringComparer.Ordinal))
                yield return file;
        }

        foreach (string child in Directory.EnumerateDirectories(directory))
        {
            if (Path.GetFileName(child) is "bin" or "obj")
                continue;
            foreach (string file in Files(child))
                yield return file;
        }
    }

    [Fact]
    public void a20_png_tbbn0g04_decodes_equal_to_libpng_and_carries_no_pending_mark()
    {
        VerificationAssets assets = VerificationAssets.Locate();
        string formatDirectory = VerificationAssets.Path(Path.Combine("conformance", "png"));
        string manifestPath = Path.Combine(formatDirectory, "manifest.json");

        Assert.DoesNotContain("\"pending\"", File.ReadAllText(manifestPath), StringComparison.Ordinal);
        ConformanceManifest manifest = ConformanceManifest.Load(manifestPath);
        Assert.All(manifest.Cases, c => Assert.Null(c.Pending));
        ConformanceCase row = manifest.Cases.Single(c => c.Id == "tbbn0g04");
        Assert.Equal("decode", row.Outcome);
        Assert.Equal("references/tbbn0g04.pam", row.Reference);

        ConformanceVerdict verdict = ConformanceRunner.Evaluate(
            CodecRegistry.CreateDefault(),
            row,
            formatDirectory,
            assets.Tolerances,
            assets.Register.ById("conformance.png").Gate,
            ConformanceGates.Parse(null)
        );
        if (verdict is ConformanceVerdict.Skip skip)
            Assert.Skip(skip.Reason);
        Assert.True(verdict is ConformanceVerdict.Pass, verdict.ToString());
    }

    [Fact]
    public void a21_the_eight_tracked_pool_flakes_carry_category_timing()
    {
        Assembly tests = typeof(GatesDeclaredAcceptance).Assembly;
        (string Type, string Method)[] flakes =
        [
            ("RestClientBodyTimeoutTests", "StreamingBody_DefaultTimeoutAllowsAProgressingBodyToOutliveIt"),
            ("RestClientBodyTimeoutTests", "ResponseHeaders_StallObservesDeadline"),
            ("AskpassServerTests", "A_failing_pipe_creation_is_retried_rather_than_ending_the_server"),
            ("GitWriteSuppressionTests", "A_queued_write_under_suppression_ends_in_one_full_refresh"),
            ("TileJobsTests", "PreCancelledToken_ThrowsOceWithoutHanging"),
            ("EditorServerTests", "The_server_keeps_listening_after_failing_to_create_a_pipe_instance"),
            (
                "Sourced11HardeningAcceptanceTests",
                "A17_an_outside_work_tree_edit_inside_the_grace_window_after_an_index_only_write_is_reported"
            ),
            ("CrawlClientTests", "RobotsLoad_QueuedAdmissionAndSchedulingRetainFullTransportBudget"),
        ];
        Assert.Equal(8, flakes.Length);

        var unmarked = new List<string>();
        foreach ((string typeName, string methodName) in flakes)
        {
            Type type = tests.GetTypes().Single(t => t.Name == typeName);
            MethodInfo method = type.GetMethods(
                    BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic
                )
                .Single(m => m.Name == methodName);
            bool timing =
                method.GetCustomAttributes<TraitAttribute>().Any(IsTiming)
                || type.GetCustomAttributes<TraitAttribute>().Any(IsTiming);
            if (!timing)
                unmarked.Add($"{typeName}.{methodName}");
        }

        Assert.True(unmarked.Count == 0, "Missing [Trait(\"Category\", \"Timing\")]:\n" + string.Join("\n", unmarked));
    }

    private static bool IsTiming(TraitAttribute trait) => trait.Name == "Category" && trait.Value == "Timing";
}
