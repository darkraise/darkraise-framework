using Darkraise.Git.Editing;

namespace Darkraise.Tests.Git;

public sealed class EditorProtocolTests
{
    // The first five paths have the shape git 2.53 passed to the editor in the 2026-10-06 probes.
    [Theory]
    [InlineData("C:/work/repo/.git/rebase-merge/git-rebase-todo", EditorRequestKind.RebaseTodo)]
    [InlineData(@"C:\work\repo\.git\rebase-merge\git-rebase-todo", EditorRequestKind.RebaseTodo)]
    [InlineData("C:/work/repo/.git/COMMIT_EDITMSG", EditorRequestKind.CommitMessage)]
    [InlineData("C:/work/repo/.git/MERGE_MSG", EditorRequestKind.CommitMessage)]
    [InlineData("C:/work/repo/.git/TAG_EDITMSG", EditorRequestKind.Other)]
    [InlineData("C:/work/repo/.git/worktrees/wt/COMMIT_EDITMSG", EditorRequestKind.CommitMessage)]
    [InlineData("C:/work/repo/.git/SQUASH_MSG", EditorRequestKind.CommitMessage)]
    [InlineData("C:/work/repo/.git/addp-hunk-edit.diff", EditorRequestKind.Other)]
    public void Requests_are_classified_by_the_file_git_asks_to_edit(string path, EditorRequestKind expected)
    {
        Assert.Equal(expected, EditorProtocol.Classify(path));
    }
}
