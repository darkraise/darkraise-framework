using System.Diagnostics;
using System.Text;
using Xunit;

namespace Darkraise.Tests.Data.Guards;

// Acceptance tests A6, A7 and A12 of the data gates spec, written from its text. The scans keep their rules in private
// members, so the two repository scans (the origin-header scan and the namespace guard) run as the test processes they are:
// a scratch repository holds the fixture files, the built test assembly is copied into it, and the existing scan tests
// run there, so that the verdict is the scan's own exit code and its message names the convicted files.
// The Python statements are in tools/tests/test_data_gates_acceptance.py.
public sealed class DataGatesAcceptance : IClassFixture<DataGatesAcceptance.ScratchRepository>
{
    private const string OriginScan = "FullyQualifiedName~PortedFileHeaderTests.Every_origin_header_is_complete_and_noticed";

    private const string NamespaceScan = "FullyQualifiedName~NamespaceGuardTests.DataFolder_DeclaresOnlyDataNamespaces";

    private const string Notice = "[Npgsql](https://github.com/npgsql/npgsql) 10.0.0\n";

    private const string ThreeLines =
        "// Origin: https://github.com/npgsql/npgsql/blob/v10.0.0/src/Npgsql/Internal/NpgsqlReadBuffer.cs\n"
        + "// Version: Npgsql 10.0.0, adapted for Darkraise.Data.\n"
        + "// Licence: PostgreSQL License (THIRD-PARTY-NOTICES.md).\n";

    private const string Body = "\nnamespace Darkraise.Data.Drivers.Postgres;\n\ninternal sealed class ReadBuffer { }\n";

    private readonly ScratchRepository _repository;

    public DataGatesAcceptance(ScratchRepository repository) => _repository = repository;

    // A6

    [Fact]
    public void a6_the_origin_scan_accepts_a_three_line_header_under_the_data_folder_with_a_noticed_origin()
    {
        _repository.Reset(Notice, ("src/Darkraise/Data/Drivers/Postgres/ReadBuffer.cs", ThreeLines + Body));

        Outcome outcome = _repository.Run(OriginScan);

        Assert.True(outcome.Passed, outcome.Text);
    }

    // A7

