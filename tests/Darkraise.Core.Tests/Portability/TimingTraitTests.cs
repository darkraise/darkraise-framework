using Darkraise.Testing.Running;
using Darkraise.Tests.Crawling;
using Darkraise.Tests.Net.Http;

namespace Darkraise.Tests.Portability;

// The pool's push and corpus steps exclude Category=Timing; these wall-clock tests flaked there and must stay out. Those of the Git
// engine are in GitTimingTraitTests, because CI compiles the two natively in different parts.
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
        typeof(CrawlClientTests).FullName
            + "."
            + nameof(CrawlClientTests.RobotsLoad_QueuedAdmissionAndSchedulingRetainFullTransportBudget),
    ];

    [Fact]
    public void The_moved_pool_flakes_are_timing_gated()
    {
        IReadOnlyList<string> unmarked = TimingTraits.Unmarked(DarkraiseTestRegistry.Build(), Flakes);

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
            TimingTraits.Unmarked(cases, ["A.B.Timed", "A.B.Untimed", "A.B.Gone"])
        );
    }
}
