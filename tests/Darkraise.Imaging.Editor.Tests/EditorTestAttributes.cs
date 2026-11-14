using System.Globalization;
using System.Runtime.CompilerServices;
using Xunit;
using Xunit.Sdk;
using Xunit.v3;

namespace Darkraise.Imaging.Editor.Tests;

/// <summary>A fact whose body runs on its own <see cref="EditorUiThread"/>.</summary>
[XunitTestCaseDiscoverer(typeof(EditorFactDiscoverer))]
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class EditorFactAttribute(
    [CallerFilePath] string? sourceFilePath = null,
    [CallerLineNumber] int sourceLineNumber = -1
) : FactAttribute(sourceFilePath, sourceLineNumber);

/// <summary>A theory whose every row runs on its own <see cref="EditorUiThread"/>.</summary>
[XunitTestCaseDiscoverer(typeof(EditorTheoryDiscoverer))]
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class EditorTheoryAttribute(
    [CallerFilePath] string? sourceFilePath = null,
    [CallerLineNumber] int sourceLineNumber = -1
) : TheoryAttribute(sourceFilePath, sourceLineNumber);

public sealed class EditorFactDiscoverer : FactDiscoverer
{
    public override ValueTask<IReadOnlyCollection<IXunitTestCase>> Discover(
        ITestFrameworkDiscoveryOptions discoveryOptions,
        IXunitTestMethod testMethod,
        IFactAttribute factAttribute
    )
    {
        ArgumentNullException.ThrowIfNull(factAttribute);
        return factAttribute.Timeout > 0
            ? new([
                EditorTestCases.TimeoutError(base.CreateTestCase(discoveryOptions, testMethod, factAttribute), "[EditorFact]"),
            ])
            : base.Discover(discoveryOptions, testMethod, factAttribute);
    }

    protected override IXunitTestCase CreateTestCase(
        ITestFrameworkDiscoveryOptions discoveryOptions,
        IXunitTestMethod testMethod,
        IFactAttribute factAttribute
    ) => EditorTestCases.Wrap(base.CreateTestCase(discoveryOptions, testMethod, factAttribute));
}

public sealed class EditorTheoryDiscoverer : TheoryDiscoverer
{
    public override async ValueTask<IReadOnlyCollection<IXunitTestCase>> Discover(
        ITestFrameworkDiscoveryOptions discoveryOptions,
        IXunitTestMethod testMethod,
        IFactAttribute factAttribute
    )
    {
        ArgumentNullException.ThrowIfNull(factAttribute);
        if (factAttribute.Timeout > 0 && factAttribute is ITheoryAttribute theoryAttribute)
        {
            var theory = await base.CreateTestCasesForTheory(discoveryOptions, testMethod, theoryAttribute);
            return [EditorTestCases.TimeoutError(theory.First(), "[EditorTheory]")];
        }

        return await base.Discover(discoveryOptions, testMethod, factAttribute);
    }

    protected override async ValueTask<IReadOnlyCollection<IXunitTestCase>> CreateTestCasesForDataRow(
        ITestFrameworkDiscoveryOptions discoveryOptions,
        IXunitTestMethod testMethod,
        ITheoryAttribute theoryAttribute,
        ITheoryDataRow dataRow,
        object?[] testMethodArguments,
        string? index
    ) =>
        [
            .. (
                await base.CreateTestCasesForDataRow(
                    discoveryOptions,
                    testMethod,
                    theoryAttribute,
                    dataRow,
                    testMethodArguments,
                    index
                )
            ).Select(EditorTestCases.Wrap),
        ];

    protected override async ValueTask<IReadOnlyCollection<IXunitTestCase>> CreateTestCasesForTheory(
        ITestFrameworkDiscoveryOptions discoveryOptions,
        IXunitTestMethod testMethod,
        ITheoryAttribute theoryAttribute
    ) => [.. (await base.CreateTestCasesForTheory(discoveryOptions, testMethod, theoryAttribute)).Select(EditorTestCases.Wrap)];
}

/// <summary>A fact, or one pre-enumerated theory row, that runs its test on an <see cref="EditorUiThread"/>.</summary>
public sealed class EditorTestCase : XunitTestCase, ISelfExecutingXunitTestCase
{
    [Obsolete("Called by the de-serializer; should only be called by deriving classes for de-serialization purposes")]
    public EditorTestCase() { }

    internal EditorTestCase(XunitTestCase source)
        : base(
            source.TestMethod,
            source.TestCaseDisplayName,
            source.UniqueID,
            source.Explicit,
            source.TestLabel,
            source.DisableParallelization,
            source.SkipExceptions,
            source.SkipReason,
            source.SkipType,
            source.SkipUnless,
            source.SkipWhen,
            source.Traits,
            source.TestMethodArguments,
            source.SourceFilePath,
            source.SourceLineNumber,
            source.Timeout
        ) { }