    [Fact]
    public void a7_the_origin_scan_convicts_each_of_the_four_bad_data_headers_and_names_the_file()
    {
        const string ThirdLineNotLicence = "src/Darkraise/Data/ThirdLineNotLicence.cs";
        const string OriginNotNoticed = "src/Darkraise/Data/OriginNotNoticed.cs";
        const string PortedFrom = "src/Darkraise/Data/PortedFrom.cs";
        const string OutsideData = "src/Darkraise/Imaging/ThreeLinesOutsideData.cs";
        const string Good = "src/Darkraise/Data/Drivers/Postgres/ReadBuffer.cs";

        _repository.Reset(
            Notice,
            (Good, ThreeLines + Body),
            (
                ThirdLineNotLicence,
                "// Origin: https://github.com/npgsql/npgsql/blob/v10.0.0/src/Npgsql/Internal/NpgsqlReadBuffer.cs\n"
                    + "// Version: Npgsql 10.0.0, adapted for Darkraise.Data.\n"
                    + "// Notes: no licence line here.\n"
                    + Body
            ),
            (
                OriginNotNoticed,
                "// Origin: https://github.com/example-org/not-noticed/blob/v1.0.0/src/Reader.cs\n"
                    + "// Version: Reader 1.0.0, adapted for Darkraise.Data.\n"
                    + "// Licence: MIT (THIRD-PARTY-NOTICES.md).\n"
                    + Body
            ),
            (PortedFrom, "// Ported from Npgsql 10.0.0 (PostgreSQL License): src/Npgsql/Internal/NpgsqlReadBuffer.cs\n" + Body),
            (OutsideData, ThreeLines + "\nnamespace Darkraise.Imaging;\n\ninternal sealed class Elsewhere { }\n")
        );

        Outcome outcome = _repository.Run(OriginScan);

        Assert.True(outcome.Failed, outcome.Text);
        Assert.Contains(ThirdLineNotLicence, outcome.Text, StringComparison.Ordinal);
        Assert.Contains(OriginNotNoticed, outcome.Text, StringComparison.Ordinal);
        Assert.Contains(PortedFrom, outcome.Text, StringComparison.Ordinal);
        Assert.Contains(OutsideData, outcome.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(Good, outcome.Text, StringComparison.Ordinal);
    }

    // A12

    [Fact]
    public void a12_the_namespace_guard_passes_on_the_data_folder_today()
    {
        new NamespaceGuardTests().DataFolder_DeclaresOnlyDataNamespaces();
    }

    [Theory]
    [InlineData("namespace Darkraise.Data;\n")]
    [InlineData("namespace Darkraise.Data.Drivers.Postgres;\n")]
    public void a12_the_namespace_rule_passes_data_namespaces(string text)
    {
        new NamespaceGuardTests().NamespaceRule_Passes(text);
    }

    [Fact]
    public void a12_the_namespace_guard_passes_a_folder_of_data_namespaces_only()
    {
        _repository.Reset(
            Notice,
            ("src/Darkraise/Data/Good.cs", "namespace Darkraise.Data;\n\ninternal sealed class A { }\n"),
            (
                "src/Darkraise/Data/Drivers/Postgres/Good.cs",
                "namespace Darkraise.Data.Drivers.Postgres;\n\ninternal sealed class B { }\n"
            )
        );

        Outcome outcome = _repository.Run(NamespaceScan);

        Assert.True(outcome.Passed, outcome.Text);
    }

    [Fact]
    public void a12_the_namespace_guard_convicts_the_four_bad_files_and_names_each_but_not_the_good_ones()
    {
        const string None = "src/Darkraise/Data/NoNamespace.cs";
        const string Imaging = "src/Darkraise/Data/ImagingNamespace.cs";
        const string Two = "src/Darkraise/Data/TwoNamespaces.cs";
        const string Block = "src/Darkraise/Data/BlockScoped.cs";
        const string GoodRoot = "src/Darkraise/Data/Good.cs";
        const string GoodDriver = "src/Darkraise/Data/Drivers/Postgres/Good.cs";

        _repository.Reset(
            Notice,
            (GoodRoot, "namespace Darkraise.Data;\n\ninternal sealed class A { }\n"),
            (GoodDriver, "namespace Darkraise.Data.Drivers.Postgres;\n\ninternal sealed class B { }\n"),
            (None, "internal sealed class C { }\n"),
            (Imaging, "namespace Darkraise.Imaging;\n\ninternal sealed class D { }\n"),
            (Two, "namespace Darkraise.Data;\n\nnamespace Darkraise.Data.Sql;\n\ninternal sealed class E { }\n"),
            (Block, "namespace Darkraise.Data\n{\n    internal sealed class F { }\n}\n")
        );

        Outcome outcome = _repository.Run(NamespaceScan);

        Assert.True(outcome.Failed, outcome.Text);
        foreach (string bad in new[] { None, Imaging, Two, Block })
            Assert.Contains(
                Path.GetRelativePath("src/Darkraise/Data", bad).Replace('\\', '/'),
                outcome.Text,
                StringComparison.Ordinal
            );
        Assert.DoesNotContain("Good.cs", outcome.Text, StringComparison.Ordinal);
    }

    public sealed record Outcome(int ExitCode, string Text)
    {
        public bool Passed => ExitCode == 0 && Text.Contains("succeeded: 1", StringComparison.Ordinal);

        public bool Failed => ExitCode == 2 && Text.Contains("failed: 1", StringComparison.Ordinal);
    }

    public sealed class ScratchRepository : IDisposable
    {
        private static readonly string[] SourceExtensions = [".cs", ".c", ".cc", ".cpp", ".h"];

        private readonly string _root = Path.Combine(
            Path.GetTempPath(),
            "darkraise-data-gates-qa-" + Guid.NewGuid().ToString("N")
        );

        private readonly string _real;

        private readonly string _bin;

        public ScratchRepository()
        {
            string? real = AppContext.BaseDirectory;
            while (real is not null && !File.Exists(Path.Combine(real, "src", "Darkraise", "Darkraise.csproj")))
                real = Path.GetDirectoryName(real);
            Assert.NotNull(real);
            _real = real;

            string verification = Path.Combine(_root, "tests", "assets", "verification");
            Directory.CreateDirectory(verification);
            foreach (string name in new[] { "register.json", "tolerances.json" })
                File.Copy(Path.Combine(_real, "tests", "assets", "verification", name), Path.Combine(verification, name));

            Directory.CreateDirectory(Path.Combine(_root, "src", "Darkraise"));
            File.WriteAllText(Path.Combine(_root, "src", "Darkraise", "Darkraise.csproj"), "<Project />\n");

            foreach (string scanRoot in new[] { "src", "tools", "tests", "samples" })
                CopyOriginHeaders(Path.Combine(_real, scanRoot), scanRoot);

            _bin = Path.Combine(_root, "tests", "Darkraise.Tests", "bin");
            CopyDirectory(AppContext.BaseDirectory, _bin);
        }

        public void Reset(string extraNotices, params (string Path, string Text)[] files)
        {
            string data = Path.Combine(_root, "src", "Darkraise", "Data");
            if (Directory.Exists(data))
                Directory.Delete(data, recursive: true);
            string outside = Path.Combine(_root, "src", "Darkraise", "Imaging", "ThreeLinesOutsideData.cs");
            if (File.Exists(outside))
                File.Delete(outside);

            File.WriteAllText(
                Path.Combine(_root, "THIRD-PARTY-NOTICES.md"),
                File.ReadAllText(Path.Combine(_real, "THIRD-PARTY-NOTICES.md")) + "\n" + extraNotices
            );
            foreach ((string path, string text) in files)
            {
                string full = Path.Combine(_root, path);
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                File.WriteAllText(full, text);
            }
        }

        public Outcome Run(string filter)
        {
            var start = new ProcessStartInfo("dotnet")
            {
                WorkingDirectory = _bin,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            foreach (string argument in new[] { Path.Combine(_bin, "Darkraise.Tests.dll"), "--no-ansi", "--filter", filter })
                start.ArgumentList.Add(argument);

            var text = new StringBuilder();
            using var process = new Process { StartInfo = start };
            process.OutputDataReceived += (_, e) => Append(text, e.Data);
            process.ErrorDataReceived += (_, e) => Append(text, e.Data);
            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            if (!process.WaitForExit(TimeSpan.FromMinutes(5)))
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit();
                Assert.Fail("the scan did not finish in five minutes");
            }

            process.WaitForExit();
            lock (text)
                return new Outcome(process.ExitCode, text.ToString());
        }

        public void Dispose()
        {
            if (Directory.Exists(_root))
                Directory.Delete(_root, recursive: true);
        }

        private static void Append(StringBuilder text, string? line)
        {
            if (line is null)
                return;
            lock (text)
                text.AppendLine(line);
        }

        private void CopyOriginHeaders(string directory, string relative)
        {
            if (!Directory.Exists(directory))
                return;
            foreach (string file in Directory.EnumerateFiles(directory))
            {
                if (!SourceExtensions.Contains(Path.GetExtension(file), StringComparer.Ordinal))
                    continue;
                string[] lines = [.. File.ReadLines(file).Take(5)];
                if (lines.Length == 0 || !lines[0].StartsWith("// Origin: ", StringComparison.Ordinal))
                    continue;
                string target = Path.Combine(_root, relative, Path.GetFileName(file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.WriteAllText(target, string.Join('\n', lines) + "\n");
            }

            foreach (string child in Directory.EnumerateDirectories(directory))
            {
                string name = Path.GetFileName(child);
                if (name is "bin" or "obj")
                    continue;
                CopyOriginHeaders(child, Path.Combine(relative, name));
            }
        }

        private static void CopyDirectory(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (string file in Directory.EnumerateFiles(from))
                File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
            foreach (string child in Directory.EnumerateDirectories(from))
                CopyDirectory(child, Path.Combine(to, Path.GetFileName(child)));
        }
    }
}
