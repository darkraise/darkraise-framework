using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace Darkraise.Remote.Ssh.Configuration;

// Parts a line of a configuration into its keyword and its arguments, as OpenSSH does.
[Experimental("DRREMOTE001")]
internal static class ConfigurationLine
{
    // False for a line that says nothing: an empty one or a comment. The rest is what stands behind the keyword and the one `=`
    // there may be, without white space at its ends.
    public static bool TryRead(string line, out string keyword, out string rest)
    {
        keyword = "";
        rest = "";
        ReadOnlySpan<char> text = line.AsSpan().TrimEnd(" \t\r\n\f").TrimStart(" \t");
        if (text.IsEmpty || text[0] == '#')
        {
            return false;
        }

        int end = text.IndexOfAny(" \t\"=");
        if (end < 0)
        {
            keyword = text.ToString();
            return true;
        }

        keyword = text[..end].ToString();
        text = text[end..].TrimStart(" \t");
        rest = (text is ['=', ..] ? text[1..].TrimStart(" \t") : text).ToString();
        return true;
    }

    // The arguments of an option. Null when a quote has no end.
    public static IReadOnlyList<string>? ReadArguments(ConfigurationKeyword keyword, string rest)
    {
        switch (keyword.Name)
        {
            case "ProxyCommand" or "KnownHostsCommand" or "LocalCommand" or "RemoteCommand" or "VersionAddendum":
                return rest.Length == 0 ? [] : [rest];
            case "ProxyJump":
                int comment = rest.IndexOf('#');
                string jump = (comment < 0 ? rest : rest[..comment]).TrimEnd(' ', '\t');
                return jump.Length == 0 ? [] : [jump];
            default:
                return Split(rest);
        }
    }

    // A quote starts and ends anywhere in an argument. A backslash takes the meaning from itself, a quote and, outside of
    // quotes, a space. Before anything else it stands for itself, as in a path of Windows. A `#` ends the line where an argument
    // could start.
    private static List<string>? Split(string text)
    {
        List<string> arguments = [];
        var argument = new StringBuilder();
        int i = 0;
        while (true)
        {
            while (i < text.Length && text[i] is ' ' or '\t')
            {
                i++;
            }

            if (i == text.Length || text[i] == '#')
            {
                return arguments;
            }

            char? quote = null;
            argument.Clear();
            for (; i < text.Length && (quote is not null || text[i] is not (' ' or '\t')); i++)
            {
                char c = text[i];
                if (
                    c == '\\'
                    && i + 1 < text.Length
                    && (text[i + 1] is '\\' or '"' or '\'' || (quote is null && text[i + 1] == ' '))
                )
                {
                    argument.Append(text[++i]);
                }
                else if (quote is null && c is '"' or '\'')
                {
                    quote = c;
                }
                else if (c == quote)
                {
                    quote = null;
                }
                else
                {
                    argument.Append(c);
                }
            }

            if (quote is not null)
            {
                return null;
            }

            arguments.Add(argument.ToString());
        }
    }
}
