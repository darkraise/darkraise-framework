using System.IO.Pipes;
using Darkraise.Git.Credentials;
using Darkraise.Git.Execution;

namespace Darkraise.Git.Editing;

// The helper side. git runs GitEnvironment's editor command through sh as `<host exe> --darkraise-editor <file>`.
// A host executable checks IsHelperInvocation() first thing in Main, before AskpassClient.IsHelperInvocation():
// an editor helper also inherits the askpass variables, and only the marker argument tells the two apart. Exit code
// 0 means the host accepted the edit; 1 means it cancelled, the request failed, or no host was listening, and git
// then aborts the command.
public static class EditorClient
{
    internal static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(5);

    public static bool IsHelperInvocation()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(GitEnvironment.EditorPipeVariable)))
            return false;
        var arguments = Environment.GetCommandLineArgs();
        return arguments.Length >= 2 && arguments[1] == GitEnvironment.EditorArgument;
    }

    public static int Run(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        return RunAsync(
                args,
                Environment.GetEnvironmentVariable(GitEnvironment.EditorPipeVariable),
                Environment.GetEnvironmentVariable(GitEnvironment.OperationIdVariable),
                ConnectTimeout
            )
            .GetAwaiter()
            .GetResult();
    }

    // args are Main's arguments: the marker (optional here), then the one file git asks to edit.
    internal static async Task<int> RunAsync(string[] args, string? pipeName, string? operationId, TimeSpan connectTimeout)
    {
        var files = args.Length > 0 && args[0] == GitEnvironment.EditorArgument ? args[1..] : args;
        if (string.IsNullOrEmpty(pipeName) || files.Length != 1 || string.IsNullOrEmpty(files[0]))
            return 1;

        try
        {
            // git passes an absolute path; a relative one would be relative to git's directory, which the helper
            // inherits, so the host always receives a full path.
            var path = Path.GetFullPath(files[0]);
            var pipe = new NamedPipeClientStream(
                ".",
                pipeName,
                PipeDirection.InOut,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly
            );
            await using (pipe.ConfigureAwait(false))
            {
                await pipe.ConnectAsync(HelperPipeServer.ConnectMilliseconds(connectTimeout)).ConfigureAwait(false);
                await AskpassProtocol.WriteStringAsync(pipe, operationId ?? "", CancellationToken.None).ConfigureAwait(false);
                await AskpassProtocol.WriteStringAsync(pipe, path, CancellationToken.None).ConfigureAwait(false);
                await pipe.FlushAsync().ConfigureAwait(false);

                // No response timeout: the user edits for as long as they need, and cancelling the git operation
                // kills this helper with the rest of git's process tree.
                var status = new byte[1];
                await pipe.ReadExactlyAsync(status).ConfigureAwait(false);
                return status[0] == AskpassProtocol.Answered ? 0 : 1;
            }
        }
        catch (Exception exception)
            when (exception
                    is TimeoutException
                        or IOException
                        or UnauthorizedAccessException
                        or InvalidDataException
                        or OperationCanceledException
                        or ArgumentException
                        or NotSupportedException
            )
        {
            return 1;
        }
    }
}
