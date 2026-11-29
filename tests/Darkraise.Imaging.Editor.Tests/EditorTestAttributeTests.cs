using Xunit;
using Xunit.Sdk;
using Xunit.v3;

namespace Darkraise.Imaging.Editor.Tests;

public sealed class EditorTestAttributeTests
{
    [EditorFact]
    public async Task AnAsyncFact_RunsAndResumesOnItsOwnUiThread()
    {
        var ui = Assert.IsType<EditorUiContext>(SynchronizationContext.Current);
        var thread = Environment.CurrentManagedThreadId;
        Assert.True(ui.IsOnUiThread);
        Assert.True(Thread.CurrentThread.IsBackground);
        Assert.Contains(nameof(AnAsyncFact_RunsAndResumesOnItsOwnUiThread), Thread.CurrentThread.Name);

        await Task.Run(() => Thread.Sleep(20), TestContext.Current.CancellationToken);

        Assert.Equal(thread, Environment.CurrentManagedThreadId);
        Assert.Same(ui, SynchronizationContext.Current);
    }

    [EditorFact]
    public void ASynchronousFact_RunsOnAUiThread()
    {
        var ui = Assert.IsType<EditorUiContext>(SynchronizationContext.Current);
        Assert.True(ui.IsOnUiThread);
    }

    [EditorFact]
    public void TheTestContext_IsTheTestsOwnInsideTheBody()
    {
        Assert.Contains(nameof(TheTestContext_IsTheTestsOwnInsideTheBody), TestContext.Current.Test!.TestDisplayName);
        Assert.False(TestContext.Current.CancellationToken.IsCancellationRequested);
        Assert.Equal("EditorTestCase", TestContext.Current.TestCase!.GetType().Name);
    }

    [EditorFact]
    public void PostOrRun_OnTheUiThread_RunsBeforeReturning()
    {
        var ui = Assert.IsType<EditorUiContext>(SynchronizationContext.Current);
        var ran = false;
        ui.PostOrRun(() => ran = true);
        Assert.True(ran);
    }

    [EditorFact]
    public async Task PostOrRun_FromAWorker_RunsLaterOnTheUiThread()
    {
        var ui = Assert.IsType<EditorUiContext>(SynchronizationContext.Current);
        var thread = Environment.CurrentManagedThreadId;
        var ranOn = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);

        await Task.Run(
            () => ui.PostOrRun(() => ranOn.SetResult(Environment.CurrentManagedThreadId)),
            TestContext.Current.CancellationToken
        );

        Assert.Equal(thread, await ranOn.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
    }

    [EditorFact]
    public async Task Send_FromAWorker_RunsOnTheUiThreadBeforeReturning()
    {
        var ui = Assert.IsType<EditorUiContext>(SynchronizationContext.Current);
        var thread = Environment.CurrentManagedThreadId;
        await Task.Run(
            () =>
            {
                var ranOn = 0;
                ui.Send(_ => ranOn = Environment.CurrentManagedThreadId, null);
                Assert.Equal(thread, ranOn);
            },
            TestContext.Current.CancellationToken
        );
    }

    [EditorFact]
    public void CreateCopy_ReturnsTheSameContext()
    {
        var ui = Assert.IsType<EditorUiContext>(SynchronizationContext.Current);
        Assert.Same(ui, ui.CreateCopy());
    }

    [EditorFact]
    public void TheRunningFactCase_SurvivesASerializationRoundTrip() => AssertRoundTrip("EditorTestCase");

    [EditorTheory]
    [InlineData(1)]
    [InlineData(2)]
    public void InlineRows_RunOnAUiThread(int row)
    {
        Assert.IsType<EditorUiContext>(SynchronizationContext.Current);
        Assert.InRange(row, 1, 2);
        Assert.Contains(TestContext.Current.TestCase!.GetType().Name, OurTestCases);
    }

    public static TheoryData<int> SerializableRows => new() { 3, 4 };

