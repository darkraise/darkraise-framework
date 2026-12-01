using Darkraise.Testing.Running;
using Microsoft.Testing.Extensions.TrxReport.Abstractions;
using Microsoft.Testing.Platform.Extensions.Messages;

namespace Darkraise.Testing.Platform;

internal static class NodeMapping
{
    public static TestNode Discovered(TestCase testCase, string assemblyName)
    {
        PropertyBag properties = new(DiscoveredTestNodeStateProperty.CachedInstance);
        if (testCase.Source is { } source)
        {
            properties.Add(
                new TestMethodIdentifierProperty(
                    assemblyName,
                    source.Namespace,
                    source.TypeName,
                    source.MethodName,
                    0,
                    [.. source.ParameterTypes],
                    source.ReturnType
                )
            );
            LinePosition line = new(source.Line, 0);
            properties.Add(new TestFileLocationProperty(source.FilePath, new LinePositionSpan(line, line)));
        }
        foreach (KeyValuePair<string, string> trait in testCase.Traits)
            properties.Add(new TestMetadataProperty(trait.Key, trait.Value));
        return Node(testCase, properties);
    }

    public static TestNode Final(TestResult result, bool trx)
    {
        PropertyBag properties = new(State(result));
        DateTimeOffset end = DateTimeOffset.UtcNow;
        properties.Add(new TimingProperty(new TimingInfo(end - result.Duration, end, result.Duration)));
        if (result.Output.Length > 0)
            properties.Add(new StandardOutputProperty(result.Output));
        if (trx)
        {
            TestCase testCase = result.Case;
            properties.Add(
                new TrxFullyQualifiedTypeNameProperty(
                    testCase.Source is { } source
                        ? (source.Namespace.Length == 0 ? source.TypeName : source.Namespace + "." + source.TypeName)
                        : testCase.Group ?? testCase.Id
                )
            );
            if (result.Outcome == TestOutcome.Failed)
                properties.Add(new TrxExceptionProperty(result.Message, null));
            properties.Add(
                new TrxMessagesProperty(result.Output.Length > 0 ? [new StandardOutputTrxMessage(result.Output)] : [])
            );
        }
        return Node(result.Case, properties);
    }

    public static string TreePath(TestCase testCase, string assemblyName) =>
        testCase.Source is { } source
            ? "/"
                + Uri.EscapeDataString(assemblyName)
                + "/"
                + Uri.EscapeDataString(source.Namespace)
                + "/"
                + Uri.EscapeDataString(source.TypeName)
                + "/"
                + Uri.EscapeDataString(source.MethodName)
            : "/" + Uri.EscapeDataString(assemblyName) + "/" + Uri.EscapeDataString(testCase.Id);

    private static TestNodeStateProperty State(TestResult result) =>
        result.Outcome switch
        {
            TestOutcome.Passed => PassedTestNodeStateProperty.CachedInstance,
            TestOutcome.Failed when result.TimedOut => new TimeoutTestNodeStateProperty(result.Message ?? ""),
            TestOutcome.Failed => new FailedTestNodeStateProperty(result.Message ?? ""),
            _ => new SkippedTestNodeStateProperty(result.Message),
        };

    private static TestNode Node(TestCase testCase, PropertyBag properties) =>
        new()
        {
            Uid = testCase.Id,
            DisplayName = testCase.DisplayName ?? testCase.Id,
            Properties = properties,
        };
}
