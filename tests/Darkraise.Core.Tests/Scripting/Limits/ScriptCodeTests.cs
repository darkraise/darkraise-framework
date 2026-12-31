using Darkraise.Scripting;

namespace Darkraise.Tests.Scripting.Limits;

// A script that is read into code on another thread than its engine's: what it gives there, and its limits.
[Trait("Category", "Webview")]
public sealed class ScriptCodeTests
{
    private static async Task<ScriptCode> ReadAsync(
        string text,
        ScriptLimits? limits = null,
        CancellationToken token = default
    ) =>
        (
            await Task.Run(
                () =>
                    ScriptCode.Read(
                        text,
                        "origin",
                        limits ?? ScriptLimits.Default,
                        (limits ?? ScriptLimits.Default).TaskTimeout,
                        token
                    ),
                token
            )
        )!;

    [Fact]
    public async Task Code_read_on_another_thread_runs_as_its_text_does()
    {
        var engine = new ScriptEngine();
        Assert.Null(engine.Evaluate("var before = 2").Error);
        ScriptCode code = await ReadAsync("var made = before * 21; function f(a) { return a + 1 } var after = f(made)");
        Assert.Null(engine.Run(code).Error);
        Assert.Equal(43.0, engine.Evaluate("after").Value.AsNumber());
        Assert.Equal(42.0, engine.Evaluate("made").Value.AsNumber());
    }

    [Theory]
    [InlineData("var 1", ScriptErrorKind.Syntax, 1, 5)]
    [InlineData("1;\n  boom()", ScriptErrorKind.Exception, 2, 3)]
    public async Task An_error_has_its_kind_place_and_origin(string text, ScriptErrorKind kind, int line, int column)
    {
        ScriptError error = new ScriptEngine().Run(await ReadAsync(text)).Error!;
        Assert.Equal((kind, line, column, "origin"), (error.Kind, error.Line, error.Column, error.Origin));
    }

    [Fact]
    public async Task Reading_has_the_memory_and_the_time_of_one_task()
    {
        string text = string.Concat(Enumerable.Repeat("a = b + c;", 20_000));
        ScriptCode large = await ReadAsync(text, new ScriptLimits { MaxTaskAllocation = 100_000 });
        Assert.Equal(ScriptErrorKind.Limit, large.Error?.Kind);
        ScriptCode slow = await ReadAsync(text, new ScriptLimits { TaskTimeout = TimeSpan.FromTicks(1) });
        Assert.Equal(ScriptErrorKind.Timeout, slow.Error?.Kind);
        // The engine reports it in place of running the script, and goes on.
        var engine = new ScriptEngine();
        Assert.Equal(ScriptErrorKind.Timeout, engine.Run(slow).Error?.Kind);
        Assert.Null(engine.StoppedBy);
        Assert.Null((await ReadAsync(text)).Error);
    }

    [Fact]
    public void Reading_ends_when_it_is_cancelled()
    {
        string text = string.Concat(Enumerable.Repeat("a = b + c;", 20_000));
        Assert.Throws<OperationCanceledException>(() =>
            ScriptCode.Read(text, null, ScriptLimits.Default, TimeSpan.FromSeconds(1), new CancellationToken(canceled: true))
        );
    }
}
