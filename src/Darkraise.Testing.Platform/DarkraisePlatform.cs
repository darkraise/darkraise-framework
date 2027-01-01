using System.Text;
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
        WriteRedirectedOutputAsUtf8();
        // A journal's reports are rebuilt by the framework's own host, before and without the platform.
        if (args.Contains("--report-from", StringComparer.Ordinal))
            return await TestHost
                .RunAsync(args, [], Console.Out, Console.Error, TimeProvider.System, CancellationToken.None)
                .ConfigureAwait(false);
        DarkraiseTestFramework? framework = null;
        ITestApplicationBuilder builder = await TestApplication.CreateBuilderAsync(args).ConfigureAwait(false);
        AdapterOptions options = new();
        builder.RegisterTestFramework(
            _ => DarkraiseTestFramework.CreateCapabilities(),
            (capabilities, services) => framework = new DarkraiseTestFramework(capabilities, services, cases)
        );
        builder.CommandLine.AddProvider(() => options);
        builder.AddTreeNodeFilterService(options);
        addExtensions?.Invoke(builder, args);
        using ITestApplication application = await builder.BuildAsync().ConfigureAwait(false);
        int code = await application.RunAsync().ConfigureAwait(false);
        // A run that ended early can leave a test's foreground thread running; only ending the process ends it.
        if (framework?.ForceExit == true)
            Environment.Exit(code);
        return code;
    }

    // What reads a redirected stream takes it for UTF-8, as a JSON listing has to be. Windows writes it in the console's code
    // page, which has no place for most characters and makes a control character of a bullet. The platform's own writer takes
    // its encoding from Console.Out; the console itself, which others share, stays as it is.
    private static void WriteRedirectedOutputAsUtf8()
    {
        if (Console.IsOutputRedirected && Console.Out.Encoding.CodePage != Encoding.UTF8.CodePage)
            Console.SetOut(new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true });
    }
}
