using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Darkraise.AotTests;
using Darkraise.AotTests.Simd;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Pixels;
using Xunit;

namespace Darkraise.Tests.Aot;

// Acceptance tests A3 to A13 and A19 of the aot-matrix spec, written from the spec's text. Expected outcomes are literals
// or rules written here; the code under test is reached through its internal surface (the app's InternalsVisibleTo grant)
// and through its command line.
public sealed class AotMatrixAcceptanceTests
{
    private static readonly Platform V128Only = new(
        "linux-x64",
        Vector128: true,
        Vector256: false,
        [new IsaFlag("Ssse3", true), new IsaFlag("Sse41", true), new IsaFlag("Avx2", false)]
    );

    private static readonly Platform Both = V128Only with { Vector256 = true };
    private static readonly Platform Neither = V128Only with { Vector128 = false };

    private sealed class RecordingWriter : StringWriter
    {
        public int Flushes { get; private set; }

        public override void Flush()
        {
            Flushes++;
            base.Flush();
        }
    }

    private sealed record Outcome(int Code, string Out, string Err)
    {
        public string[] OutLines => Out.Split('\n', StringSplitOptions.RemoveEmptyEntries);

        public string[] ErrLines => Err.Split('\n', StringSplitOptions.RemoveEmptyEntries);
    }

    private static Check Fake(string module, string name, Action<CheckContext>? run = null, List<string>? ran = null) =>
        new(
            module,
            name,
            context =>
            {
                ran?.Add(module + " " + name);
                run?.Invoke(context);
            }
        );

    private static Outcome Host(IReadOnlyList<string> arguments, IReadOnlyList<Check> checks, Platform? platform = null)
    {
        RecordingWriter output = new();
        RecordingWriter error = new();
        DateTimeOffset now = new(2026, 11, 29, 12, 0, 0, TimeSpan.Zero);
        int code = CheckHost.Run(
            arguments,
            checks,
            platform ?? V128Only,
            output,
            error,
            () =>
            {
                now = now.AddMilliseconds(30);
                return now;
            }
        );
        return new Outcome(code, output.ToString(), error.ToString());
    }

