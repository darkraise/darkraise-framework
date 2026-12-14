using System.Globalization;
using System.Reflection;
using System.Text;
using Darkraise.Testing.Running;
using Microsoft.Testing.Extensions.TrxReport.Abstractions;
using Microsoft.Testing.Platform.Capabilities.TestFramework;
using Microsoft.Testing.Platform.CommandLine;
using Microsoft.Testing.Platform.Configurations;
using Microsoft.Testing.Platform.Extensions.Messages;
using Microsoft.Testing.Platform.Extensions.TestFramework;
using Microsoft.Testing.Platform.Logging;
using Microsoft.Testing.Platform.Requests;
using Microsoft.Testing.Platform.Services;
using Microsoft.Testing.Platform.TestHost;

namespace Darkraise.Testing.Platform;

internal sealed class DarkraiseTestFramework(
    ITestFrameworkCapabilities capabilities,
    IServiceProvider services,
    IReadOnlyList<TestCase> cases
) : ITestFramework, IDataProducer
{
    private readonly string assemblyName = Assembly.GetEntryAssembly()?.GetName().Name ?? "tests";
    private SessionOutcome? outcome;

    public bool ForceExit => outcome?.ForceExit ?? false;

    public string Uid => "Darkraise.Testing";

    public string Version => "1.0.0";

    public string DisplayName => "Darkraise.Testing";

    public string Description => "Runs Darkraise.Testing cases on Microsoft Testing Platform.";

    public Type[] DataTypesProduced => [typeof(TestNodeUpdateMessage)];

    public static ITestFrameworkCapabilities CreateCapabilities() => new TestFrameworkCapabilities(new TrxCapability());

    public Task<bool> IsEnabledAsync() => Task.FromResult(true);

    public Task<CreateTestSessionResult> CreateTestSessionAsync(CreateTestSessionContext context) =>
        Task.FromResult(new CreateTestSessionResult { IsSuccess = true });

    public Task<CloseTestSessionResult> CloseTestSessionAsync(CloseTestSessionContext context) =>
        Task.FromResult(
            new CloseTestSessionResult { IsSuccess = outcome?.IsSuccess ?? true, ErrorMessage = outcome?.ErrorMessage }
        );

    public async Task ExecuteRequestAsync(ExecuteRequestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        try
        {
            if (context.Request is TestExecutionRequest { Filter: { } filter } && !IsSupported(filter))
            {
                outcome = new SessionOutcome(false, "unsupported test filter " + filter.GetType().FullName, ForceExit: false);
                return;
            }
            switch (context.Request)
            {
                case DiscoverTestExecutionRequest discover:
                    await DiscoverAsync(discover, context).ConfigureAwait(false);
                    break;
                case RunTestExecutionRequest run:
                    await RunAsync(run, context).ConfigureAwait(false);
                    break;
            }
        }
        finally
        {
            context.Complete();
        }
    }

    private async Task DiscoverAsync(DiscoverTestExecutionRequest request, ExecuteRequestContext context)
    {
        foreach (TestCase testCase in Select(request.Filter))
        {
            await context
                .MessageBus.PublishAsync(
                    this,
                    new TestNodeUpdateMessage(request.Session.SessionUid, NodeMapping.Discovered(testCase, assemblyName))
                )
                .ConfigureAwait(false);
        }
    }

    private async Task RunAsync(RunTestExecutionRequest request, ExecuteRequestContext context)
    {
        ICommandLineOptions commandLine = services.GetCommandLineOptions();
        SessionUid session = request.Session.SessionUid;
        NodePublisher publisher = new(node => context.MessageBus.PublishAsync(this, new TestNodeUpdateMessage(session, node)));
        TestRunOptions defaults = new();
        TestRunOptions options = new()
        {
            IncludeExplicit = commandLine.IsOptionSet(AdapterOptions.IncludeExplicit),
            FailFast = commandLine.IsOptionSet(AdapterOptions.FailFast),
            Workers = Integer(commandLine, AdapterOptions.Workers) ?? defaults.Workers,
            DefaultTimeout = Integer(commandLine, AdapterOptions.TestTimeout) is { } seconds
                ? TimeSpan.FromSeconds(seconds)
                : defaults.DefaultTimeout,
            JournalPath = Single(commandLine, AdapterOptions.Journal) ?? DefaultJournal(),
            JUnitPath = Single(commandLine, AdapterOptions.JUnit),
        };
        RunSession run = new() { Trx = capabilities.GetCapability<ITrxReportCapability>() is TrxCapability { IsEnabled: true } };
        using LoggerWriter error = new(services.GetLoggerFactory().CreateLogger("Darkraise.Testing"));
        outcome = await run.RunAsync(Select(request.Filter), options, publisher, error, context.CancellationToken)
            .ConfigureAwait(false);
    }

    private string DefaultJournal()
    {
        string directory = services.GetConfiguration().GetTestResultDirectory();
        Directory.CreateDirectory(directory);
        return Path.Combine(
            directory,
            string.Create(
                CultureInfo.InvariantCulture,
                $"darkraise-{DateTime.UtcNow:yyMMddHHmmssfff}-{Environment.ProcessId}.journal"
            )
        );
    }

#pragma warning disable TPEXP // The tree-node filter is the platform's experimental filter API.
    private static bool IsSupported(ITestExecutionFilter filter) =>
        filter is NopFilter or TestNodeUidListFilter or TreeNodeFilter;
#pragma warning restore TPEXP

    private List<TestCase> Select(ITestExecutionFilter? filter)
    {
        ICommandLineOptions commandLine = services.GetCommandLineOptions();
        string[] exact = Arguments(commandLine, AdapterOptions.ExactId);
        string[] exclude = Arguments(commandLine, AdapterOptions.Exclude);
        string[] filters = Arguments(commandLine, AdapterOptions.Filter);
        KeyValuePair<string, string>[] traits = Traits(commandLine, AdapterOptions.Trait);
        KeyValuePair<string, string>[] notTraits = Traits(commandLine, AdapterOptions.NotTrait);
        (int Index, int Count)? shard =
            Single(commandLine, AdapterOptions.Shard) is { } text && TestShard.TryParse(text, out int index, out int count)
                ? (index, count)
                : null;
        HashSet<string>? uids = filter is TestNodeUidListFilter list
            ? new(list.TestNodeUids.Select(uid => uid.Value), StringComparer.Ordinal)
            : null;
#pragma warning disable TPEXP // The tree-node filter is the platform's experimental filter API.
        TreeNodeFilter? tree = filter as TreeNodeFilter;
#pragma warning restore TPEXP

        return
        [
            .. cases.Where(testCase =>
                (uids is null || uids.Contains(testCase.Id))
                && (
                    tree is null
                    || tree.MatchesFilter(
                        NodeMapping.TreePath(testCase, assemblyName),
                        NodeMapping.Discovered(testCase, assemblyName).Properties
                    )
                )
                && (exact.Length == 0 || Array.IndexOf(exact, testCase.Id) >= 0)
                && (exclude.Length == 0 || !exclude.Any(text => testCase.Id.Contains(text, StringComparison.Ordinal)))
                && (filters.Length == 0 || filters.Any(text => testCase.Id.Contains(text, StringComparison.Ordinal)))
                && (traits.Length == 0 || traits.Any(trait => Carries(testCase, trait)))
                && !notTraits.Any(trait => Carries(testCase, trait))
                && (shard is not { } selected || TestShard.Of(testCase, selected.Count) == selected.Index)
            ),
        ];
    }

    private static bool Carries(TestCase testCase, KeyValuePair<string, string> trait) =>
        testCase.Traits.Any(carried => carried.Key == trait.Key && carried.Value == trait.Value);

    private static string[] Arguments(ICommandLineOptions commandLine, string option) =>
        commandLine.TryGetOptionArgumentList(option, out string[]? arguments) ? arguments : [];

    private static string? Single(ICommandLineOptions commandLine, string option) =>
        Arguments(commandLine, option) is [.., string last] ? last : null;

    private static int? Integer(ICommandLineOptions commandLine, string option) =>
        Single(commandLine, option) is { } text && AdapterOptions.TryInteger(text, 0, int.MaxValue, out int value) ? value : null;

    private static KeyValuePair<string, string>[] Traits(ICommandLineOptions commandLine, string option) =>
        [
            .. Arguments(commandLine, option)
                .Select(text => AdapterOptions.TryTrait(text, out KeyValuePair<string, string> trait) ? trait : default)
                .Where(trait => trait.Key is not null),
        ];

    private sealed class TrxCapability : ITrxReportCapability
    {
        public bool IsSupported => true;

        public bool IsEnabled { get; private set; }

        public void Enable() => IsEnabled = true;
    }

    // The runner reports problems as text lines; each complete line becomes one platform log entry.
    private sealed class LoggerWriter(ILogger logger) : TextWriter
    {
        private readonly StringBuilder line = new();

        public override Encoding Encoding => Encoding.UTF8;

        public override void Write(char value)
        {
            lock (line)
                Append(value);
        }

        public override void Write(string? value)
        {
            lock (line)
            {
                foreach (char character in value ?? "")
                    Append(character);
            }
        }

        private void Append(char value)
        {
            if (value != '\n')
            {
                line.Append(value);
                return;
            }
            logger.LogInformation(line.ToString());
            line.Clear();
        }

        protected override void Dispose(bool disposing)
        {
            lock (line)
            {
                if (line.Length > 0)
                    logger.LogInformation(line.ToString());
                line.Clear();
            }
            base.Dispose(disposing);
        }
    }
}
