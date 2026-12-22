using System.Diagnostics;
using Darkraise.Scripting;
using Darkraise.Tests.Scripting.Vm;

namespace Darkraise.Tests.Scripting.BuiltIns;

// What the differential scripts cannot show: refused patterns, match timeouts, promise jobs past their deadline, the
// rejections no handler took, and the engine's time zone and wall clock.
[Trait("Category", "Webview")]
public sealed class AsyncDatePatternTests
{
    // D9: a construct .NET cannot give the meaning of is a SyntaxError, not a different match.
    [Theory]
    [InlineData("\\p{Script=Greek}", "u", "Property \\p{Script=Greek} is not supported")]
    [InlineData("a", "d", "The 'd' flag is not supported")]
    [InlineData("a", "v", "The 'v' flag is not supported")]
    public void Untranslatable_patterns_are_syntax_errors(string pattern, string flags, string reason)
    {
        var engine = new ScriptEngine();
        engine.Evaluate($"var p = {Quote(pattern)}, f = {Quote(flags)};");
        ScriptError? error = engine.Evaluate("new RegExp(p, f)").Error;
        Assert.Equal("SyntaxError", error?.Name);
        Assert.EndsWith(reason, error!.Message, StringComparison.Ordinal);
    }

    // A pattern is held to sizes .NET builds in a few megabytes, and its translation is checked as it is made.
    [Theory]
    [InlineData("new RegExp('a'.repeat(65537))")]
    [InlineData("new RegExp('\\\\b'.repeat(20000))")]
    [InlineData("new RegExp('[\\\\p{L}]'.repeat(9000), 'u')")]
    [InlineData("new RegExp('[^\\\\p{L}]'.repeat(9000), 'u')")]
    public void Patterns_too_large_for_dotnet_are_syntax_errors(string source)
    {
        var engine = new ScriptEngine();
        long before = GC.GetAllocatedBytesForCurrentThread();
        ScriptError? error = engine.Evaluate(source).Error;
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(
            ("SyntaxError", true),
            (error?.Name, error?.Message.EndsWith("Regular expression too large", StringComparison.Ordinal))
        );
        Assert.InRange(allocated, 0, 64L * 1024 * 1024);
        Assert.Equal("true", Js.Value("new RegExp('a'.repeat(65536)).test('a'.repeat(65536))"));
    }