    [EditorTheory]
    [MemberData(nameof(SerializableRows))]
    public void SerializableMemberRows_RunOnAUiThread(int row)
    {
        Assert.IsType<EditorUiContext>(SynchronizationContext.Current);
        Assert.InRange(row, 3, 4);
    }

    public sealed class NotSerializable(int value)
    {
        public int Value { get; } = value;
    }

    public static IEnumerable<object[]> NonSerializableRows =>
        [
            [new NotSerializable(5)],
            [new NotSerializable(6)],
        ];

    [EditorTheory]
    [MemberData(nameof(NonSerializableRows))]
    public void NonSerializableMemberRows_RunOnAUiThread(NotSerializable row)
    {
        Assert.IsType<EditorUiContext>(SynchronizationContext.Current);
        Assert.InRange(row.Value, 5, 6);
        Assert.Equal("EditorDelayEnumeratedTestCase", TestContext.Current.TestCase!.GetType().Name);
    }

    [EditorTheory]
    [MemberData(nameof(NonSerializableRows))]
    public void TheRunningDelayEnumeratedCase_SurvivesASerializationRoundTrip(NotSerializable row)
    {
        Assert.InRange(row.Value, 5, 6);
        AssertRoundTrip("EditorDelayEnumeratedTestCase");
    }

    private static void AssertRoundTrip(string expectedType)
    {
        var testCase = TestContext.Current.TestCase!;
        Assert.Equal(expectedType, testCase.GetType().Name);
        var serialized = SerializationHelper.Instance.Serialize(testCase, testCase.GetType());
        var copy = Assert.IsAssignableFrom<IXunitTestCase>(SerializationHelper.Instance.Deserialize(serialized!));
        Assert.Equal(testCase.GetType(), copy.GetType());
        Assert.Equal(testCase.UniqueID, copy.UniqueID);
        Assert.Equal(testCase.TestCaseDisplayName, copy.TestCaseDisplayName);
    }

    public sealed class ClassRows : TheoryData<int>
    {
        public ClassRows()
        {
            Add(7);
            Add(8);
        }
    }

    [EditorTheory]
    [ClassData(typeof(ClassRows))]
    public void ClassDataRows_RunOnAUiThread(int row)
    {
        Assert.IsType<EditorUiContext>(SynchronizationContext.Current);
        Assert.InRange(row, 7, 8);
    }

    [Fact]
    public async Task ABodyException_PassesThroughAsTheSameObject()
    {
        var thrown = new InvalidOperationException("body");
        var run = new EditorUiThread("body-exception", EditorUiThread.DefaultWatchdog).RunAsync(() => throw thrown);

        Assert.Same(thrown, await Assert.ThrowsAsync<InvalidOperationException>(() => run));
    }

    [Fact]
    public async Task AnAssertSkip_PassesThroughAsTheSameObject()
    {
        Exception? thrown = null;
        var run = new EditorUiThread("skip", EditorUiThread.DefaultWatchdog).RunAsync(() =>
        {
            try
            {
                Assert.Skip("probe");
            }
            catch (Exception ex)
            {
                thrown = ex;
                throw;
            }
            return null;
        });

        // Record.ExceptionAsync rethrows skip exceptions instead of recording them, so capture by hand.
        Exception? caught = null;
        try
        {
            await run;
        }
        catch (Exception ex)
        {
            caught = ex;
        }
        Assert.NotNull(thrown);
        Assert.Same(thrown, caught);
    }

    [Fact]
    public async Task AnAssertionFailure_PassesThroughAsTheSameObject()
    {
        Exception? thrown = null;
        var run = new EditorUiThread("assertion", EditorUiThread.DefaultWatchdog).RunAsync(() => Body());

        async Task Body()
        {
            await Task.Yield();
            try
            {
                Assert.Equal(1, 2);
            }
            catch (Exception ex)
            {
                thrown = ex;
                throw;
            }
        }

        var caught = await Record.ExceptionAsync(() => run);
        Assert.NotNull(thrown);
        Assert.Same(thrown, caught);
    }

