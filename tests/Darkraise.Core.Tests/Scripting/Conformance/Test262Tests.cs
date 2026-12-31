using System.Collections.Concurrent;
using System.Globalization;
using System.Text.RegularExpressions;
using Darkraise.Scripting;
using Darkraise.Tests.Scripting.Modules;

namespace Darkraise.Tests.Scripting.Conformance;

// The runner has threads of its own.
[CollectionDefinition(nameof(Test262Tests), DisableParallelization = true)]
public sealed class Test262Alone;

// The part of test262, ECMAScript's own test suite, that this engine claims: `test/language` and `test/built-ins` at the
// commit tools/webview/conformance_suites.py fetches, less what expectations.txt skips. The suite is not committed, so
// this runs on a machine that fetched it. DARKRAISE_TEST262_ONLY=<path prefix> runs a part, compared with nothing;
// DARKRAISE_CONFORMANCE_REPORT=<folder> writes each failure to test262.txt there.
[Trait("Category", "Webview")]
[Collection(nameof(Test262Tests))]
public sealed partial class Test262Tests
{
    private const string Suite = "artifacts/tools/test262";
    private const string Expectations = "tests/assets/verification/webview/test262/expectations.txt";
    private const int ShownLines = 30;

    private static readonly TimeSpan TaskTimeout = TimeSpan.FromSeconds(30);

    // Past every limit of the engine: a test still running then escaped them.
    private static readonly TimeSpan Hang = TimeSpan.FromSeconds(90);

    [GeneratedRegex(
        @"\$262\b|\beval\b|\b(?:Async)?(?:Generator)?Function\((?!\))|\b(?:Proxy|Atomics|DataView|Big(?:Ui|I)nt64Array|BigInt|(?:Shared)?ArrayBuffer|(?:Ui|I)nt\d+(?:Clamped)?Array|Float\d+Array)\b|\bFunction\b\.(?:apply|call)\(|(?<![.\w])with\s*\(|\b\d+n\b"
    )]
    private static partial Regex UnclaimedSource();

    [Fact]
    public void The_claimed_part_fails_only_where_it_is_expected_to()
    {
        string root = RepositoryFiles.Path(Suite);
        Assert.SkipUnless(
            Directory.Exists(Path.Combine(root, "harness")),
            "test262 is not here: python3 tools/webview/conformance_suites.py test262"
        );
        Test262Expectations expected = Test262Expectations.Read(RepositoryFiles.Path(Expectations));
        string? only = Environment.GetEnvironmentVariable("DARKRAISE_TEST262_ONLY");
        Run run = new(root, [.. Files(root, expected, only)]);
        run.Execute();

        Report(run);
        Assert.True(run.Faults.IsEmpty, "faults of the engine:\n" + string.Join("\n", run.Faults.Take(ShownLines)));
        Assert.SkipUnless(only is null, $"a part of the suite: {run.Passed} passed, {run.Failures.Count} failed");
        List<string> surprises = expected.Compare(run.Failures.Keys);
        Assert.True(
            surprises.Count == 0,
            $"{run.Passed} passed, {run.Failures.Count} failed\n{string.Join("\n", surprises.Take(ShownLines))}"
        );
    }

    private static IEnumerable<Test262File> Files(string root, Test262Expectations expected, string? only)
    {
        string tests = Path.Combine(root, "test");
        foreach (string path in Directory.EnumerateFiles(tests, "*.js", SearchOption.AllDirectories))
        {
            string id = Path.GetRelativePath(tests, path).Replace(Path.DirectorySeparatorChar, '/');
            if (id.Contains("_FIXTURE", StringComparison.Ordinal) || expected.SkipsFolder(id))
                continue;
            if (only is not null && !id.StartsWith(only, StringComparison.Ordinal))
                continue;
            Test262File file = Test262File.Read(id, File.ReadAllText(path));
            if (!expected.SkipsFeature(file) && !UnclaimedSource().IsMatch(file.Body))
                yield return file;
        }
    }

    private static void Report(Run run)
    {
        if (Environment.GetEnvironmentVariable("DARKRAISE_CONFORMANCE_REPORT") is not { Length: > 0 } folder)
            return;
        Directory.CreateDirectory(folder);
        File.WriteAllLines(
            Path.Combine(folder, "test262.txt"),
            run.Failures.OrderBy(f => f.Key, StringComparer.Ordinal).Select(f => $"{f.Key}\t{f.Value.ReplaceLineEndings(" ")}")
        );
        File.WriteAllText(
            Path.Combine(folder, "test262-counts.txt"),
            string.Create(CultureInfo.InvariantCulture, $"{run.Passed} passed, {run.Failures.Count} failed\n")
        );
    }

    private sealed class Run(string root, Test262File[] files)
    {
        private readonly ConcurrentDictionary<string, string> _harness = new();
        private int _next = -1;
        private int _passed;

        public ConcurrentDictionary<string, string> Failures { get; } = new();

        public ConcurrentQueue<string> Faults { get; } = new();

        public int Passed => _passed;

