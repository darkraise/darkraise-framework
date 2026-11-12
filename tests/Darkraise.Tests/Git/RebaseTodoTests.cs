using Darkraise.Git.Rebase;

namespace Darkraise.Tests.Git;

public sealed class RebaseTodoTests
{
    // Captured from git 2.53.0 on 2026-10-06: `rebase -i --rebase-merges --update-refs --autosquash --exec "make test"`
    // over a merged side branch, with fixup!/amend!/squash! commits and a second branch in the range.
    private const string RebaseMerges =
        "label onto\n"
        + "\n"
        + "# Branch side\n"
        + "reset onto\n"
        + "pick 1da5d73 # side work\n"
        + "exec make test\n"
        + "update-ref refs/heads/side\n"
        + "\n"
        + "label side\n"
        + "\n"
        + "reset onto\n"
        + "pick ac5573a # commit a\n"
        + "exec make test\n"
        + "pick f8903f0 # commit b\n"
        + "squash cf2736d # squash! commit b\n"
        + "exec make test\n"
        + "update-ref refs/heads/stack-1\n"
        + "\n"
        + "merge -C e6a32a5 side # Merge branch 'side'\n"
        + "exec make test\n"
        + "pick 8374c8f # commit c\n"
        + "fixup b757b01 # fixup! commit c\n"
        + "fixup -C 4e83c68 # amend! commit c\n"
        + "exec make test\n"
        + "\n"
        + "# Rebase 0042955..cf2736d onto 0042955 (19 commands)\n"
        + "#\n"
        + "# Commands:\n"
        + "# p, pick <commit> = use commit\n"
        + "# r, reword <commit> = use commit, but edit the commit message\n"
        + "# e, edit <commit> = use commit, but stop for amending\n"
        + "# s, squash <commit> = use commit, but meld into previous commit\n"
        + "# f, fixup [-C | -c] <commit> = like \"squash\" but keep only the previous\n"
        + "#                    commit's log message, unless -C is used, in which case\n"
        + "#                    keep only this commit's message; -c is same as -C but\n"
        + "#                    opens the editor\n"
        + "# x, exec <command> = run command (the rest of the line) using shell\n"
        + "# b, break = stop here (continue rebase later with 'git rebase --continue')\n"
        + "# d, drop <commit> = remove commit\n"
        + "# l, label <label> = label current HEAD with a name\n"
        + "# t, reset <label> = reset HEAD to a label\n"
        + "# m, merge [-C <commit> | -c <commit>] <label> [# <oneline>]\n"
        + "#         create a merge commit using the original merge commit's\n"
        + "#         message (or the oneline, if no original merge commit was\n"
        + "#         specified); use -c <commit> to reword the commit message\n"
        + "# u, update-ref <ref> = track a placeholder for the <ref> to be updated\n"
        + "#                       to this position in the new commits. The <ref> is\n"
        + "#                       updated at the end of the rebase\n"
        + "#\n"
        + "# These lines can be re-ordered; they are executed from top to bottom.\n"
        + "#\n"
        + "# If you remove a line here THAT COMMIT WILL BE LOST.\n"
        + "#\n"
        + "# However, if you remove everything, the rebase will be aborted.\n"
        + "#\n";

    // Captured the same day from `rebase -i --rebase-merges=rebase-cousins --root` (help comments cut).
    private const string Root =
        "label onto\n"
        + "\n"
        + "# Branch side\n"
        + "reset onto\n"
        + "pick 0042955 # base\n"
        + "label branch-point\n"
        + "pick 1da5d73 # side work\n"
        + "label side\n"
        + "\n"
        + "reset branch-point # base\n"
        + "pick ac5573a # commit a\n"
        + "pick f8903f0 # commit b\n"
        + "merge -C e6a32a5 side # Merge branch 'side'\n"
        + "pick 8374c8f # commit c\n"
        + "pick b757b01 # fixup! commit c\n"
        + "pick 4e83c68 # amend! commit c\n"
        + "pick cf2736d # squash! commit b\n"
        + "\n"
        + "# Rebase cf2736d onto 806481e (14 commands)\n"
        + "#\n";

    // Captured with -c rebase.abbreviateCommands=true -c core.commentChar=';' (help comments cut).
    private const string Abbreviated =
        "p 8374c8f # commit c\n"
        + "f b757b01 # fixup! commit c\n"
        + "f -C 4e83c68 # amend! commit c\n"
        + "p cf2736d # squash! commit b\n"
        + "\n"
        + "; Rebase e6a32a5..cf2736d onto e6a32a5 (4 commands)\n"
        + ";\n";

