using System.Buffers;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Xml.XPath;
using System.Xml.Xsl;
using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Web.Bindings;

/// <summary>
/// XPath's functions over texts (XPath 1.0 §4.2) as our own, whose work on a long text counts to the script: .NET's look at
/// every character without a clock. An expression calls them under a prefix that stands for them.
/// </summary>
internal sealed class XPathTexts : IXsltContextFunction
{
    public const string Prefix = "darkraise-texts";

    private static readonly SearchValues<char> s_space = SearchValues.Create(" \t\r\n");

    private static readonly Dictionary<string, XPathTexts> s_all = new(StringComparer.Ordinal)
    {
        ["concat"] = new(2, int.MaxValue, Concat),
        ["contains"] = new(2, 2, static a => Find(a) >= 0, XPathResultType.Boolean),
        ["normalize-space"] = new(0, 1, static a => Normalized(Text(a[0]))),
        ["substring"] = new(2, 3, Substring),
        ["substring-after"] = new(2, 2, static a => Find(a) is >= 0 and var at ? Part(Text(a[0]), at + Text(a[1]).Length) : ""),
        ["substring-before"] = new(2, 2, static a => Find(a) is >= 0 and var at ? Part(Text(a[0]), 0, at) : ""),
        ["translate"] = new(3, 3, static a => Translated(Text(a[0]), Text(a[1]), Text(a[2]))),
    };

    private readonly Func<object[], object> _value;

    private XPathTexts(int least, int most, Func<object[], object> value, XPathResultType type = XPathResultType.String)
    {
        (Minargs, Maxargs, ReturnType) = (least, most, type);
        _value = value;
    }

    public int Minargs { get; }

    public int Maxargs { get; }

    public XPathResultType ReturnType { get; }

    public XPathResultType[] ArgTypes => [];

    public static XPathTexts Of(string name, int arguments) =>
        s_all.TryGetValue(name, out XPathTexts? function) && arguments >= function.Minargs && arguments <= function.Maxargs
            ? function
            : throw new XPathException("No function has this name and as many arguments.");

    public object Invoke(XsltContext xsltContext, object[] args, XPathNavigator docContext)
    {
        // A text can have more than one reader.
        for (int i = 0; i < args.Length; i++)
            args[i] = args[i] is double or bool ? args[i] : Text(args[i]);
        return _value(args.Length == 0 ? [docContext.Value] : args);
    }

    /// <summary>The expression with the calls of these functions under the prefix.</summary>
    public static string Rewritten(string expression)
    {
        var written = new StringBuilder(expression.Length + 64);
        // Whether each open bracket is that of contains(), which stands in a boolean(): .NET has a quick way for a condition
        // that cannot be a position, and does not know that of a function of ours.
        var open = new Stack<bool>();
        for (int i = 0; i < expression.Length; )
        {
            char c = expression[i];
            int end = i + 1;
            if (c is '"' or '\'')
                end = expression.IndexOf(c, i + 1) is >= 0 and var close ? close + 1 : expression.Length;
            else if (StartsName(c))
            {
                while (end < expression.Length && IsInName(expression[end]))
                    end++;
                string name = expression[i..end];
                int next = end + expression.AsSpan(end).IndexOfAnyExcept(s_space);
                if (next >= end && expression[next] == '(' && !(i > 0 && expression[i - 1] == ':') && s_all.ContainsKey(name))
                {
                    bool isCondition = name == "contains";
                    written.Append(isCondition ? "boolean(" : "").Append(Prefix).Append(':').Append(name).Append('(');
                    open.Push(isCondition);
                    i = next + 1;
                    continue;
                }
            }
            else if (c == '(')
                open.Push(false);
            else if (c == ')' && open.TryPop(out bool isCondition) && isCondition)
                written.Append(')');
            written.Append(expression, i, end - i);
            i = end;
        }
        return written.ToString();
    }

    // .NET puts an exception that ends a function into one of its own.
    public static void ThrowCause(XPathException exception)
    {
        for (Exception? cause = exception.InnerException; cause is not null; cause = cause.InnerException)
            if (cause is ScriptStoppedException or JsException)
                ExceptionDispatchInfo.Throw(cause);
    }

    public static double Number(string text) =>
        double.TryParse(
            text.AsSpan().Trim(" \t\r\n"),
            System.Globalization.NumberStyles.AllowLeadingSign | System.Globalization.NumberStyles.AllowDecimalPoint,
            System.Globalization.CultureInfo.InvariantCulture,
            out double number
        )
            ? number
            : double.NaN;

    private static bool StartsName(char c) => char.IsAsciiLetter(c) || c == '_' || c > '\x7f';

    private static bool IsInName(char c) => StartsName(c) || char.IsAsciiDigit(c) || c is '-' or '.';

    private static string Text(object argument) =>
        argument switch
        {
            string text => text,
            double number => NumberFormatter.ToString(number),
            bool truth => truth ? "true" : "false",
            XPathNodeIterator nodes => nodes.MoveNext() ? nodes.Current!.Value : "",
            _ => "",
        };

    private static double Number(object argument) =>
        argument switch
        {
            double number => number,
            bool truth => truth ? 1 : 0,
            _ => Number(Text(argument)),
        };

    private static string Concat(object[] arguments)
    {
        string[] texts = Array.ConvertAll(arguments, Text);
        long length = texts.Sum(static text => (long)text.Length);
        Count(length);
        return string.Concat(texts);
    }

    private static int Find(object[] arguments) => new TextFunctions.Search(Text(arguments[1])).IndexOf(Text(arguments[0]), 0);

    private static string Part(string text, int from, int? end = null)
    {
        int to = end ?? text.Length;
        Count(to - from);
        return text[from..to];
    }

    // Positions count from one, and both are rounded before they are added.
    private static string Substring(object[] arguments)
    {
        string text = Text(arguments[0]);
        double from = Rounded(Number(arguments[1]));
        double to = arguments.Length == 3 ? from + Rounded(Number(arguments[2])) : double.PositiveInfinity;
        from = Math.Max(from, 1);
        to = Math.Min(to, text.Length + 1.0);
        return from < to ? Part(text, (int)from - 1, (int)to - 1) : "";

        static double Rounded(double number) => Math.Floor(number + 0.5);
    }

    private static string Normalized(string text)
    {
        Count(text.Length);
        var normal = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            Heap.Pace(i);
            if (!s_space.Contains(text[i]))
                normal.Append(text[i]);
            else if (normal.Length > 0 && normal[^1] != ' ')
                normal.Append(' ');
        }
        if (normal.Length > 0 && normal[^1] == ' ')
            normal.Length--;
        return normal.ToString();
    }

    private static string Translated(string text, string from, string to)
    {
        // The first place of a character in the list decides.
        var places = new Dictionary<char, int>();
        for (int i = 0; i < from.Length; i++)
        {
            Heap.Pace(i);
            places.TryAdd(from[i], i);
        }
        Count(text.Length);
        var translated = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            Heap.Pace(i);
            if (!places.TryGetValue(text[i], out int place))
                translated.Append(text[i]);
            else if (place < to.Length)
                translated.Append(to[place]);
        }
        return translated.ToString();
    }

    private static void Count(long length)
    {
        Heap.Allocate(Heap.StringBytes(length));
        Heap.StepText((int)Math.Min(length, int.MaxValue));
    }
}