    [Fact]
    public void A_category_repeated_in_a_class_is_translated_once()
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(
            "true,false",
            Js.Value("const r = new RegExp('[' + '\\\\p{L}'.repeat(9000) + ']', 'u'); [r.test('\\u{1D400}'), r.test('1')].join()")
        );
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 64L * 1024 * 1024);
    }

    // A count past the longest string is never met: its atom is neither translated nor weighed.
    [Fact]
    public void An_atom_under_a_count_never_met_is_not_weighed()
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal("false", Js.Value("new RegExp('(?:' + '[\\\\p{L}]'.repeat(9000) + '){99999999999}', 'u').test('a')"));
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 64L * 1024 * 1024);
    }

    // A literal is only checked when its script compiles, outside any task: .NET builds it where it is first used.
    [Fact]
    public void Literals_are_built_where_they_are_used()
    {
        const int Count = 20_000;
        string Script(Func<int, string> literal) =>
            "function unused() {\n" + string.Concat(Enumerable.Range(0, Count).Select(i => literal(i) + ";\n")) + "}";
        long Allocated(string source)
        {
            var engine = new ScriptEngine();
            long before = GC.GetAllocatedBytesForCurrentThread();
            Assert.True(engine.Evaluate(source).Succeeded);
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }
        long patterns = Allocated(Script(i => $"/p{i}/"));
        long strings = Allocated(Script(i => $"'p{i}'"));
        Assert.InRange(patterns - strings, long.MinValue, Count * 1024L);

        var lines = new List<string>();
        var engine = new ScriptEngine(new ScriptEngineOptions { Console = (_, text) => lines.Add(text) });
        ScriptError? error = engine
            .Evaluate($"console.log('ran');\nconst r = /{string.Concat(Enumerable.Repeat("\\b", 20000))}/;")
            .Error;
        Assert.Equal((ScriptErrorKind.Exception, "SyntaxError", 2), (error?.Kind, error?.Name, error?.Line));
        Assert.Equal(["ran"], lines);
    }

    [Fact]
    public void Captures_hold_their_last_repetitions_text()
    {
        Assert.Equal("b,", Js.Value("String(/(?:(a)|b)+/.exec('ab').slice(1).concat('b').reverse())"));
        Assert.Equal("c,c", Js.Value("String(/(?:(a|c)b)+/.exec('abcb').slice(1).concat('c'))"));
        Assert.Equal("b", Js.Value("/(?:(a)|b)/.exec('b')[0]"));
        Assert.Equal("true", Js.Value("/((a+)+)b/.test('aab')"));
    }

    [Fact]
    public void An_invalid_literal_fails_the_script_before_it_runs()
    {
        var lines = new List<string>();
        var engine = new ScriptEngine(new ScriptEngineOptions { Console = (_, text) => lines.Add(text) });
        ScriptError? error = engine.Evaluate("console.log('ran');\nconst r = /(/;").Error;
        Assert.Equal((ScriptErrorKind.Syntax, 2), (error?.Kind, error?.Line));
        Assert.Equal("Invalid regular expression: /(/: Unterminated group", error!.Message);
        Assert.Empty(lines);
    }

    [Fact]
    public void Nesting_past_the_cap_is_a_syntax_error_on_a_small_stack()
    {
        ScriptError? error = null;
        string? deep = null;
        string? repeated = null;
        var thread = new Thread(
            () =>
            {
                var engine = new ScriptEngine();
                deep = engine
                    .Evaluate("/" + new string('(', 200) + "a" + new string(')', 200) + "/.exec('a').length")
                    .Value.ToString();
                repeated = engine
                    .Evaluate("new RegExp('(?:'.repeat(200) + 'a*' + ')*'.repeat(200) + 'b').exec('aab')[0]")
                    .Value.ToString();
                error = engine.Evaluate("new RegExp('('.repeat(100000) + ')'.repeat(100000))").Error;
            },
            768 * 1024
        );
        thread.Start();
        thread.Join();
        Assert.Equal("201", deep);
        Assert.Equal("aab", repeated);
        Assert.Equal("SyntaxError", error?.Name);
    }

    // D10: a match runs with .NET's timeout set to the task's time left.
    [Fact]
    public void A_catastrophic_pattern_ends_its_task_at_the_deadline()
    {
        var engine = new ScriptEngine(
            new ScriptEngineOptions { Limits = new ScriptLimits { TaskTimeout = TimeSpan.FromMilliseconds(200) } }
        );
        var watch = Stopwatch.StartNew();
        ScriptError? error = engine.Evaluate("try { /^(\\w+\\s?)*$/.test('a'.repeat(40) + '!'); } catch (e) { 'caught'; }").Error;
        Assert.Equal(ScriptErrorKind.Timeout, error?.Kind);
        Assert.InRange(watch.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(5));
        Assert.Equal("2", engine.Evaluate("/a/.exec('ba').index + 1").Value.ToString());
    }

    // Repeating what can match nothing is beyond .NET: the engine's own matcher has the same deadline and memory cap.
    [Fact]
    public void The_engines_own_matcher_is_held_to_the_tasks_limits()
    {
        const string Pattern = "/^(?:(a*)|b)*$/.test('a'.repeat(40) + '!')";
        var now = TimeSpan.Zero;
        var engine = new ScriptEngine(new ScriptEngineOptions { Clock = () => now += TimeSpan.FromMilliseconds(100) });
        Assert.Equal(ScriptErrorKind.Timeout, engine.Evaluate($"try {{ {Pattern} }} catch (e) {{ 'caught'; }}").Error?.Kind);

        var small = new ScriptEngine(
            new ScriptEngineOptions
            {
                Clock = () => TimeSpan.Zero,
                Limits = new ScriptLimits { MaxTaskAllocation = 8 * 1024 * 1024 },
            }
        );
        long before = GC.GetAllocatedBytesForCurrentThread();
        ScriptError? error = small.Evaluate("/^(?:(a)|b?)*$/.test('ab'.repeat(1 << 20))").Error;
        Assert.Equal(ScriptErrorKind.Limit, error?.Kind);
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 64L * 1024 * 1024);
    }

    [Fact]
    public void A_text_of_many_numbers_is_no_date_and_holds_none()
    {
        var engine = new ScriptEngine();
        engine.Evaluate("var s = '1 '.repeat(1 << 20); s[0];");
        long before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal("NaN", engine.Evaluate("Date.parse(s)").Value.ToString());
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 1024 * 1024);
    }

    // Node's answers with TZ=America/New_York: clocks go back at 2:00 on 3 November, and forward at 2:00 on 10 March.
    [Fact]
    public void An_hour_that_comes_twice_is_the_first_one()
    {
        TimeZoneInfo eastern = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        var engine = new ScriptEngine(new ScriptEngineOptions { TimeZone = eastern });
        Assert.Equal(
            "1730611800000 1730611800000 1730617200000 1710055800000",
            engine
                .Evaluate(
                    "[new Date(2024, 10, 3, 1, 30).getTime(), Date.parse('2024-11-03T01:30'), new Date(2024, 10, 3, 2).getTime(), new Date(2024, 2, 10, 2, 30).getTime()].join(' ')"
                )
                .Value.ToString()
        );
        Assert.Equal(
            "8/1/2024, 8:00:00 AM EDT",
            engine
                .Evaluate("new Date(Date.UTC(2024, 7, 1, 12)).toLocaleString('en-US', { timeZoneName: 'short' })")
                .Value.ToString()
        );
    }

    [Fact]
    public void Promise_jobs_run_as_one_task_held_to_the_deadline()
    {
        var engine = new ScriptEngine(
            new ScriptEngineOptions { Limits = new ScriptLimits { TaskTimeout = TimeSpan.FromMilliseconds(100) } }
        );
        Assert.Null(engine.Evaluate("var n = 0; (async () => { for (;;) { await null; n++; } })();").Error);
        Assert.Equal("0", engine.Evaluate("n").Value.ToString());
        Assert.Equal(ScriptErrorKind.Timeout, engine.RunMicrotasks()?.Kind);
        Assert.True(engine.Evaluate("n").Value.AsNumber() > 0);
    }

    [Fact]
    public void Rejections_no_handler_took_are_reported_in_order()
    {
        var reported = new List<ScriptError>();
        var lines = new List<string>();
        var engine = new ScriptEngine(
            new ScriptEngineOptions { UnhandledRejection = reported.Add, Console = (_, text) => lines.Add(text) }
        );
        engine.Evaluate(
            """
            Promise.reject(new TypeError('first'));
            const later = Promise.reject(new Error('handled'));
            Promise.resolve().then(() => later.catch(() => console.log('caught')));
            (async () => {
              await null;
              throw new RangeError('second');
            })();
            """
        );
        Assert.Empty(reported);
        Assert.Null(engine.RunMicrotasks());
        Assert.Equal(["caught"], lines);
        Assert.Equal([("TypeError", "first", 1), ("RangeError", "second", 6)], reported.Select(e => (e.Name, e.Message, e.Line)));
        Assert.Null(engine.RunMicrotasks());
        Assert.Equal(2, reported.Count);
    }

    [Fact]
    public void Dates_read_the_engines_zone_and_wall_clock()
    {
        TimeZoneInfo zone = TimeZoneInfo.CreateCustomTimeZone("Test+02", TimeSpan.FromHours(2), "Test+02", "Test Standard Time");
        var engine = new ScriptEngine(
            new ScriptEngineOptions { TimeZone = zone, WallClock = () => new DateTimeOffset(2024, 3, 5, 10, 0, 0, TimeSpan.Zero) }
        );
        Assert.Equal("1709632800000", engine.Evaluate("Date.now()").Value.ToString());
        Assert.Equal(
            "-120 12",
            engine.Evaluate("const d = new Date(); `${d.getTimezoneOffset()} ${d.getHours()}`").Value.ToString()
        );
        Assert.Equal(
            "Tue Mar 05 2024 12:00:00 GMT+0200 (Test Standard Time)",
            engine.Evaluate("new Date().toString()").Value.ToString()
        );
        Assert.Equal("1704060000000", engine.Evaluate("new Date(2024, 0, 1).getTime()").Value.ToString());
        Assert.Equal("1704060000000", engine.Evaluate("Date.parse('2024-01-01T00:00')").Value.ToString());
        Assert.Equal("1704067200000", engine.Evaluate("Date.parse('2024-01-01')").Value.ToString());
        Assert.Equal("3/5/2024, 12:00:00 PM", engine.Evaluate("new Date().toLocaleString()").Value.ToString());
        Assert.Equal(
            "10 AM",
            engine.Evaluate("new Date().toLocaleTimeString('en-US', { timeZone: 'UTC', hour: 'numeric' })").Value.ToString()
        );
    }

    private static string Quote(string text) => "'" + text.Replace("\\", "\\\\", StringComparison.Ordinal) + "'";
}
