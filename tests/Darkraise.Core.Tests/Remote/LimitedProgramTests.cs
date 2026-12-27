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

    [Fact(Timeout = 60_000)]
    public async Task A_program_in_a_folder_can_be_talked_to_until_its_input_ends()
    {
        LimitedProgram shell = LimitedProgram.Require("sh");
        DirectoryInfo folder = Directory.CreateTempSubdirectory("darkraise-program-");
        try
        {
            RunningProgram running = await shell.StartAsync(folder.FullName, "-c", "echo x > made; printf said >&2; cat; exit 3");
            await using (running)
            {
                await running.Input.WriteAsync("typed"u8.ToArray());
                await running.Input.FlushAsync();
                byte[] answer = new byte[5];
                await running.Output.ReadExactlyAsync(answer);
                Assert.Equal("typed"u8, answer);
                Assert.False(running.Exit.IsCompleted);
            }

            Assert.Equal(3, await running.Exit);
            Assert.Equal("said", await running.Error);
            Assert.True(File.Exists(Path.Combine(folder.FullName, "made")));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public void A_program_outside_PATH_is_taken_from_the_first_folder_that_has_it()
    {
        string path = Path.GetFullPath(LimitedProgram.Require("sh").Path);
        string folder = Path.GetDirectoryName(path)!;

        LimitedProgram found = LimitedProgram.RequireIn([Path.Combine(folder, "missing"), folder], "sh");

        Assert.Equal(path, found.Path);
    }
}

// It takes every place there is, so it runs alone: another test may hold one while it waits for a second.
[CollectionDefinition("LimitedProgramPlaces", DisableParallelization = true)]
public sealed class LimitedProgramPlacesDefinition;

[Collection("LimitedProgramPlaces")]
public sealed class LimitedProgramPlacesTests
{
    [Fact(Timeout = 60_000)]
    public async Task A_fifth_program_starts_when_one_of_the_four_has_ended()
    {
        // It ends at the end of its input.
        LimitedProgram cat = LimitedProgram.Require("cat");
        List<RunningProgram> running = [];
        Task<RunningProgram>? fifth = null;
        try
        {
            for (int i = 0; i < 4; i++)
            {
                running.Add(await cat.StartAsync(Path.GetTempPath()));
            }

            // With a place to be had it would have started within the call.
            fifth = cat.StartAsync(Path.GetTempPath());
            Assert.False(fifth.IsCompleted);

            await running[0].DisposeAsync();
            Assert.False((await fifth).Exit.IsCompleted);
        }
        finally
        {
            foreach (RunningProgram program in running)
            {
                await program.DisposeAsync();
            }

            if (fifth is not null)
            {
                await (await fifth).DisposeAsync();
            }
        }
    }
}