    public ValueTask<RunSummary> Run(
        ExplicitOption explicitOption,
        IMessageBus messageBus,
        object?[] constructorArguments,
        ExceptionAggregator aggregator,
        CancellationTokenSource cancellationTokenSource,
        ParallelMode parallelMode,
        ExecutionScheduler scheduler,
        FixtureMappingManager methodFixtureMappings
    ) =>
        EditorTestCases.Run(
            this,
            explicitOption,
            messageBus,
            constructorArguments,
            aggregator,
            cancellationTokenSource,
            parallelMode,
            scheduler,
            methodFixtureMappings
        );
}

/// <summary>A theory whose rows are enumerated at run time, each running on its own <see cref="EditorUiThread"/>.</summary>
public sealed class EditorDelayEnumeratedTestCase : XunitDelayEnumeratedTheoryTestCase, ISelfExecutingXunitTestCase
{
    [Obsolete("Called by the de-serializer; should only be called by deriving classes for de-serialization purposes")]
    public EditorDelayEnumeratedTestCase() { }

    internal EditorDelayEnumeratedTestCase(XunitDelayEnumeratedTheoryTestCase source)
        : base(
            source.TestMethod,
            source.TestCaseDisplayName,
            source.UniqueID,
            source.Explicit,
            source.SkipTestWithoutData,
            source.SkipExceptions,
            source.SkipReason,
            source.SkipType,
            source.SkipUnless,
            source.SkipWhen,
            source.Traits,
            source.SourceFilePath,
            source.SourceLineNumber,
            source.Timeout
        ) { }

    public ValueTask<RunSummary> Run(
        ExplicitOption explicitOption,
        IMessageBus messageBus,
        object?[] constructorArguments,
        ExceptionAggregator aggregator,
        CancellationTokenSource cancellationTokenSource,
        ParallelMode parallelMode,
        ExecutionScheduler scheduler,
        FixtureMappingManager methodFixtureMappings
    ) =>
        EditorTestCases.Run(
            this,
            explicitOption,
            messageBus,
            constructorArguments,
            aggregator,
            cancellationTokenSource,
            parallelMode,
            scheduler,
            methodFixtureMappings
        );
}

internal static class EditorTestCases
{
    public static IXunitTestCase Wrap(IXunitTestCase testCase) =>
        testCase switch
        {
            ExecutionErrorTestCase => testCase,
            XunitDelayEnumeratedTheoryTestCase delayEnumerated => new EditorDelayEnumeratedTestCase(delayEnumerated),
            XunitTestCase plain => new EditorTestCase(plain),
            _ => testCase,
        };

    public static ExecutionErrorTestCase TimeoutError(IXunitTestCase testCase, string attribute) =>
        new(
            testCase.TestMethod,
            testCase.TestCaseDisplayName,
            testCase.UniqueID,
            testCase.SourceFilePath,
            testCase.SourceLineNumber,
            string.Format(
                CultureInfo.InvariantCulture,
                "{0} tests may not set Timeout: the editor UI thread's watchdog bounds every test.",
                attribute
            )
        );

    // Mirrors xUnit 4.0.2's XunitRunnerHelper.RunXunitTestCase, whose test-case runner cannot be replaced;
    // recheck it against the new source on every xUnit upgrade.
    public static async ValueTask<RunSummary> Run(
        IXunitTestCase testCase,
        ExplicitOption explicitOption,
        IMessageBus messageBus,
        object?[] constructorArguments,
        ExceptionAggregator aggregator,
        CancellationTokenSource cancellationTokenSource,
        ParallelMode parallelMode,
        ExecutionScheduler scheduler,
        FixtureMappingManager methodFixtureMappings
    )
    {
        var tests = await aggregator.RunAsync(testCase.CreateTests, Array.Empty<IXunitTest>());
        if (aggregator.ToException() is { } error)
        {
            if (error.Message?.StartsWith(Xunit.v3.DynamicSkipToken.Value, StringComparison.Ordinal) == true)
            {
                return XunitRunnerHelper.SkipTestCases(
                    messageBus,
                    cancellationTokenSource,
                    [testCase],
                    error.Message[Xunit.v3.DynamicSkipToken.Value.Length..]
                );
            }

            if (testCase.SkipExceptions?.Contains(error.GetType()) == true)
            {
                var reason = string.IsNullOrEmpty(error.Message)
                    ? string.Format(CultureInfo.CurrentCulture, "Exception of type '{0}' was thrown", error.GetType().Name)
                    : error.Message;
                return XunitRunnerHelper.SkipTestCases(messageBus, cancellationTokenSource, [testCase], reason);
            }

            return XunitRunnerHelper.FailTestCases(messageBus, cancellationTokenSource, [testCase], error);
        }

        return await EditorTestCaseRunner.Instance.Run(
            testCase,
            tests,
            messageBus,
            aggregator,
            cancellationTokenSource,
            parallelMode,
            scheduler,
            testCase.TestCaseDisplayName,
            testCase.SkipReason,
            explicitOption,
            constructorArguments,
            methodFixtureMappings
        );
    }
}

