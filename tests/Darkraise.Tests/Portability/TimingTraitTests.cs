using System.Reflection;
using Darkraise.Imaging.Tests.Kernels;
using Darkraise.Tests.Crawling;
using Darkraise.Tests.Git;
using Darkraise.Tests.Net.Http;

namespace Darkraise.Tests.Portability;

// The pool's push and corpus steps exclude Category=Timing; these wall-clock tests flaked there and must stay out.
public class TimingTraitTests
{
    private static readonly (Type Type, string Method)[] TrackedPoolFlakes =
    [
        (
            typeof(RestClientBodyTimeoutTests),
            nameof(RestClientBodyTimeoutTests.StreamingBody_DefaultTimeoutAllowsAProgressingBodyToOutliveIt)
        ),
        (typeof(RestClientBodyTimeoutTests), nameof(RestClientBodyTimeoutTests.ResponseHeaders_StallObservesDeadline)),
        (
            typeof(RestClientBodyTimeoutTests),
            nameof(RestClientBodyTimeoutTests.ResponseBody_StallObservesDefaultOrExplicitDeadline)
        ),
        (typeof(AskpassServerTests), nameof(AskpassServerTests.A_failing_pipe_creation_is_retried_rather_than_ending_the_server)),
        (
            typeof(GitWriteSuppressionTests),
            nameof(GitWriteSuppressionTests.A_queued_write_under_suppression_ends_in_one_full_refresh)
        ),
        (typeof(TileJobsTests), nameof(TileJobsTests.PreCancelledToken_ThrowsOceWithoutHanging)),
        (typeof(EditorServerTests), nameof(EditorServerTests.The_server_keeps_listening_after_failing_to_create_a_pipe_instance)),
        (
            typeof(Sourced11HardeningAcceptanceTests),
            nameof(
                Sourced11HardeningAcceptanceTests.A17_an_outside_work_tree_edit_inside_the_grace_window_after_an_index_only_write_is_reported
            )
        ),
        (typeof(CrawlClientTests), nameof(CrawlClientTests.RobotsLoad_QueuedAdmissionAndSchedulingRetainFullTransportBudget)),
    ];

    [Fact]
    public void The_tracked_pool_flakes_are_timing_gated()
    {
        string[] unmarked = TrackedPoolFlakes
            .Where(flake => !IsTiming(flake.Type) && !IsTiming(flake.Type.GetMethod(flake.Method)!))
            .Select(flake => $"{flake.Type.Name}.{flake.Method}")
            .ToArray();

        Assert.True(unmarked.Length == 0, "Missing [Trait(\"Category\", \"Timing\")]:\n" + string.Join("\n", unmarked));
    }

    private static bool IsTiming(MemberInfo member) =>
        member.GetCustomAttributes<TraitAttribute>().Any(trait => trait.Name == "Category" && trait.Value == "Timing");
}
