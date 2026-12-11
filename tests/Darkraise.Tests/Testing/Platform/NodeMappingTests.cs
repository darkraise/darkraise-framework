using Darkraise.Testing.Platform;
using Darkraise.Testing.Running;
using Microsoft.Testing.Extensions.TrxReport.Abstractions;
using Microsoft.Testing.Platform.Extensions.Messages;
using TestResult = Darkraise.Testing.Running.TestResult;

namespace Darkraise.Tests.Testing.Platform;

public sealed class NodeMappingTests
{
    private static readonly TestSource Source = new("Ns", "Outer+Inner", "M", ["System.String"], "System.Void", "/x/T.cs", 12);

    [Fact]
    public void A_discovered_node_carries_identity_location_and_traits()
    {
        TestCase traited = new()
        {
            Id = "Ns.Outer+Inner.M(\"a\")",
            DisplayName = "shown",
            Source = Source,
            Traits = [new("Kind", "a"), new("Kind", "b")],
            Body = _ => ValueTask.CompletedTask,
        };

        TestNode node = NodeMapping.Discovered(traited, "asm");
        TestNode bare = NodeMapping.Discovered(Case("bare", null), "asm");

        Assert.Equal("Ns.Outer+Inner.M(\"a\")", node.Uid.Value);
        Assert.Equal("shown", node.DisplayName);
        TestMethodIdentifierProperty identifier = node.Properties.Single<TestMethodIdentifierProperty>();
        Assert.Equal(
            ("asm", "Ns", "Outer+Inner", "M", 0, "System.Void"),
            (
                identifier.AssemblyFullName,
                identifier.Namespace,
                identifier.TypeName,
                identifier.MethodName,
                identifier.MethodArity,
                identifier.ReturnTypeFullName
            )
        );
        Assert.Equal(["System.String"], identifier.ParameterTypeFullNames);
        TestFileLocationProperty location = node.Properties.Single<TestFileLocationProperty>();
        Assert.Equal(("/x/T.cs", 12, 12), (location.FilePath, location.LineSpan.Start.Line, location.LineSpan.End.Line));
        Assert.Equal(
            [("Kind", "a"), ("Kind", "b")],
            node.Properties.OfType<TestMetadataProperty>().Select(trait => (trait.Key, trait.Value)).Order()
        );
        Assert.IsType<DiscoveredTestNodeStateProperty>(node.Properties.Single<TestNodeStateProperty>());

        Assert.Equal(("bare", "bare"), (bare.Uid.Value, bare.DisplayName));
        Assert.False(bare.Properties.Any<TestMethodIdentifierProperty>());
        Assert.False(bare.Properties.Any<TestFileLocationProperty>());
        Assert.IsType<DiscoveredTestNodeStateProperty>(bare.Properties.Single<TestNodeStateProperty>());
    }

    [Theory]
    [InlineData(TestOutcome.Passed, false, typeof(PassedTestNodeStateProperty))]
    [InlineData(TestOutcome.Failed, true, typeof(TimeoutTestNodeStateProperty))]
    [InlineData(TestOutcome.Failed, false, typeof(FailedTestNodeStateProperty))]
    [InlineData(TestOutcome.Skipped, false, typeof(SkippedTestNodeStateProperty))]
    [InlineData(TestOutcome.NotRun, false, typeof(SkippedTestNodeStateProperty))]
    public void Each_outcome_maps_to_its_state(TestOutcome outcome, bool timedOut, Type state)
    {
        string? message = outcome == TestOutcome.Passed ? null : "why " + outcome;
        TestResult result = new(Case("t", Source), outcome, TimeSpan.FromMilliseconds(3), message, "") { TimedOut = timedOut };

        TestNode node = NodeMapping.Final(result, trx: false);

        TestNodeStateProperty property = node.Properties.Single<TestNodeStateProperty>();
        Assert.IsType(state, property);
        Assert.Equal("t", node.Uid.Value);
        if (outcome != TestOutcome.Passed)
        {
            Assert.IsNotType<PassedTestNodeStateProperty>(property);
            Assert.Equal(message, property.Explanation);
        }
    }

    [Fact]
    public void A_final_node_carries_timing_output_and_trx_fields()
    {
        TestResult result = new(Case("t", Source), TestOutcome.Failed, TimeSpan.FromMilliseconds(250), "broke", "line 1\n");
        TestResult quiet = new(Case("q", null), TestOutcome.Passed, TimeSpan.FromMilliseconds(5), null, "");

        TestNode trx = NodeMapping.Final(result, trx: true);
        TestNode plain = NodeMapping.Final(result, trx: false);
        TestNode bare = NodeMapping.Final(quiet, trx: true);

        Assert.Equal(TimeSpan.FromMilliseconds(250), trx.Properties.Single<TimingProperty>().GlobalTiming.Duration);
        Assert.Equal("line 1\n", trx.Properties.Single<StandardOutputProperty>().StandardOutput);
        Assert.Equal("Ns.Outer+Inner", trx.Properties.Single<TrxFullyQualifiedTypeNameProperty>().FullyQualifiedTypeName);
        Assert.Equal("broke", trx.Properties.Single<TrxExceptionProperty>().Message);
        TrxMessage message = Assert.Single(trx.Properties.Single<TrxMessagesProperty>().Messages);
        Assert.Equal("line 1\n", Assert.IsType<StandardOutputTrxMessage>(message).Message);

        Assert.Equal(TimeSpan.FromMilliseconds(250), plain.Properties.Single<TimingProperty>().GlobalTiming.Duration);
        Assert.Equal("line 1\n", plain.Properties.Single<StandardOutputProperty>().StandardOutput);
        Assert.False(plain.Properties.Any<TrxFullyQualifiedTypeNameProperty>());
        Assert.False(plain.Properties.Any<TrxExceptionProperty>());
        Assert.False(plain.Properties.Any<TrxMessagesProperty>());

        Assert.False(bare.Properties.Any<StandardOutputProperty>());
        Assert.False(bare.Properties.Any<TrxExceptionProperty>());
        Assert.Equal("q", bare.Properties.Single<TrxFullyQualifiedTypeNameProperty>().FullyQualifiedTypeName);
    }

    [Fact]
    public void The_tree_path_is_assembly_namespace_type_method()
    {
        Assert.Equal("/asm/Ns/Outer%2BInner/M", NodeMapping.TreePath(Case("Ns.Outer+Inner.M", Source), "asm"));
        Assert.Equal("/asm/A.B%2Fc%5B0%5D", NodeMapping.TreePath(Case("A.B/c[0]", null), "asm"));
    }

    private static TestCase Case(string id, TestSource? source) =>
        new()
        {
            Id = id,
            Source = source,
            Body = _ => ValueTask.CompletedTask,
        };
}
