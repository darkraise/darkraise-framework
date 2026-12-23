namespace Darkraise.Tests.Remote;

public sealed class LimitedProgramTests
{
    [Fact]
    public void A_test_that_loops_comes_to_the_last_program_it_may_start()
    {
        int started = 0;
        for (int i = 0; i < LimitedProgram.MostInAll; i++)
        {
            LimitedProgram.TakeStart(ref started);
        }

        Assert.Equal(400, started);
        Assert.Throws<InvalidOperationException>(() => LimitedProgram.TakeStart(ref started));
        Assert.Throws<InvalidOperationException>(() => LimitedProgram.TakeStart(ref started));
        Assert.Equal(400, started);
    }

    // Nobody but its limit ends it: `sleep` would come back with 0 after 25 seconds.
    [Fact(Timeout = 60_000)]
    public async Task A_program_that_hangs_is_ended_by_its_limit()
    {
        LimitedProgram sleep = LimitedProgram.Require("sleep", TimeSpan.FromSeconds(0.2));

        LimitedProgramResult result = await sleep.RunAsync([], ["25"]);

        Assert.NotEqual(0, result.ExitCode);
    }

    [Fact(Timeout = 60_000)]
    public async Task A_program_gets_its_input_its_arguments_and_its_environment_as_they_are()
    {
        LimitedProgram shell = LimitedProgram.Require("sh");

        LimitedProgramResult result = await shell.RunAsync(
            "typed"u8.ToArray(),
            ["-c", "cat; printf %s \"[$1][$2][$NAME][$SSH_AUTH_SOCK]\"; printf %s said >&2; exit 7", "sh", "*.b c", "/tmp:/x"],
            ("NAME", "a value")
        );

        Assert.Equal(7, result.ExitCode);
        Assert.Equal("typed[*.b c][/tmp:/x][a value][]said", result.Text);
    }
}