    private static RebaseTodoItem Item(
        RebaseAction action,
        string? sha = null,
        string? subject = null,
        string? argument = null
    ) => new(action, sha, subject, argument);

    private static string CommandLines(string text) =>
        string.Concat(text.Split('\n').Where(line => line.Length > 0 && char.IsAsciiLetter(line[0])).Select(line => line + "\n"));

    [Fact]
    public void A_rebase_merges_list_is_parsed_line_by_line()
    {
        var items = RebaseTodo.Parse(RebaseMerges);

        Assert.Equal(
            new[]
            {
                Item(RebaseAction.Label, argument: "onto"),
                Item(RebaseAction.Reset, argument: "onto"),
                Item(RebaseAction.Pick, "1da5d73", "side work"),
                Item(RebaseAction.Exec, argument: "make test"),
                Item(RebaseAction.UpdateRef, argument: "refs/heads/side"),
                Item(RebaseAction.Label, argument: "side"),
                Item(RebaseAction.Reset, argument: "onto"),
                Item(RebaseAction.Pick, "ac5573a", "commit a"),
                Item(RebaseAction.Exec, argument: "make test"),
                Item(RebaseAction.Pick, "f8903f0", "commit b"),
                Item(RebaseAction.Squash, "cf2736d", "squash! commit b"),
                Item(RebaseAction.Exec, argument: "make test"),
                Item(RebaseAction.UpdateRef, argument: "refs/heads/stack-1"),
                Item(RebaseAction.Merge, "e6a32a5", "Merge branch 'side'", "-C side"),
                Item(RebaseAction.Exec, argument: "make test"),
                Item(RebaseAction.Pick, "8374c8f", "commit c"),
                Item(RebaseAction.Fixup, "b757b01", "fixup! commit c"),
                Item(RebaseAction.Fixup, "4e83c68", "amend! commit c", "-C"),
                Item(RebaseAction.Exec, argument: "make test"),
            },
            items
        );
    }

    [Theory]
    [InlineData(RebaseMerges)]
    [InlineData(Root)]
    public void Formatting_gits_own_lists_gives_back_their_command_lines(string captured)
    {
        var items = RebaseTodo.Parse(captured);

        var formatted = RebaseTodo.Format(items);

        Assert.Equal(CommandLines(captured), formatted);
        Assert.Equal(items, RebaseTodo.Parse(formatted));
    }

    [Fact]
    public void A_reset_keeps_its_subject()
    {
        var items = RebaseTodo.Parse(Root);

        Assert.Equal(14, items.Count);
        Assert.Equal(Item(RebaseAction.Reset, subject: "base", argument: "branch-point"), items[6]);
    }

    [Fact]
    public void Abbreviated_commands_and_another_comment_character_read_the_same()
    {
        var items = RebaseTodo.Parse(Abbreviated);

        Assert.Equal(
            new[]
            {
                Item(RebaseAction.Pick, "8374c8f", "commit c"),
                Item(RebaseAction.Fixup, "b757b01", "fixup! commit c"),
                Item(RebaseAction.Fixup, "4e83c68", "amend! commit c", "-C"),
                Item(RebaseAction.Pick, "cf2736d", "squash! commit b"),
            },
            items
        );
        Assert.Equal(
            "pick 8374c8f # commit c\nfixup b757b01 # fixup! commit c\nfixup -C 4e83c68 # amend! commit c\npick cf2736d # squash! commit b\n",
            RebaseTodo.Format(items)
        );
    }

    [Fact]
    public void Every_one_letter_command_reads_as_its_full_command()
    {
        const string text =
            "r 1111111 # reword it\n"
            + "e 2222222 # edit it\n"
            + "s 3333333 # squash it\n"
            + "d 4444444 # drop it\n"
            + "x make test\n"
            + "b\n"
            + "l onto\n"
            + "t onto # base\n"
            + "m -C 5555555 side # Merge side\n"
            + "m feature # Merge feature\n"
            + "u refs/heads/side\n";

        var items = RebaseTodo.Parse(text);

        Assert.Equal(
            new[]
            {
                Item(RebaseAction.Reword, "1111111", "reword it"),
                Item(RebaseAction.Edit, "2222222", "edit it"),
                Item(RebaseAction.Squash, "3333333", "squash it"),
                Item(RebaseAction.Drop, "4444444", "drop it"),
                Item(RebaseAction.Exec, argument: "make test"),
                Item(RebaseAction.Break),
                Item(RebaseAction.Label, argument: "onto"),
                Item(RebaseAction.Reset, subject: "base", argument: "onto"),
                Item(RebaseAction.Merge, "5555555", "Merge side", "-C side"),
                Item(RebaseAction.Merge, null, "Merge feature", "feature"),
                Item(RebaseAction.UpdateRef, argument: "refs/heads/side"),
            },
            items
        );
    }

