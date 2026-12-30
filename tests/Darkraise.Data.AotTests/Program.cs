using Darkraise.Data.Testing;

namespace Darkraise.Data.AotTests;

internal static class Program
{
    static Task<int> Main(string[] args) =>
        SuiteHost.RunAsync(
            args,
            DatabaseServers.FromEnvironment(),
            BehaviourSuite.All,
            LocalChecks.FromEnvironment(),
            BehaviourRunner.DefaultLimit,
            Console.Out,
            Console.Error,
            () => DateTimeOffset.UtcNow
        );
}
