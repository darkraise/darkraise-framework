using Darkraise.Scripting;

namespace Darkraise.Tests.Scripting.Limits;

// Reading and compiling a script is held to a task's time and memory, as running it is (D10): a page's script of
// megabytes cannot hold the owner thread, and the engine runs the next one.
[Trait("Category", "Webview")]
public sealed class ReadingLimitTests
{
    private const long MiB = 1024 * 1024;

    public static TheoryData<string, string> Shapes =>
        new()
        {
            { "a;", "" },
            { "var b=1;", "" },
            { "a=[1,2];", "" },
            { "()=>{};", "" },
            { "{let c}", "" },
            { "if(a){b}else{c}", "" },
            { "a,", "a" },
            { "/**/", "" },
        };

    [Theory]
    [MemberData(nameof(Shapes))]
    public void A_long_script_ends_at_the_deadline_before_it_runs(string statement, string end)
    {
        // Each look at the clock takes a millisecond of the ten a task has.
        TimeSpan now = TimeSpan.Zero;
        var lines = new List<string>();
        var engine = new ScriptEngine(
            new ScriptEngineOptions
            {
                Clock = () => now += TimeSpan.FromMilliseconds(1),
                Limits = new ScriptLimits
                {
                    TaskTimeout = TimeSpan.FromMilliseconds(10),
                    MaxTaskAllocation = 4096 * MiB,
                    MaxLiveBytes = 4096 * MiB,
                },
                Console = (_, text) => lines.Add(text),
            }
        );

        ScriptResult result = engine.Evaluate("console.log('ran');" + string.Concat(Enumerable.Repeat(statement, 200_000)) + end);

        if (statement == "/**/")
            // Comments make no token: a script of nothing else is read in one step and runs.
            Assert.Equal(["ran"], lines);
        else
        {
            Assert.Equal(ScriptErrorKind.Timeout, result.Error!.Kind);
            Assert.Empty(lines);
        }
        Assert.Null(engine.StoppedBy);
        Assert.Equal("3", engine.Evaluate("1 + 2").Value.ToString());
    }

    [Theory]
    [InlineData("a;")]
    [InlineData("a=[1,2];")]
    [InlineData("()=>{};")]
    [InlineData("{let c}")]
    public void A_long_script_ends_at_the_memory_cap(string statement)
    {
        var engine = new ScriptEngine(
            new ScriptEngineOptions
            {
                Clock = () => TimeSpan.Zero,
                Limits = new ScriptLimits { MaxTaskAllocation = 16 * MiB },
            }
        );

        ScriptResult result = engine.Evaluate(string.Concat(Enumerable.Repeat(statement, 200_000)));

        Assert.Equal((ScriptErrorKind.Limit, "RangeError"), (result.Error!.Kind, result.Error.Name));
        Assert.Equal("3", engine.Evaluate("1 + 2").Value.ToString());
    }

    [Fact]
    public void Reading_and_running_each_have_a_task_of_their_own()
    {
        var ended = new List<ScriptErrorKind?>();
        var engine = new ScriptEngine(new ScriptEngineOptions { Clock = () => TimeSpan.Zero })
        {
            TaskEnded = (_, _, error) => ended.Add(error?.Kind),
        };

        engine.Evaluate("1");
        Assert.Equal(ScriptErrorKind.Syntax, engine.Evaluate("1 +").Error!.Kind);

        Assert.Equal([null, null, null], ended);
    }

    [Fact]
    public void Cancelling_the_reading_leaves_the_engine_running()
    {
        var engine = new ScriptEngine();
        Assert.Throws<OperationCanceledException>(() => engine.Evaluate("1", new CancellationToken(canceled: true)));
        Assert.Equal("1", engine.Evaluate("1").Value.ToString());
    }
}