    [Fact]
    public void Every_command_and_operand_form_round_trips()
    {
        const string text =
            "reword 1111111 # first\n"
            + "edit 2222222 # second\n"
            + "drop 3333333 # third\n"
            + "fixup -c 4444444 # fourth\n"
            + "break\n"
            + "exec echo hi # not a comment\n"
            + "merge -c 5555555 topic # Merge topic\n"
            + "merge -C 6666666 one two # Merge branches 'one' and 'two'\n"
            + "merge feature # Merge feature\n"
            + "merge plain\n"
            + "pick 7777777\n";

        var items = RebaseTodo.Parse(text);

        Assert.Equal(
            new[]
            {
                Item(RebaseAction.Reword, "1111111", "first"),
                Item(RebaseAction.Edit, "2222222", "second"),
                Item(RebaseAction.Drop, "3333333", "third"),
                Item(RebaseAction.Fixup, "4444444", "fourth", "-c"),
                Item(RebaseAction.Break),
                Item(RebaseAction.Exec, argument: "echo hi # not a comment"),
                Item(RebaseAction.Merge, "5555555", "Merge topic", "-c topic"),
                Item(RebaseAction.Merge, "6666666", "Merge branches 'one' and 'two'", "-C one two"),
                Item(RebaseAction.Merge, null, "Merge feature", "feature"),
                Item(RebaseAction.Merge, argument: "plain"),
                Item(RebaseAction.Pick, "7777777"),
            },
            items
        );
        Assert.Equal(text, RebaseTodo.Format(items));
    }

    [Fact]
    public void Subjects_without_a_hash_crlf_lines_and_indentation_are_accepted()
    {
        var items = RebaseTodo.Parse("  pick 1111111 an old style subject\r\n\tsquash 2222222\r\n");

        Assert.Equal(
            new[] { Item(RebaseAction.Pick, "1111111", "an old style subject"), Item(RebaseAction.Squash, "2222222") },
            items
        );
    }

    [Fact]
    public void Noop_and_comment_only_lists_are_empty_and_an_empty_list_formats_as_nothing()
    {
        Assert.Empty(RebaseTodo.Parse("noop\n\n# Rebase 29183e6..d4a6cdb onto 29183e6 (1 command)\n#\n"));
        Assert.Empty(RebaseTodo.Parse(""));
        Assert.Equal("", RebaseTodo.Format([]));
    }

    [Theory]
    [InlineData("frobnicate 1234567", "Line 1: unknown rebase command 'frobnicate'.")]
    [InlineData("pick 1111111\npick", "Line 2: expected a commit.")]
    [InlineData("exec", "Line 1: expected a command.")]
    [InlineData("label   ", "Line 1: expected a name.")]
    [InlineData("merge -C 1234567", "Line 1: merge needs a label.")]
    [InlineData("1234567 pick", "Line 1: unknown rebase command '1234567'.")]
    public void Malformed_lines_are_rejected_with_their_line_number(string text, string message)
    {
        Assert.Equal(message, Assert.Throws<FormatException>(() => RebaseTodo.Parse(text)).Message);
    }

    [Fact]
    public void Items_that_git_could_not_read_are_refused()
    {
        Assert.Throws<ArgumentException>(() => RebaseTodo.Format([Item(RebaseAction.Pick)]));
        Assert.Throws<ArgumentException>(() => RebaseTodo.Format([Item(RebaseAction.Fixup, "1234567", argument: "-x")]));
        Assert.Throws<ArgumentException>(() => RebaseTodo.Format([Item(RebaseAction.Exec, argument: "a\nb")]));
        Assert.Throws<ArgumentException>(() => RebaseTodo.Format([Item(RebaseAction.Pick, "1234567", "two\nlines")]));
        Assert.Throws<ArgumentException>(() => RebaseTodo.Format([Item(RebaseAction.Merge, "1234567")]));
    }
}
