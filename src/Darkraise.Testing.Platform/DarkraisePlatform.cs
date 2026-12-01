using Darkraise.Testing.Running;
using Microsoft.Testing.Platform.Builder;
using Microsoft.Testing.Platform.Helpers;

namespace Darkraise.Testing.Platform;

/// <summary>Runs <c>Darkraise.Testing</c> cases as a Microsoft Testing Platform application.</summary>
public static class DarkraisePlatform
{
    /// <summary>Builds the platform application with the Darkraise.Testing framework, runs it and returns its exit code.</summary>
    /// <param name="args">The command line.</param>
    /// <param name="cases">The cases, usually <c>DarkraiseTestRegistry.Build()</c>.</param>
    /// <param name="addExtensions">Registers more platform extensions, such as the build's self-registered ones.</param>
    /// <returns>The platform's exit code.</returns>
    public static async Task<int> RunAsync(
        string[] args,
        IReadOnlyList<TestCase> cases,
        Action<ITestApplicationBuilder, string[]>? addExtensions = null
    )
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(cases);
        ITestApplicationBuilder builder = await TestApplication.CreateBuilderAsync(args).ConfigureAwait(false);
        AdapterOptions options = new();
        builder.RegisterTestFramework(
            _ => DarkraiseTestFramework.CreateCapabilities(),
            (capabilities, services) => new DarkraiseTestFramework(capabilities, services, cases)
        );
        builder.CommandLine.AddProvider(() => options);
        builder.AddTreeNodeFilterService(options);
        addExtensions?.Invoke(builder, args);
        using ITestApplication application = await builder.BuildAsync().ConfigureAwait(false);
        return await application.RunAsync().ConfigureAwait(false);
    }
}
