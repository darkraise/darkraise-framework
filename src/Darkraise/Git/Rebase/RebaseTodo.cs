using System.Text;

namespace Darkraise.Git.Rebase;

public enum RebaseAction
{
    Pick,
    Reword,
    Edit,
    Squash,
    Fixup,
    Drop,
    Exec,
    Break,
    Label,
    Reset,
    Merge,
    UpdateRef,
}

// Sha is the commit operand; Subject the text after "#"; Argument the rest: "-C"/"-c" for fixup, the command for
// exec, the label for label and reset, the ref for update-ref, and for merge the labels, preceded by "-C " or "-c "
// when the line names a commit.
public sealed record RebaseTodoItem(RebaseAction Action, string? Sha, string? Subject, string? Argument);

// The interactive rebase to-do list, as git 2.40-2.53 writes and reads it. Comments and blank lines are dropped.
public static class RebaseTodo
{
    public static IReadOnlyList<RebaseTodoItem> Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var items = new List<RebaseTodoItem>();
        var lines = text.Split('\n');
        for (var index = 0; index < lines.Length; index++)
        {
            var line = lines[index].TrimEnd('\r').TrimStart(' ', '\t');
            // A command starts with a letter; any other first character is core.commentChar ('#' unless the user
            // changed it).
            if (line.Length == 0 || !char.IsAsciiLetterOrDigit(line[0]))
                continue;

            var blank = line.IndexOfAny([' ', '\t']);
            var word = blank < 0 ? line : line[..blank];
            var rest = blank < 0 ? "" : line[blank..].TrimStart(' ', '\t');
            // git writes "noop" for an empty list; it does nothing.
            if (word == "noop")
                continue;
            if (!TryParseAction(word, out var action))
                throw new FormatException($"Line {index + 1}: unknown rebase command '{word}'.");
            items.Add(ParseItem(action, rest, index + 1));
        }

