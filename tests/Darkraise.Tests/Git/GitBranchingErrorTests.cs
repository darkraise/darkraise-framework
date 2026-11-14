using System.Text;
using Darkraise.Git.Errors;
using Darkraise.Git.Execution;

namespace Darkraise.Tests.Git;

// Texts printed by git 2.53.0.windows.2 under LC_ALL=C.UTF-8 for the branching commands (probes, 2026-10-06).
public sealed class GitBranchingErrorTests
{
    private static GitRunResult Run(string command, int exitCode, string standardOutput, string standardError) =>
        new(
            ["--no-pager", "-c", "core.quotepath=off", command],
            exitCode,
            Encoding.UTF8.GetBytes(standardOutput),
            standardError,
            TimeSpan.Zero
        );

    public static TheoryData<string, int, string, string, GitErrorKind> RecordedFailures =>
        new()
        {
            {
                "push",
                1,
                "",
                "error: src refspec refs/tags/nope does not match any\nerror: failed to push some refs to '../r3.git'\n",
                GitErrorKind.Unknown
            },
            {
                "rebase",
                1,
                "f.txt: needs merge\nYou must edit all merge conflicts and then\nmark them as resolved using git add\n",
                "",
                GitErrorKind.Conflict
            },
            {
                "push",
                1,
                "",
                "remote: error: denying ref deletion for refs/heads/topic        \nTo ../r3.git\n ! [remote rejected] topic (deletion prohibited)\nerror: failed to push some refs to '../r3.git'\n",
                GitErrorKind.Unknown
            },
            {
                "push",
                1,
                "",
                "To ../r3.git\n ! [rejected]        v3 -> v3 (already exists)\nerror: failed to push some refs to '../r3.git'\nhint: Updates were rejected because the tag already exists in the remote.\n",
                GitErrorKind.NonFastForward
            },
            {
                "push",
                1,
                "",
                "pre-push: tests failed\nerror: failed to push some refs to '../e3r.git'\n",
                GitErrorKind.HookFailed
            },
        };

    [Theory]
    [MemberData(nameof(RecordedFailures))]
    public void Branching_failures_are_classified(
        string command,
        int exitCode,
        string standardOutput,
        string standardError,
        GitErrorKind expected
    )
    {
        Assert.Equal(expected, GitErrorClassifier.Classify(Run(command, exitCode, standardOutput, standardError)));
    }
}