    private static string RepositoryRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "Darkraise Framework.slnx")))
            dir = Path.GetDirectoryName(dir);
        return dir ?? throw new InvalidOperationException("The repository root was not found.");
    }

    private static Outcome App(IEnumerable<string> arguments, IDictionary<string, string>? environment = null, int seconds = 300)
    {
        ProcessStartInfo start = new(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "darkraise-aot.dll"));
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);
        foreach (KeyValuePair<string, string> pair in environment ?? new Dictionary<string, string>())
            start.Environment[pair.Key] = pair.Value;
        return Execute(start, seconds);
    }

    private static Outcome Execute(ProcessStartInfo start, int seconds)
    {
        using Process process = Process.Start(start)!;
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(seconds * 1000))
        {
            process.Kill(entireProcessTree: true);
            Assert.Fail($"{start.FileName} did not exit within {seconds} s");
        }
        process.WaitForExit();
        return new Outcome(process.ExitCode, output.Result, error.Result);
    }

    private static string NewDirectory()
    {
        string path = Path.Combine(Path.GetTempPath(), "qa-aot-matrix-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static void Delete(string path)
    {
        try
        {
            Directory.Delete(path, recursive: true);
        }
        catch (IOException) { }
    }

    private static readonly XNamespace Trx = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";

    private static Dictionary<string, int> Outcomes(string path) =>
        XDocument
            .Load(path)
            .Descendants(Trx + "UnitTestResult")
            .GroupBy(r => (string)r.Attribute("outcome")!)
            .ToDictionary(g => g.Key, g => g.Count());

    // ---------------------------------------------------------------- A3

    [Fact(DisplayName = "A3: --module selects by prefix, repeatably")]
    public void a3_module_selects_by_prefix()
    {
        List<string> ran = [];
        Check[] checks =
        [
            Fake("Imaging/Codecs/Png", "round-trip", ran: ran),
            Fake("Imaging/Codecs/Bmp", "decode", ran: ran),
            Fake("Imaging/Pixels", "convert", ran: ran),
            Fake("IO/Bits", "lsb", ran: ran),
        ];

        Outcome codecs = Host(["--module", "Imaging/Codecs"], checks);
        Assert.Equal(0, codecs.Code);
        Assert.EndsWith(", 2 checks", codecs.OutLines[0]);
        Assert.Equal(["Imaging/Codecs/Png round-trip", "Imaging/Codecs/Bmp decode"], ran);

        ran.Clear();
        Outcome two = Host(["--module", "IO", "--module", "Imaging/Pixels"], checks);
        Assert.Equal(0, two.Code);
        Assert.EndsWith(", 2 checks", two.OutLines[0]);
        Assert.Equal(["Imaging/Pixels convert", "IO/Bits lsb"], [.. ran.Order()]);

        ran.Clear();
        Outcome none = Host(["--module", "Codecs"], checks);
        Assert.EndsWith(", 0 checks", none.OutLines[0]);
        Assert.Empty(ran);

        ran.Clear();
        Outcome all = Host([], checks);
        Assert.EndsWith(", 4 checks", all.OutLines[0]);
        Assert.Equal(4, ran.Count);
    }

    [Fact(DisplayName = "A3: --expect fails the run before any check unless the acceleration flags are exactly the named set")]
    public void a3_expect_fails_before_any_check_unless_exact()
    {
        (Platform Platform, string Expect, bool Passes)[] cases =
        [
            (V128Only, "v128", true),
            (V128Only, "v128,v256", false),
            (V128Only, "v256", false),
            (V128Only, "none", false),
            (Both, "v128,v256", true),
            (Both, "v256,v128", true),
            (Both, "v128", false),
            (Neither, "none", true),
            (Neither, "v128", false),
        ];
        foreach ((Platform platform, string expect, bool passes) in cases)
        {
            List<string> ran = [];
            Outcome outcome = Host(["--expect", expect], [Fake("IO", "one", ran: ran)], platform);
            string label = $"{platform.Vector128}/{platform.Vector256} expecting {expect}";
            if (passes)
            {
                Assert.True(outcome.Code == 0, label + ": " + outcome.Out + outcome.Err);
                Assert.Single(ran);
            }
            else
            {
                Assert.True(outcome.Code == 1, label + ": exit " + outcome.Code);
                Assert.True(ran.Count == 0, label + ": a check ran");
                Assert.DoesNotContain("start ", outcome.Err);
            }
        }
    }

    [Fact(DisplayName = "A3: --minimum-expected-checks fails a run with fewer checks")]
    public void a3_minimum_expected_checks_fails_a_short_run()
    {
        Check[] checks = [Fake("IO", "a"), Fake("IO", "b"), Fake("IO/Bits", "c")];
        Assert.Equal(1, Host(["--minimum-expected-checks", "4"], checks).Code);
        Assert.Equal(0, Host(["--minimum-expected-checks", "3"], checks).Code);
        Assert.Equal(0, Host(["--minimum-expected-checks", "0"], checks).Code);
        Assert.Equal(1, Host(["--module", "IO/", "--minimum-expected-checks", "2"], checks).Code);
        Assert.Equal(0, Host(["--module", "IO", "--minimum-expected-checks", "3"], checks).Code);
    }

    [Fact(DisplayName = "A3: --results keeps a journal line after every result and writes the TRX file once, never half a file")]
    public void a3_a_journal_line_is_written_after_every_result()
    {
        string root = NewDirectory();
        try
        {
            string directory = Path.Combine(root, "made", "by", "the", "app");
            string file = Path.Combine(directory, "aot.trx");
            string journal = file + ".journal";
            List<string> seen = [];
            void Snapshot(CheckContext context)
            {
                context.Require(!File.Exists(file), "the results file exists while a check runs");
                context.Require(
                    Directory.GetFiles(directory).Select(Path.GetFileName).SequenceEqual(["aot.trx.journal"]),
                    "the directory holds more than the journal: " + string.Join(", ", Directory.GetFiles(directory))
                );
                using FileStream stream = new(journal, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using StreamReader reader = new(stream);
                string[] lines = reader.ReadToEnd().Split('\n');
                seen.Add(
                    lines.Count(line => line.StartsWith("end\t", StringComparison.Ordinal)).ToString(CultureInfo.InvariantCulture)
                );
            }

            Outcome outcome = Host(
                ["--results", file],
                [
                    Fake("IO", "first", Snapshot),
                    Fake("IO", "second", Snapshot),
                    Fake("IO", "third", c => throw new InvalidOperationException("boom")),
                    Fake("IO", "fourth", Snapshot),
                ]
            );

            Assert.Equal(1, outcome.Code);
            Assert.Equal(["0", "1", "3"], seen);
            Assert.Equal(new Dictionary<string, int> { ["Passed"] = 3, ["Failed"] = 1 }, Outcomes(file));
            Assert.Equal(
                ["aot.trx", "aot.trx.journal"],
                Directory.GetFiles(directory).Select(Path.GetFileName).Order().ToArray()
            );
        }
        finally
        {
            Delete(root);
        }
    }

    [Fact(DisplayName = "A3: a results file that cannot be written exits 1")]
    public void a3_results_that_cannot_be_written_exit_1()
    {
        string root = NewDirectory();
        try
        {
            string blocker = Path.Combine(root, "plain-file");
            File.WriteAllText(blocker, "x");
            Outcome outcome = Host(["--results", Path.Combine(blocker, "sub", "aot.trx")], [Fake("IO", "one")]);
            Assert.Equal(1, outcome.Code);
        }
        finally
        {
            Delete(root);
        }
    }

    [Fact(DisplayName = "A3: the app's --results file is read by tools/ci-summary.py --suite aot=<dir> with the same totals")]
    public void a3_results_are_read_by_ci_summary_with_the_same_totals()
    {
        string root = NewDirectory();
        try
        {
            string directory = Path.Combine(root, "aot");
            Outcome run = App(["--module", "IO", "--results", Path.Combine(directory, "aot.trx")]);
            Assert.Equal(0, run.Code);
            Match result = Regex.Match(run.Out, @"^result: (\d+) passed, (\d+) failed$", RegexOptions.Multiline);
            Assert.True(result.Success, run.Out);
            int passed = int.Parse(result.Groups[1].Value, CultureInfo.InvariantCulture);
            Assert.True(passed >= 2, "the IO module runs at least its two checks");

            ProcessStartInfo start = new(Python()) { RedirectStandardOutput = true, RedirectStandardError = true };
            start.ArgumentList.Add(Path.Combine(RepositoryRoot(), "tools", "ci-summary.py"));
            start.ArgumentList.Add("--suite");
            start.ArgumentList.Add("aot=" + directory);
            Outcome summary = Execute(start, 60);
            Assert.Equal(0, summary.Code);
            Assert.Contains($"| aot | {passed} | {passed} | 0 | 0 |", summary.Out);
        }
        finally
        {
            Delete(root);
        }
    }

    private static string Python()
    {
        foreach (string name in new[] { "python3", "python" })
        {
            try
            {
                ProcessStartInfo probe = new(name, "--version") { RedirectStandardOutput = true, RedirectStandardError = true };
                if (Execute(probe, 20).Code == 0)
                    return name;
            }
            catch (System.ComponentModel.Win32Exception) { }
        }
        Assert.Skip("no Python interpreter on this host");
        return "";
    }

    // ---------------------------------------------------------------- A4

    public static TheoryData<string> BadCommandLines =>
        [
            "--bogus",
            "--module",
            "--expect",
            "--results",
            "--minimum-expected-checks",
            "--expect v64",
            "--expect v128,v64",
            "--minimum-expected-checks -1",
            "--module IO --unknown-option",
        ];

    [Theory(
        DisplayName = "A4: a bad command line prints one usage line on standard error, exits 2, runs nothing, writes no results file"
    )]
    [MemberData(nameof(BadCommandLines))]
    public void a4_bad_command_line(string line)
    {
        string root = NewDirectory();
        try
        {
            string file = Path.Combine(root, "sub", "aot.trx");
            string[] arguments = ["--results", file, .. line.Split(' ')];
            List<string> ran = [];

            Outcome hosted = Host(arguments, [Fake("IO", "one", ran: ran)]);
            Assert.Equal(2, hosted.Code);
            Assert.Single(hosted.ErrLines);
            Assert.StartsWith("usage:", hosted.ErrLines[0]);
            Assert.Equal("", hosted.Out);
            Assert.Empty(ran);
            Assert.False(File.Exists(file));
            Assert.False(Directory.Exists(Path.GetDirectoryName(file)));

            Outcome app = App(arguments);
            Assert.Equal(2, app.Code);
            Assert.Single(app.ErrLines);
            Assert.StartsWith("usage:", app.ErrLines[0]);
            Assert.Equal("", app.Out);
            Assert.False(File.Exists(file));
        }
        finally
        {
            Delete(root);
        }
    }

    // ---------------------------------------------------------------- A5

    [Fact(DisplayName = "A5: a run whose checks all pass exits 0 with a pass line each and the result line")]
    public void a5_all_passing_run_exits_0()
    {
        Outcome outcome = Host([], [Fake("IO", "crc"), Fake("IO/Bits", "round trip")]);
        Assert.Equal(0, outcome.Code);
        string[] lines = outcome.OutLines;
        Assert.Equal("darkraise-aot: linux-x64, Vector128+ Vector256-, Ssse3+ Sse41+ Avx2-, 2 checks", lines[0]);
        Assert.Matches(@"^pass IO crc \d+\.\d\d s$", lines[1]);
        Assert.Matches(@"^pass IO/Bits round trip \d+\.\d\d s$", lines[2]);
        Assert.Equal("result: 2 passed, 0 failed", lines[3]);
        Assert.Equal(4, lines.Length);
    }

    [Fact(
        DisplayName = "A5: a failing and a throwing check print FAIL, the indented message and the result line, the rest still run, exit 1"
    )]
    public void a5_failing_and_throwing_checks_do_not_stop_the_run()
    {
        List<string> ran = [];
        Outcome outcome = Host(
            [],
            [
                Fake("IO", "first", ran: ran),
                Fake("IO", "requires", c => c.Require(false, "value differs: 1 / 2"), ran),
                Fake("IO", "throws", _ => throw new InvalidOperationException("boom"), ran),
                Fake("IO", "last", ran: ran),
            ]
        );

        Assert.Equal(1, outcome.Code);
        Assert.Equal(["IO first", "IO requires", "IO throws", "IO last"], ran);
        string[] lines = outcome.OutLines;
        Assert.Matches(@"^pass IO first \d+\.\d\d s$", lines[1]);
        Assert.Matches(@"^FAIL IO requires \d+\.\d\d s$", lines[2]);
        Assert.Equal("  value differs: 1 / 2", lines[3]);
        Assert.Matches(@"^FAIL IO throws \d+\.\d\d s$", lines[4]);
        Assert.StartsWith("  ", lines[5]);
        Assert.Contains("boom", lines[5]);
        Assert.Matches(@"^pass IO last \d+\.\d\d s$", lines[6]);
        Assert.Equal("result: 2 passed, 2 failed", lines[7]);
        Assert.Equal(8, lines.Length);
    }

    [Fact(DisplayName = "A5: before every check, start <module> <name> is written to standard error and flushed")]
    public void a5_start_line_is_on_standard_error_before_each_check()
    {
        RecordingWriter output = new();
        RecordingWriter error = new();
        List<string> atStart = [];
        Check Watching(string module, string name) => new(module, name, _ => atStart.Add($"{error.Flushes}|{error}"));
        int code = CheckHost.Run(
            [],
            [Watching("IO", "one"), Watching("Imaging/Pixels", "two words")],
            V128Only,
            output,
            error,
            () => DateTimeOffset.UnixEpoch
        );

        Assert.Equal(0, code);
        Assert.Equal(2, atStart.Count);
        Assert.EndsWith("start IO one\n", atStart[0].Split('|', 2)[1]);
        Assert.True(
            int.Parse(atStart[0].Split('|', 2)[0], CultureInfo.InvariantCulture) >= 1,
            "the first start line was not flushed"
        );
        Assert.EndsWith("start IO one\nstart Imaging/Pixels two words\n", atStart[1].Split('|', 2)[1]);
        Assert.True(
            int.Parse(atStart[1].Split('|', 2)[0], CultureInfo.InvariantCulture) >= 2,
            "the second start line was not flushed"
        );
    }

    [Fact(DisplayName = "A5: seconds use the invariant culture with two decimals")]
    public void a5_seconds_are_invariant()
    {
        CultureInfo before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            Outcome outcome = Host([], [Fake("IO", "one")]);
            Assert.Matches(@"^pass IO one \d+\.\d\d s$", outcome.OutLines[1]);
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Fact(DisplayName = "A5: the real app exits 0 for a passing module and 1 when --expect none meets accelerated widths")]
    public void a5_real_app_exit_codes()
    {
        Outcome run = App(["--module", "IO/Bits"]);
        Assert.Equal(0, run.Code);
        Assert.Contains("start IO/Bits", run.Err);
        Assert.Matches(@"(?m)^pass IO/Bits ", run.Out);

        Outcome expectMismatch = App(["--module", "IO/Bits", "--expect", "none"]);
        Assert.Equal(Vector128.IsHardwareAccelerated || Vector256.IsHardwareAccelerated ? 1 : 0, expectMismatch.Code);
    }

    // ---------------------------------------------------------------- A6, A7

    public static TheoryData<string> RegisteredChecks()
    {
        TheoryData<string> data = [];
        foreach (Check check in CheckRegistry.All)
            data.Add(check.Module + "|" + check.Name);
        return data;
    }

    [Fact(DisplayName = "A6: registered checks are unique by module and name")]
    public void a6_checks_are_unique()
    {
        Assert.NotEmpty(CheckRegistry.All);
        Assert.Equal(CheckRegistry.All.Count, CheckRegistry.All.Select(c => c.Module + "|" + c.Name).Distinct().Count());
    }

    [Theory(DisplayName = "A6: every registered check passes under the JIT through CheckHost")]
    [MemberData(nameof(RegisteredChecks))]
    public void a6_every_registered_check_passes(string key)
    {
        Check check = CheckRegistry.All.Single(c => c.Module + "|" + c.Name == key);
        Outcome outcome = Host([], [check], Platform.Current());
        Assert.True(outcome.Code == 0, key + ": " + outcome.Out + outcome.Err);
    }

    [Fact(DisplayName = "A7: the IO, Bits, Compression, Containers, codec, pixel and engine modules have checks")]
    public void a7_the_module_checks_exist()
    {
        string[] modules = [.. CheckRegistry.All.Select(c => c.Module).Distinct()];
        foreach (
            string expected in new[]
            {
                "IO",
                "IO/Bits",
                "IO/Compression",
                "IO/Containers",
                "Imaging/Codecs/Png",
                "Imaging/Codecs/Bmp",
                "Imaging/Codecs/Gif",
                "Imaging/Codecs",
                "Imaging/Pixels",
                "Imaging",
            }
        )
            Assert.Contains(expected, modules);
    }

    [Fact(DisplayName = "A7: every non-abstract IImageCodec in core has a check in its codec folder's module")]
    public void a7_every_codec_has_a_check()
    {
        Type[] codecs =
        [
            .. typeof(IImageCodec)
                .Assembly.GetTypes()
                .Where(t => typeof(IImageCodec).IsAssignableFrom(t) && t is { IsAbstract: false, IsInterface: false }),
        ];
        Assert.NotEmpty(codecs);
        foreach (Type codec in codecs)
        {
            string folder = "Imaging/Codecs/" + codec.Namespace!.Split('.')[^1];
            Assert.True(CheckRegistry.All.Any(c => c.Module == folder), $"{codec.FullName}: no check has the module {folder}");
        }
    }

    [Fact(DisplayName = "A7: the PNG checks cover every pixel format the PNG encoder accepts")]
    public void a7_png_checks_cover_every_encode_format()
    {
        PixelFormat[] formats = [.. new Darkraise.Imaging.Codecs.Png.PngCodec().EncodeFormats];
        Assert.NotEmpty(formats);
        string[] names = [.. CheckRegistry.All.Where(c => c.Module == "Imaging/Codecs/Png").Select(c => c.Name)];
        foreach (PixelFormat format in formats)
            Assert.True(
                names.Any(n => n.StartsWith(format.ToString() + " ", StringComparison.Ordinal)),
                $"no PNG check for {format}; checks: {string.Join("; ", names)}"
            );
    }

    // ---------------------------------------------------------------- A8

    private static readonly Dictionary<short, OpCode> OpCodeTable = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(f => (OpCode)f.GetValue(null)!)
        .ToDictionary(o => o.Value);

    private const BindingFlags AllDeclared =
        BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

    private static IEnumerable<MethodBase> MethodsOf(Type type) =>
        type.GetMethods(AllDeclared).Cast<MethodBase>().Concat(type.GetConstructors(AllDeclared));

    private static IEnumerable<MemberInfo> Members(MethodBase method)
    {
        byte[]? il;
        try
        {
            il = method.GetMethodBody()?.GetILAsByteArray();
        }
        catch (Exception)
        {
            yield break;
        }
        if (il is null)
            yield break;

        Type[]? typeArguments = method.DeclaringType is { IsGenericType: true } owner ? owner.GetGenericArguments() : null;
        Type[]? methodArguments = method.IsGenericMethod ? method.GetGenericArguments() : null;
        int i = 0;
        while (i < il.Length)
        {
            OpCode op;
            if (il[i] == 0xFE)
            {
                op = OpCodeTable[unchecked((short)(0xFE00 | il[i + 1]))];
                i += 2;
            }
            else
            {
                op = OpCodeTable[il[i]];
                i++;
            }

            switch (op.OperandType)
            {
                case OperandType.InlineNone:
                    break;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar:
                    i += 1;
                    break;
                case OperandType.InlineVar:
                    i += 2;
                    break;
                case OperandType.InlineI8:
                case OperandType.InlineR:
                    i += 8;
                    break;
                case OperandType.InlineSwitch:
                    i += 4 + (4 * BitConverter.ToInt32(il, i));
                    break;
                case OperandType.InlineField:
                case OperandType.InlineMethod:
                case OperandType.InlineTok:
                case OperandType.InlineType:
                    int token = BitConverter.ToInt32(il, i);
                    i += 4;
                    MemberInfo? member = null;
                    try
                    {
                        member = method.Module.ResolveMember(token, typeArguments, methodArguments);
                    }
                    catch (ArgumentException) { }
                    catch (BadImageFormatException) { }
                    if (member is not null)
                        yield return member;
                    break;
                default:
                    i += 4;
                    break;
            }
        }
    }

    private static IEnumerable<Type> TypesReferenced(MethodBase method)
    {
        foreach (ParameterInfo parameter in method.GetParameters())
            yield return parameter.ParameterType;
        if (method is MethodInfo { ReturnType: { } returnType })
            yield return returnType;
        foreach (LocalVariableInfo local in method.GetMethodBody()?.LocalVariables ?? [])
            yield return local.LocalType;
        foreach (MemberInfo member in Members(method))
        {
            switch (member)
            {
                case Type type:
                    yield return type;
                    break;
                case FieldInfo field:
                    if (field.DeclaringType is not null)
                        yield return field.DeclaringType;
                    yield return field.FieldType;
                    break;
                case MethodBase callee:
                    if (callee.DeclaringType is not null)
                        yield return callee.DeclaringType;
                    foreach (ParameterInfo parameter in callee.GetParameters())
                        yield return parameter.ParameterType;
                    if (callee is MethodInfo { ReturnType: { } calleeReturn })
                        yield return calleeReturn;
                    break;
            }
        }
    }

    private static IEnumerable<Type> Flatten(Type type)
    {
        Type current = type;
        while (current.HasElementType)
            current = current.GetElementType()!;
        yield return current;
        if (current.IsGenericType)
        {
            foreach (Type argument in current.GetGenericArguments())
            {
                foreach (Type inner in Flatten(argument))
                    yield return inner;
            }
        }
    }

    private static Type Outermost(Type type)
    {
        while (type.DeclaringType is not null)
            type = type.DeclaringType;
        return type;
    }

    private static Type[] AllTypes(Assembly assembly) => assembly.GetTypes();

    [Fact(
        DisplayName = "A8: with CheckContext's whole temp-directory lifecycle exempt (CreateTempDirectory, WriteFile and Dispose), nothing else offends"
    )]
    public void a8_nothing_but_the_temp_directory_lifecycle_offends()
    {
        List<string> offences = FileAndNetworkReferences(exemptCheckContext: ["CreateTempDirectory", "WriteFile", "Dispose"]);
        Assert.True(offences.Count == 0, string.Join(Environment.NewLine, offences));
    }

    private static List<string> FileAndNetworkReferences(string[] exemptCheckContext)
    {
        string[] forbidden =
        [
            "System.IO.File",
            "System.IO.FileStream",
            "System.IO.Directory",
            "System.IO.FileInfo",
            "System.IO.DirectoryInfo",
        ];
        Assembly app = typeof(CheckRegistry).Assembly;
        List<string> offences = [];
        foreach (Type type in AllTypes(app))
        {
            string outer = Outermost(type).Name;
            if (outer is "Program")
                continue;
            foreach (MethodBase method in MethodsOf(type))
            {
                if (outer == "CheckContext" && exemptCheckContext.Contains(method.Name))
                    continue;
                foreach (Type referenced in TypesReferenced(method).SelectMany(Flatten).Distinct())
                {
                    string name = referenced.FullName ?? "";
                    if (
                        forbidden.Contains(name)
                        || (
                            name.StartsWith("System.Net.", StringComparison.Ordinal)
                            && CheckIsolationTests.Reaches(outer, referenced)
                        )
                    )
                        offences.Add($"{type.FullName}.{method.Name} references {name}");
                }
            }
            foreach (FieldInfo field in type.GetFields(AllDeclared))
            {
                foreach (Type referenced in Flatten(field.FieldType))
                {
                    string name = referenced.FullName ?? "";
                    if (
                        forbidden.Contains(name)
                        || (
                            name.StartsWith("System.Net.", StringComparison.Ordinal)
                            && CheckIsolationTests.Reaches(outer, referenced)
                        )
                    )
                        offences.Add($"{type.FullName}.{field.Name} is a {name}");
                }
            }
        }
        return [.. offences.Distinct()];
    }

    [Fact(DisplayName = "A8: the scan sees a file reference where one exists")]
    public void a8_the_scan_is_sensitive()
    {
        MethodInfo reader = typeof(AcceptanceFakeFileReader).GetMethod(nameof(AcceptanceFakeFileReader.Read), AllDeclared)!;
        Assert.Contains("System.IO.File", TypesReferenced(reader).SelectMany(Flatten).Select(t => t.FullName));
    }

    [Fact(DisplayName = "A8: every EngineOptions the app builds sets ScratchDirectory, Recovery and RecoveryDirectory")]
    public void a8_engine_options_always_set_scratch_and_recovery_directories()
    {
        Assembly app = typeof(CheckRegistry).Assembly;
        List<(Type Type, MethodBase Method, MemberInfo[] Members)> all =
        [
            .. AllTypes(app).SelectMany(t => MethodsOf(t).Select(m => (t, m, Members(m).ToArray()))),
        ];
        HashSet<MethodBase> builders = [];
        foreach ((Type type, MethodBase method, MemberInfo[] members) in all)
        {
            if (!members.OfType<ConstructorInfo>().Any(c => c.DeclaringType?.Name == "EngineOptions"))
                continue;
            builders.Add(method);
            string[] called = [.. members.OfType<MethodBase>().Select(m => $"{m.DeclaringType?.Name}.{m.Name}")];
            Assert.True(
                called.Contains("EngineOptions.set_ScratchDirectory"),
                $"{type.Name}.{method.Name} builds EngineOptions without ScratchDirectory"
            );
            Assert.True(
                called.Contains("EngineOptions.set_Recovery"),
                $"{type.Name}.{method.Name} builds EngineOptions without Recovery"
            );
            Assert.True(
                called.Contains("RecoveryOptions.set_RecoveryDirectory"),
                $"{type.Name}.{method.Name} builds EngineOptions without RecoveryDirectory"
            );
        }
        Assert.True(builders.Count >= 1, "the app builds no EngineOptions at all, so the engine check cannot be isolated");

        foreach ((Type type, MethodBase method, MemberInfo[] members) in all)
        {
            bool createsRuntime = members
                .OfType<MethodBase>()
                .Any(m => m.DeclaringType?.Name == "EngineRuntime" && (m.IsConstructor || m.Name == "Create"));
            if (!createsRuntime)
                continue;
            bool optionsFromABuilder = builders.Contains(method) || members.OfType<MethodBase>().Any(m => builders.Contains(m));
            Assert.True(
                optionsFromABuilder,
                $"{type.Name}.{method.Name} creates an EngineRuntime from options the app did not build with directories"
            );
        }
    }

    [Fact(DisplayName = "A8: the engine check leaves the user profile and the temporary directory as it found them")]
    public void a8_the_engine_check_uses_only_its_temporary_directory()
    {
        string home = NewDirectory();
        string temp = NewDirectory();
        try
        {
            Dictionary<string, string> environment = new()
            {
                ["HOME"] = home,
                ["USERPROFILE"] = home,
                ["LOCALAPPDATA"] = Path.Combine(home, "local"),
                ["APPDATA"] = Path.Combine(home, "roaming"),
                ["XDG_DATA_HOME"] = Path.Combine(home, "data"),
                ["XDG_CACHE_HOME"] = Path.Combine(home, "cache"),
                ["XDG_CONFIG_HOME"] = Path.Combine(home, "config"),
                ["DOTNET_CLI_HOME"] = home,
                ["TMPDIR"] = temp,
                ["TMP"] = temp,
                ["TEMP"] = temp,
            };
            Outcome run = App(["--module", "Imaging", "--minimum-expected-checks", "1"], environment, seconds: 600);
            Assert.True(run.Code == 0, run.Out + run.Err);
            Assert.Matches(@"(?m)^pass Imaging \S", run.Out);
            Assert.Empty(Directory.GetFileSystemEntries(home, "*", SearchOption.AllDirectories));
            Assert.Empty(Directory.GetFileSystemEntries(temp, "*", SearchOption.AllDirectories));
        }
        finally
        {
            Delete(home);
            Delete(temp);
        }
    }

    [Fact(DisplayName = "A2: neither the app nor core carries an assembly- or module-level UnconditionalSuppressMessage (A2)")]
    public void a2_no_assembly_level_suppression_in_either_assembly()
    {
        foreach (Assembly assembly in new[] { typeof(CheckRegistry).Assembly, typeof(IImageCodec).Assembly })
        {
            Assert.Empty(assembly.GetCustomAttributes<System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessageAttribute>());
            foreach (Module module in assembly.GetModules())
                Assert.Empty(module.GetCustomAttributes<System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessageAttribute>());
        }
    }

    // ---------------------------------------------------------------- A9, A10, A21

    private static readonly string[] SimdMethodsNamedInSection34 =
    [
        "JpegIdct.Islow8x8",
        "JpegFdct.Transform",
        "Quantize",
        "JpegColor",
        "JpegResample",
        "YCbCrMatrix",
        "PixelConverter",
        "InvertKernel.ProcessRow",
        "PyramidMath.Downsample2x2",
        "ColorRows.Max",
        "ColorRows.Min",
        "ColorRows.Clamp",
        "ColorRows.Gather",
        "CompiledDevelopPlan.FrontRow",
        "CompiledDevelopPlan.BackRow",
        "SpatialKernels.B3Smooth",
        "SpatialKernels.Gaussian",
        "SpatialKernels.Range3x3",
        "SampleRow",
        "Matrix3.Apply",
    ];

    private static readonly string[] TwelveFiles =
    [
        "CompositeKernels",
        "PyramidMath",
        "ColorRows",
        "CompiledDevelopPlan",
        "SpatialKernels",
        "Sharpening",
        "NoiseReduction",
        "PixelPack",
        "CoarseOps",
        "CoarseResult",
        "SpatialTileRenderer",
        "Matrix3",
    ];

    private static string[] TypesDeclaredIn(string fileName)
    {
        string path = Directory
            .EnumerateFiles(Path.Combine(RepositoryRoot(), "src", "Darkraise"), fileName + ".cs", SearchOption.AllDirectories)
            .Single();
        return
        [
            .. Regex
                .Matches(
                    File.ReadAllText(path),
                    @"(?m)^\s*(?:public |internal )?(?:static |sealed |readonly |abstract |unsafe |partial )*(?:class|struct|record) (\w+)"
                )
                .Select(m => m.Groups[1].Value),
        ];
    }

    private static Type[] RuntimeTypesDeclaredIn(string fileName)
    {
        string[] names = TypesDeclaredIn(fileName);
        return [.. AllTypes(typeof(IImageCodec).Assembly).Where(t => names.Contains(Outermost(t).Name))];
    }

    [Fact(
        DisplayName = "A9: a SIMD check named 'simd <Type>.<Method>' exists for every kernel listed in the spec's section 3.4 and 3.5"
    )]
    public void a9_every_listed_kernel_has_a_simd_check()
    {
        string[] names =
        [
            .. CheckRegistry.All.Where(c => c.Name.StartsWith("simd ", StringComparison.Ordinal)).Select(c => c.Name),
        ];
        foreach (string kernel in SimdMethodsNamedInSection34)
            Assert.True(names.Any(n => n.Contains(kernel, StringComparison.Ordinal)), $"no check named 'simd ...{kernel}...'");
        Assert.True(names.Any(n => n.Contains("h2v1", StringComparison.OrdinalIgnoreCase)), "no h2v1 resampling check");
        Assert.True(names.Any(n => n.Contains("h2v2", StringComparison.OrdinalIgnoreCase)), "no h2v2 resampling check");
        foreach (string file in TwelveFiles.Where(f => f != "SpatialTileRenderer"))
        {
            string[] types = TypesDeclaredIn(file);
            Assert.True(
                names.Any(n => types.Any(t => n.StartsWith("simd " + t + ".", StringComparison.Ordinal))),
                $"{file}.cs: no 'simd <Type>.' check for any of {string.Join(", ", types)}"
            );
        }
    }

    [Fact(DisplayName = "A9: the module of a SIMD check is the folder of its kernel")]
    public void a9_simd_checks_sit_in_the_kernels_folder()
    {
        (string Kernel, string Module)[] expected =
        [
            ("ColorRows", "Imaging/Develop"),
            ("SpatialKernels", "Imaging/Develop"),
            ("CompiledDevelopPlan", "Imaging/Develop"),
            ("PixelPack", "Imaging/Develop"),
            ("CompositeKernels", "Imaging/Compositing"),
            ("PyramidMath", "Imaging/Compositing"),
            ("JpegIdct", "Imaging/Codecs"),
            ("PixelConverter", "Imaging/Pixels"),
        ];
        foreach ((string kernel, string module) in expected)
        {
            Check[] found =
            [
                .. CheckRegistry.All.Where(c =>
                    c.Name.StartsWith("simd ", StringComparison.Ordinal) && c.Name.Contains(kernel, StringComparison.Ordinal)
                ),
            ];
            Assert.NotEmpty(found);
            Assert.All(found, c => Assert.StartsWith(module, c.Module, StringComparison.Ordinal));
        }
    }

    [Fact(DisplayName = "A9: row kernels run every length from 0 to 2S+1")]
    public void a9_lengths_run_from_0_to_2s_plus_1()
    {
        foreach (int step in new[] { 1, 8, 16, 64 })
            Assert.Equal(Enumerable.Range(0, (2 * step) + 2), SimdHarness.Lengths(step));
    }

    [Fact(
        DisplayName = "A9: edge inputs hold both zeros, the infinities, two NaN payloads, the smallest subnormal and the largest finite value"
    )]
    public void a9_edge_inputs()
    {
        float[] mixed = SimdHarness.Floats(new Random(1), 20_000, mixed: true);
        Assert.Equal(20_000, mixed.Length);
        uint[] bits = [.. mixed.Select(BitConverter.SingleToUInt32Bits)];
        Assert.Contains(0x00000000u, bits);
        Assert.Contains(0x80000000u, bits);
        Assert.Contains(0x7F800000u, bits);
        Assert.Contains(0xFF800000u, bits);
        Assert.Contains(0x00000001u, bits);
        Assert.Contains(0x7F7FFFFFu, bits);
        Assert.True(bits.Where(b => (b & 0x7FFFFFFF) > 0x7F800000).Distinct().Count() >= 2, "fewer than two NaN payloads");

        float[] plain = SimdHarness.Floats(new Random(1), 20_000, mixed: false);
        uint[] plainBits = [.. plain.Select(BitConverter.SingleToUInt32Bits)];
        Assert.DoesNotContain(plain, float.IsInfinity);
        Assert.Single(plainBits.Where(b => (b & 0x7FFFFFFF) > 0x7F800000).Distinct());

        Assert.Equal(
            SimdHarness.Floats(new Random(7), 500, true).Select(BitConverter.SingleToUInt32Bits),
            SimdHarness.Floats(new Random(7), 500, true).Select(BitConverter.SingleToUInt32Bits)
        );

        int[] ints = SimdHarness.Integers<int>(new Random(2), 1_000);
        Assert.Contains(int.MinValue, ints);
        Assert.Contains(int.MaxValue, ints);
        byte[] bytes = SimdHarness.Integers<byte>(new Random(2), 1_000);
        Assert.Contains((byte)0, bytes);
        Assert.Contains(byte.MaxValue, bytes);
    }

    [Fact(
        DisplayName = "A9: the equality rule allows another NaN only where Scalar is NaN, in a run with two NaN payloads or an infinity"
    )]
    public void a9_the_equality_rule()
    {
        float nanA = BitConverter.UInt32BitsToSingle(0x7FC00000);
        float nanB = BitConverter.UInt32BitsToSingle(0x7FC12345);
        Assert.Equal(NaNRule.BitExact, SimdHarness.RuleFor([1f, 2f, 3f], moveOrSelect: false));
        Assert.Equal(NaNRule.BitExact, SimdHarness.RuleFor([1f, nanA, nanA], moveOrSelect: false));
        Assert.Equal(NaNRule.NaNWhereScalarIsNaN, SimdHarness.RuleFor([1f, nanA, nanB], moveOrSelect: false));
        Assert.Equal(NaNRule.NaNWhereScalarIsNaN, SimdHarness.RuleFor([nanA, float.PositiveInfinity], moveOrSelect: false));
        Assert.Equal(NaNRule.BitExact, SimdHarness.RuleFor([float.PositiveInfinity, 1f], moveOrSelect: false));
        Assert.Equal(NaNRule.BitExact, SimdHarness.RuleFor([nanA, nanB, float.PositiveInfinity], moveOrSelect: true));

        using CheckContext context = new();
        float[] scalar = [1f, nanA, 3f];
        SimdHarness.Agree<float>(context, "k", SimdWidth.V128, scalar, [1f, nanB, 3f], NaNRule.NaNWhereScalarIsNaN);
        Assert.Throws<CheckFailedException>(() =>
            SimdHarness.Agree<float>(context, "k", SimdWidth.V128, scalar, [1f, nanB, 3f], NaNRule.BitExact)
        );
        Assert.Throws<CheckFailedException>(() =>
            SimdHarness.Agree<float>(context, "k", SimdWidth.V128, scalar, [1f, 7f, 3f], NaNRule.NaNWhereScalarIsNaN)
        );
        Assert.Throws<CheckFailedException>(() =>
            SimdHarness.Agree<float>(context, "k", SimdWidth.V128, [1f, 2f, 3f], [1f, nanA, 3f], NaNRule.NaNWhereScalarIsNaN)
        );
        Assert.Throws<CheckFailedException>(() =>
            SimdHarness.Agree<float>(context, "k", SimdWidth.V256, [0f, 2f], [-0f, 2f], NaNRule.NaNWhereScalarIsNaN)
        );
    }

    private static void FakeSimdCheck(CheckContext context, Action<SimdWidth, ReadOnlySpan<float>, Span<float>> kernel)
    {
        const string label = "fake.Copy";
        foreach (int length in SimdHarness.Lengths(8))
        {
            float[] input = SimdHarness.Floats(context.Random(length), length, mixed: false);
            float[]? scalarOutput = null;
            foreach (SimdWidth width in SimdHarness.Widths)
            {
                Guarded<float> source = Guarded<float>.Copy(input);
                Guarded<float> destination = Guarded<float>.Zeroed(length);
                kernel(width, source.Body, destination.Body);
                SimdHarness.Intact(context, label, width, destination);
                SimdHarness.Unchanged(context, label, width, source, input);
                if (width == SimdWidth.Scalar)
                    scalarOutput = destination.Body.ToArray();
                else
                    SimdHarness.Agree<float>(
                        context,
                        label,
                        width,
                        scalarOutput!,
                        destination.Body,
                        SimdHarness.RuleFor(input, moveOrSelect: true)
                    );
            }
        }
    }

    private static void GoodKernel(SimdWidth width, ReadOnlySpan<float> source, Span<float> destination) =>
        source.CopyTo(destination);

    [Fact(DisplayName = "A21: a correct fake kernel passes the harness")]
    public void a21_a_correct_kernel_passes()
    {
        using CheckContext context = new();
        FakeSimdCheck(context, GoodKernel);
    }

    [Fact(DisplayName = "A21: a kernel that writes one element past its destination fails")]
    public void a21_a_write_one_element_past_the_destination_fails()
    {
        using CheckContext context = new();
        CheckFailedException failure = Assert.Throws<CheckFailedException>(() =>
            FakeSimdCheck(
                context,
                (width, source, destination) =>
                {
                    source.CopyTo(destination);
                    if (width == SimdWidth.V128 && destination.Length > 0)
                        Unsafe.Add(ref MemoryMarshalReference(destination), destination.Length) = 1f;
                }
            )
        );
        Assert.Contains("V128", failure.Message);
        Assert.Contains("outside", failure.Message);
    }

    [Fact(DisplayName = "A21: a kernel that changes its source fails")]
    public void a21_a_changed_source_fails()
    {
        using CheckContext context = new();
        CheckFailedException failure = Assert.Throws<CheckFailedException>(() =>
            FakeSimdCheck(
                context,
                (width, source, destination) =>
                {
                    source.CopyTo(destination);
                    if (width == SimdWidth.V256 && source.Length > 0)
                        Unsafe.AsRef(in source[0]) = 123f;
                }
            )
        );
        Assert.Contains("V256", failure.Message);
        Assert.Contains("source", failure.Message);
    }

    [Fact(DisplayName = "A21: a kernel that differs from Scalar in one lane fails")]
    public void a21_a_differing_lane_fails()
    {
        using CheckContext context = new();
        CheckFailedException failure = Assert.Throws<CheckFailedException>(() =>
            FakeSimdCheck(
                context,
                (width, source, destination) =>
                {
                    source.CopyTo(destination);
                    if (width == SimdWidth.V128 && destination.Length > 5)
                        destination[5] = BitConverter.UInt32BitsToSingle(BitConverter.SingleToUInt32Bits(destination[5]) ^ 1u);
                }
            )
        );
        Assert.Contains("V128", failure.Message);
        Assert.Contains("element 5", failure.Message);
    }

    private static ref float MemoryMarshalReference(Span<float> span) =>
        ref System.Runtime.InteropServices.MemoryMarshal.GetReference(span);

    private static bool References(MethodBase method, Type genericDefinition) =>
        TypesReferenced(method)
            .SelectMany(Flatten)
            .Any(t => t.IsGenericType ? t.GetGenericTypeDefinition() == genericDefinition : t == genericDefinition);

    private static MethodBase[] MethodsInFile(string file) => [.. RuntimeTypesDeclaredIn(file).SelectMany(MethodsOf)];

    [Fact(
        DisplayName = "A10: each of the twelve engine files has a Vector128 path, a SimdChecks entry and no bool vectorize parameter left"
    )]
    public void a10_the_twelve_files_have_a_vector128_path()
    {
        foreach (string file in TwelveFiles)
        {
            MethodBase[] methods = MethodsInFile(file);
            Assert.NotEmpty(methods);
            Assert.DoesNotContain(
                methods,
                m => m.GetParameters().Any(p => p.Name == "vectorize" && p.ParameterType == typeof(bool))
            );

            if (file == "SpatialTileRenderer")
            {
                Assert.DoesNotContain(
                    methods,
                    m => Members(m).OfType<MethodInfo>().Any(c => c.Name == "get_IsHardwareAccelerated")
                );
                continue;
            }

            Assert.True(methods.Any(m => References(m, typeof(Vector128<>))), $"{file}.cs: no method references Vector128<T>");
            string[] types = TypesDeclaredIn(file);
            Assert.True(
                CheckRegistry.All.Any(c => types.Any(t => c.Name.StartsWith("simd " + t + ".", StringComparison.Ordinal))),
                $"{file}.cs: no SimdChecks entry"
            );
        }
    }

    [Fact(DisplayName = "A10: every method in those files that references Vector256<T> has a Vector128 body, itself or a twin")]
    public void a10_every_256_bit_body_has_a_128_bit_twin()
    {
        List<string> missing = [];
        foreach (string file in TwelveFiles)
        {
            foreach (Type type in RuntimeTypesDeclaredIn(file).Where(t => t.DeclaringType is null))
            {
                MethodBase[] methods = [.. MethodsOf(type)];
                foreach (
                    MethodBase method in methods.Where(m =>
                        References(m, typeof(Vector256<>)) && !References(m, typeof(Vector128<>))
                    )
                )
                {
                    bool twin = methods.Any(m =>
                        m != method
                        && References(m, typeof(Vector128<>))
                        && (
                            m.Name == method.Name
                            || m.Name == method.Name + "128"
                            || m.Name == method.Name.Replace("256", "128", StringComparison.Ordinal)
                        )
                    );
                    if (!twin)
                        missing.Add($"{type.Name}.{method.Name}");
                }
            }
        }
        Assert.True(missing.Count == 0, "256-bit bodies without a 128-bit body: " + string.Join(", ", missing));
    }

    private static string Key(MethodBase method) => $"{method.Module.ModuleVersionId}:{method.MetadataToken}";

    [Fact(DisplayName = "A10: every Vector128 method in those files is reachable from an internal method that takes SimdWidth")]
    public void a10_the_vector128_paths_are_reachable_through_a_simd_width_entry_point()
    {
        Assembly core = typeof(IImageCodec).Assembly;
        Dictionary<string, MethodBase> byKey = [];
        Dictionary<string, HashSet<string>> calls = [];
        foreach (MethodBase method in AllTypes(core).SelectMany(MethodsOf))
        {
            byKey[Key(method)] = method;
            calls[Key(method)] = [.. Members(method).OfType<MethodBase>().Select(Key)];
        }

        Queue<string> pending = new(
            byKey
                .Where(p => !p.Value.IsPrivate && p.Value.GetParameters().Any(x => x.ParameterType == typeof(SimdWidth)))
                .Select(p => p.Key)
        );
        Assert.NotEmpty(pending);
        HashSet<string> reached = [.. pending];
        while (pending.TryDequeue(out string? key))
        {
            foreach (string callee in calls[key].Where(c => calls.ContainsKey(c)))
            {
                if (reached.Add(callee))
                    pending.Enqueue(callee);
            }
        }

        List<string> unreachable = [];
        foreach (string file in TwelveFiles.Where(f => f != "SpatialTileRenderer"))
        {
            foreach (
                MethodBase method in MethodsInFile(file)
                    .Where(m => m is not ConstructorInfo && References(m, typeof(Vector128<>)))
            )
            {
                if (!reached.Contains(Key(method)))
                    unreachable.Add($"{method.DeclaringType?.Name}.{method.Name}");
            }
        }
        Assert.True(
            unreachable.Count == 0,
            "Vector128 methods no SimdWidth entry point reaches: " + string.Join(", ", unreachable)
        );
    }

    // ---------------------------------------------------------------- A11

    // SimdSupport, the probe of the Remote module's kernels, whose layer table does not let them name SimdSupport
    // (Remote module design, section 4.5), and that of the Inference module, whose kernels have a width of 512 bits.
    private static readonly string[] FlagProbes =
    [
        "Darkraise.Imaging.Pixels.SimdSupport",
        "Darkraise.Inference.Cpu.CpuFeatures",
        "Darkraise.Remote.Cryptography.KernelAcceleration",
    ];

    private static string[] FlagReaders(Assembly core)
    {
        SortedSet<string> readers = new(StringComparer.Ordinal);
        foreach (Type type in AllTypes(core))
        {
            foreach (MethodBase method in MethodsOf(type))
            {
                bool reads = Members(method)
                    .OfType<MethodInfo>()
                    .Any(m =>
                        m.Name == "get_IsHardwareAccelerated"
                        && (m.DeclaringType == typeof(Vector128) || m.DeclaringType == typeof(Vector256))
                    );
                if (reads)
                    readers.Add(Outermost(type).FullName!);
            }
        }
        return [.. readers];
    }

    [Fact(
        DisplayName = "A11: no core method outside the three probes reads Vector128.IsHardwareAccelerated or Vector256.IsHardwareAccelerated"
    )]
    public void a11_only_the_three_probes_read_the_flags()
    {
        string[] readers = FlagReaders(typeof(IImageCodec).Assembly);
        string[] unread = [.. FlagProbes.Except(readers)];
        Assert.True(unread.Length == 0, "the scan cannot be trusted, it did not find " + string.Join(", ", unread));
        string[] others = [.. readers.Except(FlagProbes)];
        Assert.True(others.Length == 0, "readers outside the probes: " + string.Join(", ", others));
    }

    [Fact(DisplayName = "A11: the scan finds a reader in a fake type")]
    public void a11_the_scan_is_sensitive()
    {
        MethodInfo method = typeof(AcceptanceFakeFlagReader).GetMethod(nameof(AcceptanceFakeFlagReader.Wide), AllDeclared)!;
        Assert.Contains(
            Members(method).OfType<MethodInfo>(),
            m => m.Name == "get_IsHardwareAccelerated" && m.DeclaringType == typeof(Vector256)
        );
    }

    // ---------------------------------------------------------------- A12

    private const string Reason = "options only";

    [Fact(DisplayName = "A12: the module guard names a folder with no covering check and no allowlist entry")]
    public void a12_the_module_guard_names_an_uncovered_folder()
    {
        string source = NewDirectory();
        try
        {
            Directory.CreateDirectory(Path.Combine(source, "Root", "A", "B"));
            Directory.CreateDirectory(Path.Combine(source, "Root", "C"));
            Directory.CreateDirectory(Path.Combine(source, "Plain"));
            File.WriteAllText(
                Path.Combine(source, "Root", ".editorconfig"),
                "[*.cs]\ndotnet_diagnostic.CS1591.severity = error\n"
            );
            File.WriteAllText(Path.Combine(source, "Root", "A", "One.cs"), "class One {}");
            File.WriteAllText(Path.Combine(source, "Root", "A", "B", "Two.cs"), "class Two {}");
            File.WriteAllText(Path.Combine(source, "Plain", "Three.cs"), "class Three {}");

            IReadOnlyList<string> folders = ModuleGuard.Folders(source);
            Assert.Contains("Root/A", folders);
            Assert.Contains("Root/A/B", folders);
            Assert.Contains("Imaging", folders);
            Assert.DoesNotContain("Root/C", folders);
            Assert.DoesNotContain("Plain", folders);

            IReadOnlyList<string> problems = ModuleGuard.Problems(
                folders,
                ["Root/A", "Imaging"],
                new Dictionary<string, string>()
            );
            Assert.Contains(problems, p => p.Contains("Root/A/B", StringComparison.Ordinal));
            Assert.DoesNotContain(problems, p => p.Contains("Imaging", StringComparison.Ordinal));
            Assert.DoesNotContain(problems, p => p.StartsWith("Root/A:", StringComparison.Ordinal));

            Assert.Empty(ModuleGuard.Problems(folders, ["Root/A/B", "Imaging"], new Dictionary<string, string>()));
            Assert.Empty(
                ModuleGuard.Problems(folders, ["Root/A", "Imaging"], new Dictionary<string, string> { ["Root/A/B"] = Reason })
            );
        }
        finally
        {
            Delete(source);
        }
    }

    [Fact(
        DisplayName = "A12: a check of a deeper engine folder does not cover Imaging; only a check whose module is exactly Imaging does"
    )]
    public void a12_imaging_needs_its_own_check()
    {
        IReadOnlyList<string> problems = ModuleGuard.Problems(
            ["Imaging"],
            ["Imaging/Codecs/Png", "Imaging/Pixels"],
            new Dictionary<string, string>()
        );
        Assert.Contains(problems, p => p.Contains("Imaging", StringComparison.Ordinal));
        Assert.Empty(ModuleGuard.Problems(["Imaging"], ["Imaging"], new Dictionary<string, string>()));
    }

    [Fact(DisplayName = "A12: the guard names a codec type the codec checks do not list")]
    public void a12_the_guard_names_an_unlisted_codec()
    {
        IReadOnlyList<string> problems = ModuleGuard.UnlistedCodecs([typeof(AcceptanceFakeCodec)], []);
        Assert.Contains(problems, p => p.Contains(nameof(AcceptanceFakeCodec), StringComparison.Ordinal));
        Assert.Empty(ModuleGuard.UnlistedCodecs([typeof(AcceptanceFakeCodec)], [typeof(AcceptanceFakeCodec)]));
    }

    [Fact(DisplayName = "A12: with the options-only folders allowlisted, core's real module folders are all covered")]
    public void a12_the_real_folders_are_covered()
    {
        string source = Path.Combine(RepositoryRoot(), "src", "Darkraise");
        IReadOnlyList<string> folders = ModuleGuard.Folders(source);
        foreach (string expected in new[] { "IO", "Imaging", "Imaging/Codecs", "Imaging/Pixels" })
            Assert.Contains(expected, folders);
        Dictionary<string, string> allowlist = new()
        {
            ["Data"] = "the data module's own app",
            ["Jobs/Storage/Database"] = "the data module's own app",
            ["Remote/Connections"] = "its tests run natively in darkraise-core-tests",
            ["Remote/Sftp"] = "its tests run natively in darkraise-core-tests",
            ["Remote/Ssh"] = "its tests run natively in darkraise-core-tests",
            ["Remote/Telnet"] = "its tests run natively in darkraise-core-tests",
            ["Imaging/Codecs/Avif/Av1/Bitstream"] = "an AV1 encoder stage: AvifChecks' pinned encodes run it end to end",
            ["Imaging/Codecs/Avif/Av1/Coefficients"] = "an AV1 encoder stage: AvifChecks' pinned encodes run it end to end",
            ["Imaging/Codecs/Avif/Av1/Entropy"] = "an AV1 encoder stage: AvifChecks' pinned encodes run it end to end",
            ["Imaging/Codecs/Avif/Av1/Filters"] = "an AV1 encoder stage: AvifChecks' pinned encodes run it end to end",
            ["Imaging/Codecs/Avif/Av1/Intra"] = "an AV1 encoder stage: AvifChecks' pinned encodes run it end to end",
            ["Imaging/Codecs/Avif/Av1/Quant"] = "an AV1 encoder stage: AvifChecks' pinned encodes run it end to end",
            ["Imaging/Codecs/Avif/Av1/Rd"] = "an AV1 encoder stage: AvifChecks' pinned encodes run it end to end",
            ["Imaging/Codecs/Avif/Av1/Search"] = "an AV1 encoder stage: AvifChecks' pinned encodes run it end to end",
            ["Imaging/Codecs/Avif/Av1/Transform"] = "an AV1 encoder stage: AvifChecks' pinned encodes run it end to end",
            ["Imaging/Codecs/Avif/Container"] = "an AV1 encoder stage: AvifChecks' pinned encodes run it end to end",
            ["Imaging/Codecs/Heic/Hevc/Bitstream"] = "an HEVC stage: HeicChecks decodes through it end to end (HEIC D16)",
            ["Imaging/Codecs/Heic/Hevc/Entropy"] = "an HEVC stage: HeicChecks decodes through it end to end (HEIC D16)",
            ["Imaging/Codecs/Heic/Hevc/Filters"] = "an HEVC stage: HeicChecks decodes through it end to end (HEIC D16)",
            ["Imaging/Codecs/Heic/Hevc/Inter"] = "the motion of HEVC as video: the native check Video/Hevc decodes through it",
            ["Imaging/Codecs/Heic/Hevc/Intra"] = "an HEVC stage: HeicChecks decodes through it end to end (HEIC D16)",
            ["Imaging/Codecs/Heic/Hevc/Syntax"] = "an HEVC stage: HeicChecks decodes through it end to end (HEIC D16)",
            ["Imaging/Codecs/Heic/Hevc/Transform"] = "an HEVC stage: HeicChecks decodes through it end to end (HEIC D16)",
            ["Imaging/Codecs/JpegXl/Bitstream"] = "a JPEG XL decoder stage: JpegXlChecks' decodes run it end to end",
            ["Imaging/Codecs/JpegXl/Color"] = "a JPEG XL decoder stage: JpegXlChecks' decodes run it end to end",
            ["Imaging/Codecs/JpegXl/Container"] = "a JPEG XL decoder stage: JpegXlChecks' decodes run it end to end",
            ["Imaging/Codecs/JpegXl/Encoding/Bitstream"] =
                "a JPEG XL encoder stage: JpegXlEncodeChecks' encodes run it end to end",
            ["Imaging/Codecs/JpegXl/Encoding/Simd"] = "a JPEG XL encoder stage: JpegXlEncodeChecks' encodes run it end to end",
            ["Imaging/Codecs/JpegXl/Frames"] = "a JPEG XL decoder stage: JpegXlChecks' decodes run it end to end",
            ["Imaging/Codecs/JpegXl/Jpeg"] = "a JPEG XL decoder stage: JpegXlChecks' decodes run it end to end",
            ["Imaging/Codecs/JpegXl/Modular"] = "a JPEG XL decoder stage: JpegXlChecks' decodes run it end to end",
            ["Imaging/Codecs/JpegXl/Render"] = "a JPEG XL decoder stage: JpegXlChecks' decodes run it end to end",
            ["Imaging/Codecs/JpegXl/VarDct"] = "a JPEG XL decoder stage: JpegXlChecks' decodes run it end to end",
            ["Imaging/Formats/Raw/Cameras"] = "a stage of the camera raw decoder: RawChecks' decodes run it end to end",
            ["Imaging/Formats/Raw/Compression"] = "a stage of the camera raw decoder: RawChecks' decodes run it end to end",
            ["Imaging/Formats/Raw/Correction"] = "a stage of the camera raw decoder: RawChecks' decodes run it end to end",
            ["Imaging/Formats/Raw/Demosaic"] = "a stage of the camera raw decoder: RawChecks' decodes run it end to end",
            ["Imaging/Formats/Raw/Dng"] = "a stage of the camera raw decoder: RawChecks' decodes run it end to end",
        };
        IReadOnlyList<string> problems = ModuleGuard.Problems(
            folders,
            [.. CheckRegistry.All.Select(c => c.Module).Distinct()],
            allowlist
        );
        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    // ---------------------------------------------------------------- A13

    private static IReadOnlyList<Type> WithNested(Type type) => [type, .. type.GetNestedTypes(AllDeclared)];

    private static IReadOnlyList<string> Problems(Type fake, string[] checkNames)
    {
        IReadOnlyList<SimdUse> uses = SimdGuard.Inventory(WithNested(fake));
        IReadOnlySet<string> @checked = SimdGuard.Checked(checkNames, new Dictionary<string, IReadOnlyList<string>>());
        return SimdGuard.Problems(uses, @checked, new Dictionary<string, string>());
    }

    [Fact(DisplayName = "A13: a type with a 256-bit vector and no Vector128 is named")]
    public void a13_a_wide_only_type_is_named()
    {
        IReadOnlyList<string> problems = Problems(typeof(AcceptanceFakeWide), ["simd AcceptanceFakeWide.Wide"]);
        Assert.Contains(problems, p => p.Contains(nameof(AcceptanceFakeWide), StringComparison.Ordinal));
    }

    [Fact(DisplayName = "A13: a type with Vector<T> and no Vector128 is named")]
    public void a13_a_vector_t_only_type_is_named()
    {
        IReadOnlyList<string> problems = Problems(typeof(AcceptanceFakeVectorT), ["simd AcceptanceFakeVectorT.Scale"]);
        Assert.Contains(problems, p => p.Contains(nameof(AcceptanceFakeVectorT), StringComparison.Ordinal));
    }

    [Fact(DisplayName = "A13: a method calling an x86 intrinsic and no Arm intrinsic is named, and one calling both is not")]
    public void a13_an_x86_only_method_is_named()
    {
        IReadOnlyList<string> bad = Problems(typeof(AcceptanceFakeX86Only), ["simd AcceptanceFakeX86Only.Op"]);
        Assert.Contains(bad, p => p.Contains("AcceptanceFakeX86Only.Op", StringComparison.Ordinal));
        IReadOnlyList<string> good = Problems(typeof(AcceptanceFakeBoth), ["simd AcceptanceFakeBoth.Op"]);
        Assert.Empty(good);
    }

    [Fact(DisplayName = "A13: a method using a vector type that no SimdChecks entry names is named, even in a checked type")]
    public void a13_an_unchecked_method_in_a_checked_type_is_named()
    {
        IReadOnlyList<string> problems = Problems(typeof(AcceptanceFakeTwoKernels), ["simd AcceptanceFakeTwoKernels.First"]);
        Assert.Contains(problems, p => p.Contains("AcceptanceFakeTwoKernels.Second", StringComparison.Ordinal));
        Assert.DoesNotContain(problems, p => p.Contains("AcceptanceFakeTwoKernels.First", StringComparison.Ordinal));
        Assert.Empty(
            Problems(
                typeof(AcceptanceFakeTwoKernels),
                ["simd AcceptanceFakeTwoKernels.First", "simd AcceptanceFakeTwoKernels.Second"]
            )
        );
    }

    [Fact(DisplayName = "A13: a closure's vector use counts for its declaring type and method")]
    public void a13_a_closure_counts_for_its_declaring_type()
    {
        IReadOnlyList<string> problems = Problems(typeof(AcceptanceFakeClosure), ["simd AcceptanceFakeClosure.Run"]);
        Assert.Contains(
            problems,
            p =>
                p.Contains(nameof(AcceptanceFakeClosure), StringComparison.Ordinal) && p.Contains("128", StringComparison.Ordinal)
        );
        Assert.DoesNotContain(problems, p => p.Contains("<>", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "A13: a local function's x86 call counts for its declaring method")]
    public void a13_a_local_function_counts_for_its_declaring_method()
    {
        IReadOnlyList<string> problems = Problems(
            typeof(AcceptanceFakeLocalFunction),
            ["simd AcceptanceFakeLocalFunction.Outer"]
        );
        Assert.Contains(
            problems,
            p =>
                p.Contains("AcceptanceFakeLocalFunction.Outer", StringComparison.Ordinal)
                && p.Contains("x86", StringComparison.OrdinalIgnoreCase)
        );
        Assert.DoesNotContain(
            problems,
            p => p.Contains('|', StringComparison.Ordinal) || p.Contains('<', StringComparison.Ordinal)
        );
    }

    // ---------------------------------------------------------------- A19

    private static readonly uint[] SpecialBits =
    [
        0x00000000, // +0
        0x80000000, // -0
        0x3F800000, // 1
        0xBF800000, // -1
        0x7F800000, // +inf
        0xFF800000, // -inf
        0x7FC00000, // quiet NaN
        0xFFC00000, // quiet NaN, sign set
        0x7FC12345, // quiet NaN, another payload
        0x00000001, // smallest subnormal
        0x80000001, // -smallest subnormal
        0x7F7FFFFF, // largest finite
        0xFF7FFFFF, // -largest finite
        0x40490FDB, // pi
    ];

    private static bool IsNaN(uint bits) => (bits & 0x7FFFFFFF) > 0x7F800000;

    private static float Value(uint bits) => BitConverter.UInt32BitsToSingle(bits);

    private static uint Bits(float value) => BitConverter.SingleToUInt32Bits(value);

    // IEEE 754:2019 maximum / minimum as the spec fixes it, written as explicit cases.
    private static uint Expected(bool maximum, uint x, uint y)
    {
        if (IsNaN(x))
            return x;
        if (IsNaN(y))
            return y;
        float fx = Value(x),
            fy = Value(y);
        if (fx == fy)
        {
            if (fx != 0f)
                return x;
            bool xNegative = (x & 0x80000000) != 0;
            bool yNegative = (y & 0x80000000) != 0;
            if (xNegative == yNegative)
                return x;
            return maximum ? (xNegative ? y : x) : (xNegative ? x : y);
        }
        return maximum ? (fx > fy ? x : y) : (fx < fy ? x : y);
    }

    [Fact(
        DisplayName = "A19: the scalar, 128-bit and 256-bit Max and Min follow the rule over the special values and agree bit for bit"
    )]
    public void a19_max_and_min_follow_the_rule_at_every_width()
    {
        foreach (bool maximum in new[] { true, false })
        {
            foreach (uint x in SpecialBits)
            {
                foreach (uint y in SpecialBits)
                {
                    uint expected = Expected(maximum, x, y);
                    string label = $"{(maximum ? "Max" : "Min")}(0x{x:X8}, 0x{y:X8}) expected 0x{expected:X8}";

                    uint scalar = Bits(
                        maximum ? ColorRows.MaxScalar(Value(x), Value(y)) : ColorRows.MinScalar(Value(x), Value(y))
                    );
                    Assert.True(scalar == expected, $"{label}: scalar gave 0x{scalar:X8}");

                    Vector128<float> a128 = Vector128.Create(Value(x));
                    Vector128<float> b128 = Vector128.Create(Value(y));
                    Vector128<float> r128 = maximum ? ColorRows.Max(a128, b128) : ColorRows.Min(a128, b128);
                    for (int lane = 0; lane < 4; lane++)
                        Assert.True(Bits(r128[lane]) == expected, $"{label}: 128-bit lane {lane} gave 0x{Bits(r128[lane]):X8}");

                    Vector256<float> a256 = Vector256.Create(Value(x));
                    Vector256<float> b256 = Vector256.Create(Value(y));
                    Vector256<float> r256 = maximum ? ColorRows.Max(a256, b256) : ColorRows.Min(a256, b256);
                    for (int lane = 0; lane < 8; lane++)
                        Assert.True(Bits(r256[lane]) == expected, $"{label}: 256-bit lane {lane} gave 0x{Bits(r256[lane]):X8}");
                }
            }
        }
    }

    [Fact(DisplayName = "A19: the vector forms agree with the rule lane by lane when the lanes differ")]
    public void a19_mixed_lanes()
    {
        float[] xs = [.. Enumerable.Range(0, 8).Select(i => Value(SpecialBits[i % SpecialBits.Length]))];
        float[] ys = [.. Enumerable.Range(0, 8).Select(i => Value(SpecialBits[(i * 5 + 3) % SpecialBits.Length]))];
        Vector256<float> max256 = ColorRows.Max(Vector256.Create(xs), Vector256.Create(ys));
        Vector256<float> min256 = ColorRows.Min(Vector256.Create(xs), Vector256.Create(ys));
        Vector128<float> max128 = ColorRows.Max(
            Vector128.Create(xs[0], xs[1], xs[2], xs[3]),
            Vector128.Create(ys[0], ys[1], ys[2], ys[3])
        );
        Vector128<float> min128 = ColorRows.Min(
            Vector128.Create(xs[0], xs[1], xs[2], xs[3]),
            Vector128.Create(ys[0], ys[1], ys[2], ys[3])
        );
        for (int i = 0; i < 8; i++)
        {
            Assert.Equal(Expected(true, Bits(xs[i]), Bits(ys[i])), Bits(max256[i]));
            Assert.Equal(Expected(false, Bits(xs[i]), Bits(ys[i])), Bits(min256[i]));
            if (i < 4)
            {
                Assert.Equal(Bits(max256[i]), Bits(max128[i]));
                Assert.Equal(Bits(min256[i]), Bits(min128[i]));
            }
        }
    }

    [Fact(
        DisplayName = "A19: the scalar stages of CompiledDevelopPlan and CoarseOps call the scalar helper, not Math.Max or Math.Min on floats"
    )]
    public void a19_the_scalar_stages_call_the_helper()
    {
        foreach (string file in new[] { "CompiledDevelopPlan", "CoarseOps" })
        {
            MethodBase[] methods = MethodsInFile(file);
            Assert.NotEmpty(methods);
            MethodInfo[] callees = [.. methods.SelectMany(Members).OfType<MethodInfo>()];

            Assert.DoesNotContain(
                callees,
                m =>
                    (m.DeclaringType == typeof(Math) || m.DeclaringType == typeof(MathF))
                    && m.Name is "Max" or "Min"
                    && m.GetParameters().All(p => p.ParameterType == typeof(float))
            );
            Assert.Contains(callees, m => m.DeclaringType == typeof(ColorRows) && m.Name is "MaxScalar" or "MinScalar");
        }
    }

    [Fact(DisplayName = "A19: ColorRows' own vector bodies and the helper never call Math.Max or Math.Min on floats")]
    public void a19_the_helper_does_not_call_math_max()
    {
        foreach (string method in new[] { "MaxScalar", "MinScalar" })
        {
            MethodBase[] found = [.. typeof(ColorRows).GetMethods(AllDeclared).Where(m => m.Name == method)];
            Assert.Single(found);
            Assert.DoesNotContain(
                Members(found[0]).OfType<MethodInfo>(),
                m => m.DeclaringType == typeof(Math) || m.DeclaringType == typeof(MathF)
            );
        }
    }
}

internal static class AcceptanceFakeFileReader
{
    internal static string Read(string path) => File.ReadAllText(path);
}

internal static class AcceptanceFakeFlagReader
{
    internal static bool Wide() => Vector256.IsHardwareAccelerated;
}

internal sealed class AcceptanceFakeCodec { }

internal static class AcceptanceFakeWide
{
    internal static Vector256<float> Wide(Vector256<float> v) => v + v;
}

internal static class AcceptanceFakeVectorT
{
    internal static Vector<float> Scale(Vector<float> v) => v + v;
}

internal static class AcceptanceFakeX86Only
{
    internal static Vector128<float> Op(Vector128<float> a) => Sse.Add(a, a);
}

internal static class AcceptanceFakeBoth
{
    internal static Vector128<float> Op(Vector128<float> a) => Sse.IsSupported ? Sse.Add(a, a) : AdvSimd.Add(a, a);
}

internal static class AcceptanceFakeTwoKernels
{
    internal static Vector128<float> First(Vector128<float> a) => a + a;

    internal static Vector128<float> Second(Vector128<float> a) => a * a;
}

internal static class AcceptanceFakeClosure
{
    internal static float Run(float[] values, int seed)
    {
        Func<int, float> body = i =>
        {
            Vector256<float> v = Vector256.Create(values[i % values.Length] + seed);
            return (v + v).GetElement(0);
        };
        return body(1);
    }
}

internal static class AcceptanceFakeLocalFunction
{
    internal static Vector128<float> Outer(Vector128<float> a)
    {
        return Local(a);

        static Vector128<float> Local(Vector128<float> x) => Sse.Add(x, x);
    }
}