        return items;
    }

    // One line per item with the full command names. An empty list gives empty text, which makes git abort the
    // rebase ("nothing to do"); writing "noop" instead would drop every commit.
    public static string Format(IReadOnlyList<RebaseTodoItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        var text = new StringBuilder();
        foreach (var item in items)
        {
            ArgumentNullException.ThrowIfNull(item);
            text.Append(FormatItem(item)).Append('\n');
        }
        return text.ToString();
    }

    private static RebaseTodoItem ParseItem(RebaseAction action, string rest, int lineNumber)
    {
        switch (action)
        {
            case RebaseAction.Pick or RebaseAction.Reword or RebaseAction.Edit or RebaseAction.Squash or RebaseAction.Drop:
            {
                var (sha, subject) = SplitCommit(rest, lineNumber);
                return new RebaseTodoItem(action, sha, subject, null);
            }
            case RebaseAction.Fixup:
            {
                string? flag = null;
                if (rest.Length > 2 && rest[0] == '-' && rest[1] is 'C' or 'c' && rest[2] is ' ' or '\t')
                {
                    flag = rest[..2];
                    rest = rest[2..].TrimStart(' ', '\t');
                }
                var (sha, subject) = SplitCommit(rest, lineNumber);
                return new RebaseTodoItem(action, sha, subject, flag);
            }
            case RebaseAction.Exec:
                return new RebaseTodoItem(action, null, null, Required(rest, lineNumber, "a command"));
            case RebaseAction.Break:
                return new RebaseTodoItem(action, null, null, null);
            case RebaseAction.Label:
            case RebaseAction.UpdateRef:
                return new RebaseTodoItem(action, null, null, Required(rest.TrimEnd(), lineNumber, "a name"));
            case RebaseAction.Reset:
            {
                var (operands, subject) = SplitComment(rest);
                var label = operands.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
                return new RebaseTodoItem(action, null, subject, Required(label ?? "", lineNumber, "a label"));
            }
            default:
            {
                var (operands, subject) = SplitComment(rest);
                var words = operands.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
                if (words.Length >= 3 && words[0] is "-C" or "-c")
                    return new RebaseTodoItem(action, words[1], subject, $"{words[0]} {string.Join(' ', words[2..])}");
                if (words.Length == 0 || words[0].StartsWith('-'))
                    throw new FormatException($"Line {lineNumber}: merge needs a label.");
                return new RebaseTodoItem(action, null, subject, string.Join(' ', words));
            }
        }
    }

    private static string FormatItem(RebaseTodoItem item)
    {
        var name = Name(item.Action);
        return item.Action switch
        {
            RebaseAction.Pick or RebaseAction.Reword or RebaseAction.Edit or RebaseAction.Squash or RebaseAction.Drop =>
                $"{name} {RequireCommit(item)}{Comment(item.Subject)}",
            RebaseAction.Fixup => $"{name}{FixupFlag(item)} {RequireCommit(item)}{Comment(item.Subject)}",
            RebaseAction.Exec or RebaseAction.Label or RebaseAction.UpdateRef => $"{name} {Require(item.Argument, item)}",
            RebaseAction.Break => name,
            RebaseAction.Reset => $"{name} {Require(item.Argument, item)}{Comment(item.Subject)}",
            _ => $"{name} {MergeOperands(item)}{Comment(item.Subject)}",
        };
    }

    private static string FixupFlag(RebaseTodoItem item) =>
        item.Argument switch
        {
            null => "",
            "-C" or "-c" => " " + item.Argument,
            _ => throw new ArgumentException($"A fixup's argument is -C, -c or null, not '{item.Argument}'."),
        };

    private static string MergeOperands(RebaseTodoItem item)
    {
        var argument = Require(item.Argument, item);
        if (item.Sha is null)
            return argument;
        var flag = argument.StartsWith("-c ", StringComparison.Ordinal) ? "-c" : "-C";
        var labels =
            argument.StartsWith("-C ", StringComparison.Ordinal) || argument.StartsWith("-c ", StringComparison.Ordinal)
                ? argument[3..]
                : argument;
        return $"{flag} {RequireCommit(item)} {labels}";
    }

    private static string Comment(string? subject) => subject is null ? "" : " # " + Clean(subject);

    private static string Require(string? value, RebaseTodoItem item)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException($"A {Name(item.Action)} item is missing an operand: {item}.");
        return Clean(value);
    }

    // git ends the commit operand at the first blank and reads the rest as the subject, so another commit would run.
    private static string RequireCommit(RebaseTodoItem item)
    {
        var sha = Require(item.Sha, item);
        if (sha.Contains(' ') || sha.Contains('\t'))
            throw new ArgumentException($"A {Name(item.Action)} item's commit cannot hold a space or a tab: {item}.");
        return sha;
    }

    private static string Clean(string value) =>
        value.Contains('\n') || value.Contains('\r')
            ? throw new ArgumentException("A to-do item cannot hold a line break.")
            : value;

    // "<sha>", "<sha> <subject>" or "<sha> # <subject>" (git 2.53 writes the last form).
    private static (string Sha, string? Subject) SplitCommit(string rest, int lineNumber)
    {
        var blank = rest.IndexOfAny([' ', '\t']);
        var sha = Required(blank < 0 ? rest : rest[..blank], lineNumber, "a commit");
        var subject = blank < 0 ? "" : rest[blank..].Trim(' ', '\t');
        if (subject.StartsWith('#'))
            subject = subject[1..].TrimStart(' ', '\t');
        return (sha, subject.Length == 0 ? null : subject);
    }

    // Splits "<operands> # <subject>" at the first '#' that starts a word.
    private static (string Operands, string? Subject) SplitComment(string rest)
    {
        for (var i = 0; i < rest.Length; i++)
        {
            if (rest[i] == '#' && (i == 0 || rest[i - 1] is ' ' or '\t'))
            {
                var subject = rest[(i + 1)..].Trim(' ', '\t');
                return (rest[..i].Trim(' ', '\t'), subject.Length == 0 ? null : subject);
            }
        }
        return (rest.Trim(' ', '\t'), null);
    }

    private static string Required(string value, int lineNumber, string what) =>
        value.Length == 0 ? throw new FormatException($"Line {lineNumber}: expected {what}.") : value;

    private static string Name(RebaseAction action) =>
        action switch
        {
            RebaseAction.Pick => "pick",
            RebaseAction.Reword => "reword",
            RebaseAction.Edit => "edit",
            RebaseAction.Squash => "squash",
            RebaseAction.Fixup => "fixup",
            RebaseAction.Drop => "drop",
            RebaseAction.Exec => "exec",
            RebaseAction.Break => "break",
            RebaseAction.Label => "label",
            RebaseAction.Reset => "reset",
            RebaseAction.Merge => "merge",
            RebaseAction.UpdateRef => "update-ref",
            _ => throw new ArgumentOutOfRangeException(nameof(action), action, null),
        };

    // The full names and the one-letter forms rebase.abbreviateCommands writes.
    private static bool TryParseAction(string word, out RebaseAction action)
    {
        RebaseAction? parsed = word switch
        {
            "pick" or "p" => RebaseAction.Pick,
            "reword" or "r" => RebaseAction.Reword,
            "edit" or "e" => RebaseAction.Edit,
            "squash" or "s" => RebaseAction.Squash,
            "fixup" or "f" => RebaseAction.Fixup,
            "drop" or "d" => RebaseAction.Drop,
            "exec" or "x" => RebaseAction.Exec,
            "break" or "b" => RebaseAction.Break,
            "label" or "l" => RebaseAction.Label,
            "reset" or "t" => RebaseAction.Reset,
            "merge" or "m" => RebaseAction.Merge,
            "update-ref" or "u" => RebaseAction.UpdateRef,
            _ => null,
        };
        action = parsed ?? default;
        return parsed is not null;
    }
}
