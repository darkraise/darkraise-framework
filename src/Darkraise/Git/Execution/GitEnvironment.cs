namespace Darkraise.Git.Execution;

public static class GitEnvironment
{
    public const string AskpassPipeVariable = "DARKRAISE_ASKPASS_PIPE";
    public const string OperationIdVariable = "DARKRAISE_GIT_OPERATION_ID";

    internal static readonly string[] RemovedVariables =
    [
        "GIT_DIR",
        "GIT_WORK_TREE",
        "GIT_INDEX_FILE",
        "GIT_NAMESPACE",
        "GIT_OBJECT_DIRECTORY",
        "GIT_ALTERNATE_OBJECT_DIRECTORIES",
        "GIT_COMMON_DIR",
        "LANGUAGE",
    ];

    internal static void Apply(
        IDictionary<string, string?> environment,
        GitRunnerOptions options,
        bool isRead,
        string operationId
    )
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(options);

        foreach (var name in RemovedVariables)
            environment.Remove(name);

        // C.UTF-8 keeps git's messages in English while MSYS2 tools (ssh, gpg, hook shells) stay UTF-8 clean.
        environment["LC_ALL"] = "C.UTF-8";
        environment["GIT_TERMINAL_PROMPT"] = "0";
        environment["GIT_EDITOR"] = "true";
        environment["GIT_SEQUENCE_EDITOR"] = "true";
        environment[OperationIdVariable] = operationId;

        // Reads must not refresh the index: that takes index.lock and races the host's own writes.
        // Writes keep whatever the user's environment says.
        if (isRead)
            environment["GIT_OPTIONAL_LOCKS"] = "0";

        // Both or neither: a helper started without the pipe variable does not know it is one and runs the whole host.
        if (!string.IsNullOrEmpty(options.AskpassExecutable) && !string.IsNullOrEmpty(options.AskpassPipeName))
        {
            environment["GIT_ASKPASS"] = options.AskpassExecutable;
            environment["SSH_ASKPASS"] = options.AskpassExecutable;
            environment["SSH_ASKPASS_REQUIRE"] = "force";
            environment["DISPLAY"] = "1";
            environment[AskpassPipeVariable] = options.AskpassPipeName;
        }

        if (options.Isolation is { } isolation)
        {
            environment["HOME"] = isolation.HomeDirectory;
            environment["GIT_CONFIG_GLOBAL"] = Path.Combine(isolation.HomeDirectory, ".gitconfig");
            environment["GIT_CONFIG_NOSYSTEM"] = "1";
            environment["GIT_AUTHOR_NAME"] = isolation.UserName;
            environment["GIT_AUTHOR_EMAIL"] = isolation.UserEmail;
            environment["GIT_COMMITTER_NAME"] = isolation.UserName;
            environment["GIT_COMMITTER_EMAIL"] = isolation.UserEmail;
        }
    }

    internal static IReadOnlyList<string> BuildArguments(
        IReadOnlyList<string> commandArguments,
        bool isRead,
        GitIsolation? isolation
    )
    {
        ArgumentNullException.ThrowIfNull(commandArguments);

        var arguments = new List<string>(commandArguments.Count + 16)
        {
            "--no-pager",
            "-c",
            "core.quotepath=off",
            "-c",
            "color.ui=never",
            "-c",
            "i18n.logOutputEncoding=utf-8",
        };

        if (!isRead)
        {
            arguments.Add("-c");
            arguments.Add("gc.auto=0");
        }

        if (isolation is not null)
        {
            arguments.AddRange([
                "-c",
                "core.autocrlf=false",
                "-c",
                "commit.gpgsign=false",
                "-c",
                "init.defaultBranch=main",
                "-c",
                "protocol.file.allow=always",
            ]);
            foreach (var setting in isolation.ExtraConfig)
            {
                arguments.Add("-c");
                arguments.Add(setting);
            }
        }

        arguments.AddRange(commandArguments);
        return arguments;
    }
}