internal sealed class EditorTestCaseRunner : XunitTestCaseRunnerBase<EditorTestCaseRunnerContext, IXunitTestCase, IXunitTest>
{
    public static EditorTestCaseRunner Instance { get; } = new();

    public async ValueTask<RunSummary> Run(
        IXunitTestCase testCase,
        IReadOnlyCollection<IXunitTest> tests,
        IMessageBus messageBus,
        ExceptionAggregator aggregator,
        CancellationTokenSource cancellationTokenSource,
        ParallelMode parallelMode,
        ExecutionScheduler scheduler,
        string displayName,
        string? skipReason,
        ExplicitOption explicitOption,
        object?[] constructorArguments,
        FixtureMappingManager methodFixtureMappings
    )
    {
        await using var ctxt = new EditorTestCaseRunnerContext(
            testCase,
            tests,
            explicitOption,
            messageBus,
            aggregator,
            displayName,
            skipReason,
            cancellationTokenSource,
            parallelMode,
            scheduler,
            constructorArguments,
            methodFixtureMappings
        );
        await ctxt.InitializeAsync();
        return await Run(ctxt);
    }
}

internal sealed class EditorTestCaseRunnerContext(
    IXunitTestCase testCase,
    IReadOnlyCollection<IXunitTest> tests,
    ExplicitOption explicitOption,
    IMessageBus messageBus,
    ExceptionAggregator aggregator,
    string displayName,
    string? skipReason,
    CancellationTokenSource cancellationTokenSource,
    ParallelMode parallelMode,
    ExecutionScheduler scheduler,
    object?[] constructorArguments,
    FixtureMappingManager methodFixtureMappings
)
    : XunitTestCaseRunnerBaseContext<IXunitTestCase, IXunitTest>(
        testCase,
        tests,
        explicitOption,
        messageBus,
        aggregator,
        displayName,
        skipReason,
        cancellationTokenSource,
        parallelMode,
        scheduler,
        constructorArguments,
        methodFixtureMappings
    )
{
    public override ValueTask<RunSummary> RunTest(IXunitTest test) =>
        EditorTestRunner.Instance.Run(
            test,
            MessageBus,
            ConstructorArguments,
            ExplicitOption,
            Aggregator.Clone(),
            CancellationTokenSource,
            ParallelMode,
            Scheduler,
            BeforeAfterTestAttributes,
            CaseFixtureMappings
        );
}

internal sealed class EditorTestRunner : XunitTestRunnerBase<EditorTestRunnerContext, IXunitTest>
{
    public static EditorTestRunner Instance { get; } = new();

    public async ValueTask<RunSummary> Run(
        IXunitTest test,
        IMessageBus messageBus,
        object?[] constructorArguments,
        ExplicitOption explicitOption,
        ExceptionAggregator aggregator,
        CancellationTokenSource cancellationTokenSource,
        ParallelMode parallelMode,
        ExecutionScheduler scheduler,
        IReadOnlyCollection<IBeforeAfterTestAttribute> beforeAfterAttributes,
        FixtureMappingManager caseFixtureMappings
    )
    {
        await using var ctxt = new EditorTestRunnerContext(
            test,
            explicitOption,
            messageBus,
            aggregator,
            cancellationTokenSource,
            parallelMode,
            scheduler,
            beforeAfterAttributes,
            constructorArguments,
            caseFixtureMappings
        );
        await ctxt.InitializeAsync();
        return await Run(ctxt);
    }
}

internal sealed class EditorTestRunnerContext(
    IXunitTest test,
    ExplicitOption explicitOption,
    IMessageBus messageBus,
    ExceptionAggregator aggregator,
    CancellationTokenSource cancellationTokenSource,
    ParallelMode parallelMode,
    ExecutionScheduler scheduler,
    IReadOnlyCollection<IBeforeAfterTestAttribute> beforeAfterTestAttributes,
    object?[] constructorArguments,
    FixtureMappingManager caseFixtureMappings
)
    : XunitTestRunnerBaseContext<IXunitTest>(
        test,
        explicitOption,
        messageBus,
        aggregator,
        cancellationTokenSource,
        parallelMode,
        scheduler,
        beforeAfterTestAttributes,
        constructorArguments,
        caseFixtureMappings
    )
{
    protected override object? InvokeTestMethod(object? testClassInstance) =>
        new EditorUiThread(Test.TestDisplayName, EditorUiThread.DefaultWatchdog).RunAsync(() =>
            base.InvokeTestMethod(testClassInstance)
        );
}
