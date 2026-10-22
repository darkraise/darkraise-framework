using System.IO.Pipes;
using System.Text;
using Darkraise.Git.Execution;

namespace Darkraise.Git.Credentials;

// The helper side. A host executable checks IsHelperInvocation() first thing in Main, before any UI or services,
// and returns Run(args): git and ssh start it as GIT_ASKPASS / SSH_ASKPASS with the prompt as the argument and read
// the answer from stdout. Exit code 0 means answered; 1 means cancelled, timed out, or no host listening.
public static class AskpassClient
{
    internal static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(5);

    // A backstop only: the server answers within its own PromptTimeout, and cancelling the git operation kills
    // the helper through the runner's job object.
    internal static readonly TimeSpan ResponseTimeout = TimeSpan.FromMinutes(15);

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public static bool IsHelperInvocation() =>
        IsHelperInvocation(
            Environment.GetEnvironmentVariable(GitEnvironment.AskpassPipeVariable),
            Environment.GetCommandLineArgs()
        );

    // commandLine is Environment.GetCommandLineArgs(): the executable, then the prompt git or ssh passes. The pipe
    // variable alone proves nothing: every process git starts inherits it, and the editor helper, which inherits it
    // too, carries EditorArgument where the prompt would be.
    internal static bool IsHelperInvocation(string? pipeName, string[] commandLine) =>
        !string.IsNullOrEmpty(pipeName) && commandLine.Length >= 2 && commandLine[1] != GitEnvironment.EditorArgument;

    public static int Run(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        using var output = Console.OpenStandardOutput();
        return RunAsync(
                args,
                Environment.GetEnvironmentVariable(GitEnvironment.AskpassPipeVariable),
                Environment.GetEnvironmentVariable(GitEnvironment.OperationIdVariable),
                output,
                ConnectTimeout,
                ResponseTimeout
            )
            .GetAwaiter()
            .GetResult();
    }

    internal static async Task<int> RunAsync(
        string[] args,
        string? pipeName,
        string? operationId,
        Stream output,
        TimeSpan connectTimeout,
        TimeSpan responseTimeout
    )
    {
        if (string.IsNullOrEmpty(pipeName))
            return 1;

        try
        {
            using var cancellation = new CancellationTokenSource(responseTimeout);
            var pipe = new NamedPipeClientStream(
                ".",
                pipeName,
                PipeDirection.InOut,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly
            );
            await using (pipe.ConfigureAwait(false))
            {
                await pipe.ConnectAsync(HelperPipeServer.ConnectMilliseconds(connectTimeout), cancellation.Token)
                    .ConfigureAwait(false);
                await AskpassProtocol.WriteStringAsync(pipe, operationId ?? "", cancellation.Token).ConfigureAwait(false);
                await AskpassProtocol.WriteStringAsync(pipe, string.Join(' ', args), cancellation.Token).ConfigureAwait(false);
                await pipe.FlushAsync(cancellation.Token).ConfigureAwait(false);

                var status = new byte[1];
                await pipe.ReadExactlyAsync(status, cancellation.Token).ConfigureAwait(false);
                var answer = await AskpassProtocol.ReadStringAsync(pipe, cancellation.Token).ConfigureAwait(false);
                if (status[0] != AskpassProtocol.Answered)
                    return 1;

                var bytes = Utf8NoBom.GetBytes(answer + "\n");
                await output.WriteAsync(bytes, CancellationToken.None).ConfigureAwait(false);
                await output.FlushAsync(CancellationToken.None).ConfigureAwait(false);
                return 0;
            }
        }
        catch (Exception exception)
            when (exception
                    is TimeoutException
                        or IOException
                        or UnauthorizedAccessException
                        or InvalidDataException
                        or OperationCanceledException
            )
        {
            return 1;
        }
    }
}
