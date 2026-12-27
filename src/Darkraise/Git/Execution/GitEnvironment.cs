namespace Darkraise.Git.Execution;

public static class GitEnvironment
{
    public const string AskpassPipeVariable = "DARKRAISE_ASKPASS_PIPE";
    public const string OperationIdVariable = "DARKRAISE_GIT_OPERATION_ID";
    public const string EditorPipeVariable = "DARKRAISE_EDITOR_PIPE";

    // git appends the file to edit; the marker in front of it tells the host it is an editor request.
    public const string EditorArgument = "--darkraise-editor";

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

    // Prompt programs a process inherits. git falls back to them for HTTP credentials before it honours
    // GIT_TERMINAL_PROMPT, and Git for Windows' login shell exports SSH_ASKPASS as Credential Manager's dialog.
    internal static readonly string[] InheritedPromptVariables = ["GIT_ASKPASS", "SSH_ASKPASS", "SSH_ASKPASS_REQUIRE"];

    internal static void Apply(
        IDictionary<string, string?> environment,
        GitRunnerOptions options,
        bool isRead,
        string operationId,
        bool useEditor = false,
        string? indexFile = null
    )
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(options);

        foreach (var name in RemovedVariables)
            environment.Remove(name);
        // The one removed variable a run may set: the caller names the index, the user's environment does not.
        if (!string.IsNullOrEmpty(indexFile))
            environment["GIT_INDEX_FILE"] = indexFile;

        // C.UTF-8 keeps git's messages in English while MSYS2 tools (ssh, gpg, hook shells) stay UTF-8 clean.
        environment["LC_ALL"] = "C.UTF-8";
        environment["GIT_TERMINAL_PROMPT"] = "0";
        if (options.NonInteractive)
            environment["GCM_INTERACTIVE"] = "never";
        // Both or neither, as for askpass: a helper started without the pipe variable does not know it is one and
        // runs the whole host. Only a run that opted in uses the bridge; every other write keeps `true`.
        var bridge =
            useEditor && !string.IsNullOrEmpty(options.EditorExecutable) && !string.IsNullOrEmpty(options.EditorPipeName)
                ? options.EditorExecutable
                : null;
        var editor = bridge is null ? "true" : EditorCommand(bridge);
        environment["GIT_EDITOR"] = editor;
        environment["GIT_SEQUENCE_EDITOR"] = editor;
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
        else if (options.Isolation is not null || options.NonInteractive)
        {
            // An isolated run reaches none of the owner's prompts, as it reads none of the owner's config, and a
            // non-interactive run must open no dialog: an inherited askpass would answer, or stall on a dialog, where
            // the run expects "terminal prompts disabled".
            foreach (var name in InheritedPromptVariables)
                environment.Remove(name);
        }

        if (bridge is not null)
            environment[EditorPipeVariable] = options.EditorPipeName;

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

    // git runs the editor through sh, which splits on spaces and eats backslashes, so the path is single-quoted
    // (a quote inside it is closed, escaped and reopened). git appends the file after the marker argument.
    internal static string EditorCommand(string executable) =>
        "'" + executable.Replace("'", @"'\''", StringComparison.Ordinal) + "' " + EditorArgument;

    internal static IReadOnlyList<string> BuildArguments(
        IReadOnlyList<string> commandArguments,
        bool isRead,
        GitIsolation? isolation,
        bool nonInteractive = false
    )
    {
        ArgumentNullException.ThrowIfNull(commandArguments);

        var arguments = new List<string>(commandArguments.Count + 18)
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

        // git asks core.askPass between GIT_ASKPASS and SSH_ASKPASS, and a git that predates credential.interactive
        // still prompts through it. An empty value names no program and stops the fallback to SSH_ASKPASS too.
        if (nonInteractive)
        {
            arguments.Add("-c");
            arguments.Add("credential.interactive=false");
            arguments.Add("-c");
            arguments.Add("core.askPass=");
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
