namespace Darkraise.Tests.Git;

// As Portability/TimingTraitTests, for the Git engine: these wall-clock tests flaked in the pool's push steps, which exclude
// Category=Timing.
public sealed class GitTimingTraitTests
{
    private static readonly string[] Flakes =
    [
        typeof(AskpassServerTests).FullName
            + "."
            + nameof(AskpassServerTests.A_failing_pipe_creation_is_retried_rather_than_ending_the_server),
        typeof(GitWriteSuppressionTests).FullName
            + "."
            + nameof(GitWriteSuppressionTests.A_queued_write_under_suppression_ends_in_one_full_refresh),
        typeof(EditorServerTests).FullName
            + "."
            + nameof(EditorServerTests.The_server_keeps_listening_after_failing_to_create_a_pipe_instance),
        typeof(Sourced11HardeningAcceptanceTests).FullName
            + "."
            + nameof(
                Sourced11HardeningAcceptanceTests.A17_an_outside_work_tree_edit_inside_the_grace_window_after_an_index_only_write_is_reported
            ),
    ];

    [Fact]
    public void The_moved_pool_flakes_of_Git_are_timing_gated()
    {
        IReadOnlyList<string> unmarked = TimingTraits.Unmarked(DarkraiseTestRegistry.Build(), Flakes);

        Assert.True(unmarked.Count == 0, string.Join("\n", unmarked));
    }
}