        public void Execute()
        {
            Worker[] workers = [.. Enumerable.Range(0, Math.Min(Environment.ProcessorCount, 6)).Select(_ => new Worker(this))];
            foreach (Worker worker in workers)
            {
                while (!worker.Thread.Join(TimeSpan.FromSeconds(1)))
                {
                    if (
                        workers.FirstOrDefault(w =>
                            w.Since is { } start && Environment.TickCount64 - start > Hang.TotalMilliseconds
                        ) is
                        { } hung
                    )
                    {
                        Faults.Enqueue($"{hung.Id}: still running after {Hang}");
                        return;
                    }
                }
            }
        }

        private void Work(Worker worker)
        {
            while (Interlocked.Increment(ref _next) is var index && index < files.Length && Faults.Count < ShownLines)
            {
                Test262File file = files[index];
                worker.Start(file.Id);
                string? failure = null;
                foreach (bool strict in Modes(file))
                {
                    try
                    {
                        failure = Outcome(file, strict);
                    }
                    catch (Exception exception)
                    {
                        failure = $"{exception.GetType().Name}: {exception.Message}";
                        Faults.Enqueue($"{file.Id}: {exception}");
                    }
                    if (failure is not null)
                    {
                        Failures[file.Id] = (strict ? "[strict] " : "") + failure;
                        break;
                    }
                }
                if (failure is null)
                    Interlocked.Increment(ref _passed);
                worker.End();
            }
        }

        private static IEnumerable<bool> Modes(Test262File file)
        {
            // A module is strict by itself.
            if (file.Flags.Contains("module"))
            {
                yield return false;
                yield break;
            }
            if (!file.Flags.Contains("onlyStrict"))
                yield return false;
            if (!file.Flags.Contains("noStrict") && !file.Flags.Contains("raw"))
                yield return true;
        }

        // Why the test failed, or null.
        private string? Outcome(Test262File file, bool strict)
        {
            List<string> printed = [];
            ModuleTexts modules = new(ReadModule);
            ScriptEngine engine = new(
                new ScriptEngineOptions
                {
                    Limits = new ScriptLimits { TaskTimeout = TaskTimeout },
                    Console = (_, text) => printed.Add(text),
                    ModuleHost = modules,
                }
            );
            bool isAsync = file.Flags.Contains("async");
            if (!file.Flags.Contains("raw"))
            {
                string[] scripts =
                [
                    "assert.js",
                    "sta.js",
                    .. isAsync ? ["doneprintHandle.js"] : Array.Empty<string>(),
                    .. file.Includes,
                ];
                engine.Evaluate("function print(text) { console.log(text); }");
                foreach (string script in scripts)
                {
                    string source = _harness.GetOrAdd(script, HarnessScript);
                    if (engine.Evaluate(source).Error is { } broken)
                        return $"harness {script}: {broken}";
                }
            }

            string? phaseReached = null;
            ScriptError? error = file.Flags.Contains("module")
                ? RunModule(engine, file, ref phaseReached)
                : engine.EvaluateScript((strict ? "\"use strict\";\n" : "") + file.Source, origin: file.Id).Error;
            if (file.NegativePhase is { } phase)
            {
                phaseReached ??= error?.Kind == ScriptErrorKind.Syntax ? "parse" : "runtime";
                if (error is null)
                    return $"no {file.NegativeType} at {phase}";
                // The harness's own error has no name.
                string name = error.Name.Length == 0 ? "Test262Error" : error.Name;
                return phaseReached == phase && name == file.NegativeType
                    ? null
                    : $"{phase} {file.NegativeType} expected: {error}";
            }
            error ??= engine.RunMicrotasks();
            if (error is not null)
                return error.ToString();
            if (!isAsync)
                return null;
            return printed.Count == 0 ? "$DONE was not called" : printed.Find(p => p != "Test262:AsyncTestComplete");
        }

        // The engine makes no code of strings.
        private string HarnessScript(string name) =>
            name == "fnGlobalObject.js"
                ? "function fnGlobalObject() { return globalThis; }"
                : File.ReadAllText(Path.Combine(root, "harness", name));

        // A module of the test's folder, at its path under the suite's.
        private string? ReadModule(string path)
        {
            string text = Path.Combine(root, "test", path);
            return !File.Exists(text) ? null : File.ReadAllText(text);
        }

        private static ScriptError? RunModule(ScriptEngine engine, Test262File file, ref string? phase)
        {
            ScriptModule? module = null;
            ModuleFailure? failure = null;
            engine.LoadModule(ModuleTexts.AddressOf(file.Id), null, (loaded, failed) => (module, failure) = (loaded, failed));
            if (module is null)
            {
                bool isOwn = failure!.Error.Kind == ScriptErrorKind.Syntax && Equals(failure.Error.Origin, file.Id);
                phase = isOwn ? "parse" : "resolution";
                return failure.Error;
            }
            ScriptError? late = null;
            ScriptError? error = engine.RunModule(module, thrown => late = thrown).Error ?? engine.RunMicrotasks();
            return error ?? late;
        }

        private sealed class Worker
        {
            private long _since;

            public Worker(Run run)
            {
                Thread = new Thread(() => run.Work(this)) { IsBackground = true, Name = "test262" };
                Thread.Start();
            }

            public Thread Thread { get; }

            public string? Id { get; private set; }

            public long? Since => Interlocked.Read(ref _since) is > 0 and long since ? since : null;

            public void Start(string id)
            {
                Id = id;
                Interlocked.Exchange(ref _since, Environment.TickCount64);
            }

            public void End() => Interlocked.Exchange(ref _since, 0);
        }
    }
}
