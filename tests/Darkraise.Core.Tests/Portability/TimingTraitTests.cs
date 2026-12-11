using Darkraise.Testing.Running;
using Darkraise.Tests.Crawling;
using Darkraise.Tests.Git;
using Darkraise.Tests.Net.Http;

namespace Darkraise.Tests.Portability;

// The pool's push and corpus steps exclude Category=Timing; these wall-clock tests flaked there and must stay out.
public sealed class TimingTraitTests
{
    private static readonly string[] Flakes =
    [
        typeof(RestClientBodyTimeoutTests).FullName
            + "."
            + nameof(RestClientBodyTimeoutTests.StreamingBody_DefaultTimeoutAllowsAProgressingBodyToOutliveIt),
        typeof(RestClientBodyTimeoutTests).FullName
            + "."
            + nameof(RestClientBodyTimeoutTests.ResponseHeaders_StallObservesDeadline),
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
        typeof(CrawlClientTests).FullName
            + "."
            + nameof(CrawlClientTests.RobotsLoad_QueuedAdmissionAndSchedulingRetainFullTransportBudget),
    ];

    [Fact]
    public void The_moved_pool_flakes_are_timing_gated()
    {
        IReadOnlyList<string> unmarked = Unmarked(DarkraiseTestRegistry.Build(), Flakes);

        Assert.True(unmarked.Count == 0, string.Join("\n", unmarked));
    }

    [Fact]
    public void The_rule_reports_a_missing_flake_and_a_flake_without_the_trait()
    {
        TestCase[] cases =
        [
            new()
            {
                Id = "A.B.Timed",
                Traits = [new("Category", "Timing")],
                Body = _ => ValueTask.CompletedTask,
            },
            new() { Id = "A.B.Untimed", Body = _ => ValueTask.CompletedTask },
        ];

        Assert.Equal(
            ["A.B.Untimed: missing Category=Timing", "A.B.Gone: no such test"],
            Unmarked(cases, ["A.B.Timed", "A.B.Untimed", "A.B.Gone"])
        );
    }

    internal static IReadOnlyList<string> Unmarked(IEnumerable<TestCase> cases, IEnumerable<string> ids)
    {
        TestCase[] all = [.. cases];
        List<string> unmarked = [];
        foreach (string id in ids)
        {
            TestCase[] matching = [.. all.Where(c => c.Id == id || c.Id.StartsWith(id + "[", StringComparison.Ordinal))];
            if (matching.Length == 0)
                unmarked.Add($"{id}: no such test");
            else if (matching.Any(c => !c.Traits.Any(t => t.Key == "Category" && t.Value == "Timing")))
                unmarked.Add($"{id}: missing Category=Timing");
        }
        return unmarked;
    }
}
