using System.Globalization;

namespace Darkraise.Documents.Office.Spreadsheet;

/// <summary>A cell of a sheet.</summary>
/// <param name="address">Where it is.</param>
/// <exception cref="ArgumentOutOfRangeException">A sheet has no such cell.</exception>
public sealed class SheetCell(CellAddress address)
{
    private object? _value;
    private NumberFormat _format = NumberFormat.General;
    private string? _formula;
    private bool _isBold;

    /// <summary>Where it is.</summary>
    public CellAddress Address { get; } =
        address.IsValid ? address : throw new ArgumentOutOfRangeException(nameof(address), address, "A sheet has no such cell.");

    /// <summary>
    /// What it holds: null, a <see cref="double"/>, a <see cref="string"/>, a <see cref="bool"/> or a <see cref="CellError"/>. Any
    /// other number can be set too; a <see cref="DateTime"/>, a <see cref="DateOnly"/> and a <see cref="TimeSpan"/> are set as
    /// days, with a format that shows them if the cell has none.
    /// </summary>
    /// <exception cref="ArgumentException">A cell cannot hold what was set.</exception>
    public object? Value
    {
        get => _value;
        set
        {
            CheckChange();
            _value = value switch
            {
                null or double or string or bool or CellError => value is double number && !double.IsFinite(number)
                    ? throw new ArgumentException("A cell cannot hold a number that is not finite.", nameof(value))
                    : value,
                DateTime time => Days(
                    SheetDate.FromDateTime(time, Uses1904),
                    time.TimeOfDay == default ? "yyyy\\-mm\\-dd" : "yyyy\\-mm\\-dd hh:mm:ss"
                ),
                DateOnly date => Days(SheetDate.FromDateTime(date.ToDateTime(default), Uses1904), "yyyy\\-mm\\-dd"),
                TimeSpan span => Days(span.TotalDays, "[h]:mm:ss"),
                sbyte or byte or short or ushort or int or uint or long or ulong or float or decimal => Convert.ToDouble(
                    value,
                    CultureInfo.InvariantCulture
                ),
                _ => throw new ArgumentException($"A cell cannot hold a {value.GetType().Name}.", nameof(value)),
            };
        }
    }

    /// <summary>The formula without its <c>=</c>; null when it has none. It is not worked out here.</summary>
    public string? Formula
    {
        get => _formula;
        set
        {
            CheckChange();
            _formula = value;
        }
    }

    /// <summary>
    /// The cells that a formula fills together (one that is entered with Ctrl+Shift+Enter), for the first of them. The others
    /// have values only.
    /// </summary>
    public CellRange? ArrayRange { get; set; }

    /// <summary>How the value is shown, for example <c>0.00%</c>.</summary>
    /// <exception cref="ArgumentException">It has more characters than a format may have.</exception>
    public string Format
    {
        get => _format.Code;
        set
        {
            CheckChange();
            _format = NumberFormat.Parse(value);
        }
    }

    /// <summary>Whether it is bold.</summary>
    public bool IsBold
    {
        get => _isBold;
        set
        {
            CheckChange();
            _isBold = value;
        }
    }

    /// <summary>The value as it is shown, but for the width of the column and the language of the reader's system.</summary>
    public string Text =>
        _value switch
        {
            null => "",
            string text => _format.Format(text),
            double number => _format.Format(number, Uses1904),
            bool flag => flag ? "TRUE" : "FALSE",
            _ => _value.ToString()!,
        };

    /// <summary>The time that the value stands for; null when it is no number, or its format shows no date.</summary>
    public DateTime? Date => _value is double days && _format.IsDate ? SheetDate.ToDateTime(days, Uses1904) : null;

    internal bool Uses1904 { get; init; }

    /// <summary>Whether it was read with its row, and nothing would see a change.</summary>
    internal bool IsStreamed { get; set; }

    internal NumberFormat Look => _format;

    internal void SetFormat(NumberFormat format) => _format = format;

    private void CheckChange()
    {
        if (IsStreamed)
            throw new InvalidOperationException(
                $"The cell {Address} was read with its row. Ask the sheet for it by its address to change it."
            );
    }

    internal bool IsEmpty => _value is null && Formula is null;

    private double Days(double days, string format)
    {
        if (days < 0)
            throw new ArgumentException("A cell cannot hold a time before the year 1900 or a span below zero.", nameof(days));
        if (!_format.IsDate)
            _format = NumberFormat.Parse(format);
        return days;
    }
}
