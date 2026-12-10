namespace Darkraise.Win32UI.Tests.Scenes;

using Darkraise.Win32UI.Scenes;
using ScenesProgram = Darkraise.Win32UI.Scenes.Program;

public class RunnerArgumentsTests
{
    [Theory]
    [InlineData(new[] { "--scene", "nope" }, "nope")]
    [InlineData(new[] { "--frames", "0" }, "--frames")]
    [InlineData(new[] { "--frames", "x" }, "--frames")]
    [InlineData(new[] { "--warmup", "-1" }, "--warmup")]
    [InlineData(new[] { "--json" }, "--json")]
    [InlineData(new[] { "--bogus" }, "--bogus")]
    public void BadArguments_ExitTwo_NamingTheArgument_BeforeAnythingStarts(string[] args, string named)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        int started = 0;

        int code = ScenesProgram.Run(
            args,
            output,
            error,
            _ =>
            {
                started++;
                return 0;
            }
        );

        Assert.Equal(2, code);
        Assert.Contains(named, error.ToString(), StringComparison.Ordinal);
        Assert.Empty(output.ToString());
        Assert.Equal(0, started);
    }

    [Fact]
    public void Defaults_AndEveryOption()
    {
        string[] known = ["a", "b"];

        Assert.True(RunnerArguments.TryParse([], known, out var defaults, out var defaultsError));
        Assert.Null(defaultsError);
        Assert.NotNull(defaults);
        Assert.Equal(["a", "b"], defaults.Scenes);
        Assert.Null(defaults.Frames);
        Assert.Equal(30, defaults.Warmup);
        Assert.Empty(defaults.Commit);
        Assert.Empty(defaults.Machine);
        Assert.Null(defaults.JsonPath);
        Assert.False(defaults.List);

        string[] every =
        [
            "--scene",
            "b,a",
            "--frames",
            "3",
            "--warmup",
            "0",
            "--commit",
            "abc",
            "--machine",
            "m",
            "--json",
            "r.json",
        ];
        Assert.True(RunnerArguments.TryParse(every, known, out var parsed, out var parsedError));
        Assert.Null(parsedError);
        Assert.NotNull(parsed);
        Assert.Equal(["b", "a"], parsed.Scenes);
        Assert.Equal(3, parsed.Frames);
        Assert.Equal(0, parsed.Warmup);
        Assert.Equal("abc", parsed.Commit);
        Assert.Equal("m", parsed.Machine);
        Assert.Equal("r.json", parsed.JsonPath);
        Assert.False(parsed.List);
    }

    [Fact]
    public void List_PrintsTheCatalogIds_AndStartsNothing()
    {
        var output = new StringWriter();
        var error = new StringWriter();
        int started = 0;

        int code = ScenesProgram.Run(
            ["--list"],
            output,
            error,
            _ =>
            {
                started++;
                return 0;
            }
        );

        Assert.Equal(0, code);
        var lines = output.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(SceneCatalog.Ids, lines);
        Assert.Equal(["cards-50", "list-scroll", "animation", "code-edit-10mb", "grid-sort-100k"], lines);
        Assert.Empty(error.ToString());
        Assert.Equal(0, started);
    }
}
