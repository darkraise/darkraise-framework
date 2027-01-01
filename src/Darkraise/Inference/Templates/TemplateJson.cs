using System.Globalization;

namespace Darkraise.Inference.Templates;

/// <summary>
/// Writes a value as Python's <c>json.dumps</c> does. All of it counts as text of a message when any part is: the quotes and
/// escapes between the parts are chosen by what stands in them.
/// </summary>
internal sealed class TemplateJson
{
    private const int MaxIndent = 16;

    private readonly TemplateBudget _budget;
    private readonly MarkedTextBuilder _text;
    private readonly bool _isAscii;
    private readonly int? _indent;
    private readonly bool _isSorted;
    private readonly string _itemSeparator;
    private readonly string _keySeparator;
    private readonly TemplateContext _context;
    private int _depth;
    private bool _hasMessageText;

    private TemplateJson(TemplateContext context, object? isAscii, object? indent, object? separators, object? isSorted)
    {
        _context = context;
        _budget = context.Budget;
        _text = context.NewText();
        _isAscii = TemplateValues.IsTrue(isAscii);
        _isSorted = TemplateValues.IsTrue(isSorted);
        if (indent is not null)
        {
            if (!TemplateValues.TryGetNumber(indent, out long width) || width > MaxIndent)
                throw new TemplateFailure($"it gives 'tojson' an indent that is no number up to {MaxIndent}");
            _indent = (int)Math.Max(width, 0);
        }

        (_itemSeparator, _keySeparator) = separators switch
        {
            null => (_indent is null ? ", " : ",", ": "),
            ListValue { Items: [MarkedText item, MarkedText key] } => (item.Text, key.Text),
            _ => throw new TemplateFailure("it gives 'tojson' separators that are not two texts"),
        };
        _hasMessageText = separators is ListValue given && given.Items.Any(item => ((MarkedText)item!).HasMessageText);
    }

    internal static MarkedText Write(
        TemplateContext context,
        object? value,
        object? isAscii,
        object? indent,
        object? separators,
        object? isSorted
    )
    {
        TemplateJson json = new(context, isAscii, indent, separators, isSorted);
        json.WriteValue(value);
        return MarkedText.From(json._text.Build().Text, json._hasMessageText);
    }

    /// <summary>Writes a value as <c>tojson</c> does without an argument.</summary>
    internal static string Write(TemplateContext context, object? value) =>
        Write(context, value, isAscii: false, indent: null, separators: null, isSorted: false).Text;

    private void WriteValue(object? value)
    {
        _budget.Spend();
        switch (value)
        {
            case null:
                _text.Append("null");
                break;
            case bool flag:
                _text.Append(flag ? "true" : "false");
                break;
            case long number:
                _text.Append(number.ToString(CultureInfo.InvariantCulture));
                break;
            case NumberValue number:
                _hasMessageText = true;
                _text.Append(number.Text);
                break;
            case MarkedText text:
                WriteText(text);
                break;
            case ListValue list:
                WriteAll('[', list.Items, WriteValue, ']');
                break;
            case MapValue map:
                WriteAll(
                    '{',
                    _isSorted ? TemplateFunctions.SortByKey(_context, map.Entries, key => key) : map.Entries,
                    entry =>
                    {
                        WriteText(entry.Key);
                        _text.Append(_keySeparator);
                        WriteValue(entry.Value);
                    },
                    '}'
                );
                break;
            default:
                throw new TemplateFailure($"it writes {TemplateValues.Describe(value)} as JSON");
        }
    }

    private void WriteAll<T>(char open, IEnumerable<T> parts, Action<T> write, char close)
    {
        _budget.Enter();
        _depth++;
        _text.Append(open.ToString());
        bool isEmpty = true;
        foreach (T part in parts)
        {
            if (!isEmpty)
                _text.Append(_itemSeparator);
            BreakLine();
            write(part);
            isEmpty = false;
        }

        _depth--;
        if (!isEmpty)
            BreakLine();
        _text.Append(close.ToString());
        _budget.Leave();
    }

    private void BreakLine()
    {
        if (_indent is { } width)
            _text.Append("\n" + new string(' ', width * _depth));
    }

    private void WriteText(MarkedText text)
    {
        _hasMessageText |= text.HasMessageText;
        _text.Append("\"");
        int done = 0;
        for (int i = 0; i < text.Text.Length; i++)
        {
            if (Escape(text.Text[i]) is not { } escape)
                continue;
            _text.Append(text, done, i - done).Append(escape);
            done = i + 1;
        }

        _text.Append(text, done, text.Text.Length - done).Append("\"");
    }

    private string? Escape(char c) =>
        c switch
        {
            '"' => "\\\"",
            '\\' => "\\\\",
            '\n' => "\\n",
            '\r' => "\\r",
            '\t' => "\\t",
            '\b' => "\\b",
            '\f' => "\\f",
            < ' ' => $"\\u{(int)c:x4}",
            > '~' when _isAscii => $"\\u{(int)c:x4}",
            _ => null,
        };
}