    [Fact]
    public async Task TheTestContext_FlowsIntoADirectRun()
    {
        var outer = TestContext.Current.Test;
        object? inner = null;
        await new EditorUiThread("context", EditorUiThread.DefaultWatchdog).RunAsync(() =>
        {
            inner = TestContext.Current.Test;
            return null;
        });
        Assert.Same(outer, inner);
    }

    [Fact]
    public async Task ATimeout_IsRejectedAtDiscovery_ByBothAttributes()
    {
        var fact = await new EditorFactDiscoverer().Discover(
            new DiscoveryOptions(),
            MethodNamed(nameof(ASynchronousFact_RunsOnAUiThread)),
            new EditorFactAttribute { Timeout = 100 }
        );
        var theory = await new EditorTheoryDiscoverer().Discover(
            new DiscoveryOptions(),
            MethodNamed(nameof(InlineRows_RunOnAUiThread)),
            new EditorTheoryAttribute { Timeout = 100 }
        );

        Assert.StartsWith(
            "[EditorFact] tests may not set Timeout",
            Assert.IsType<ExecutionErrorTestCase>(Assert.Single(fact)).ErrorMessage
        );
        Assert.StartsWith(
            "[EditorTheory] tests may not set Timeout",
            Assert.IsType<ExecutionErrorTestCase>(Assert.Single(theory)).ErrorMessage
        );
    }

    [Fact]
    public async Task AFactWithoutATimeout_IsDiscoveredAsAnEditorTestCase()
    {
        var fact = await new EditorFactDiscoverer().Discover(
            new DiscoveryOptions(),
            MethodNamed(nameof(ASynchronousFact_RunsOnAUiThread)),
            new EditorFactAttribute()
        );

        Assert.IsType<EditorTestCase>(Assert.Single(fact));
    }

    [Theory]
    [InlineData(nameof(InlineRows_RunOnAUiThread), new[] { 1, 2 })]
    [InlineData(nameof(SerializableMemberRows_RunOnAUiThread), new[] { 3, 4 })]
    [InlineData(nameof(ClassDataRows_RunOnAUiThread), new[] { 7, 8 })]
    public async Task EverySerializableRow_IsDiscoveredAsItsOwnEditorTestCase(string method, int[] rows)
    {
        var cases = await new EditorTheoryDiscoverer().Discover(
            new DiscoveryOptions(),
            MethodNamed(method),
            new EditorTheoryAttribute()
        );

        Assert.All(cases, testCase => Assert.IsType<EditorTestCase>(testCase));
        Assert.Equal(rows, cases.Select(testCase => (int)((XunitTestCase)testCase).TestMethodArguments[0]!).Order());
    }

    [Fact]
    public async Task NonSerializableRows_AreDiscoveredAsOneDelayEnumeratedEditorCase()
    {
        var cases = await new EditorTheoryDiscoverer().Discover(
            new DiscoveryOptions(),
            MethodNamed(nameof(NonSerializableMemberRows_RunOnAUiThread)),
            new EditorTheoryAttribute()
        );

        Assert.IsType<EditorDelayEnumeratedTestCase>(Assert.Single(cases));
    }

    private static XunitTestMethod MethodNamed(string name)
    {
        var current = Assert.IsAssignableFrom<IXunitTestMethod>(TestContext.Current.TestMethod);
        return new XunitTestMethod(current.TestClass, typeof(EditorTestAttributeTests).GetMethod(name)!, []);
    }

    private sealed class DiscoveryOptions : ITestFrameworkDiscoveryOptions
    {
        // Without pre-enumeration the discoverer returns one delay-enumerated case instead of a case per row.
        private readonly Dictionary<string, object?> _values = new() { [TestOptionsNames.Discovery.PreEnumerateTheories] = true };

        public TValue? GetValue<TValue>(string name) => _values.TryGetValue(name, out var value) ? (TValue?)value : default;

        public void SetValue<TValue>(string name, TValue value) => _values[name] = value;

        public string ToJson() => "{}";
    }

    private static readonly string[] OurTestCases = ["EditorTestCase", "EditorDelayEnumeratedTestCase"];
}
