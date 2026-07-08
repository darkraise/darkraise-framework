namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;

/// <summary>Fluent builder for <see cref="DatePicker"/>.</summary>
public class DatePickerBuilder : ViewBuilder<DatePicker, DatePickerBuilder>
{
    public DatePickerBuilder()
        : base(new DatePicker()) { }

    /// <summary>Sets the initially selected date.</summary>
    public DatePickerBuilder SelectedDate(DateTime d)
    {
        Control.SelectedDate = d;
        return this;
    }

    /// <summary>Sets a custom date format string (also switches the display format to Custom).</summary>
    public DatePickerBuilder Format(string f)
    {
        Control.Format = f;
        Control.DisplayFormat = DateTimeFormat.Custom;
        return this;
    }

    /// <summary>Sets a predefined display format.</summary>
    public DatePickerBuilder DisplayFormat(DateTimeFormat f)
    {
        Control.DisplayFormat = f;
        return this;
    }

    /// <summary>Sets the placeholder shown while no date is selected.</summary>
    public DatePickerBuilder Placeholder(string p)
    {
        Control.Placeholder = p;
        return this;
    }

    /// <summary>Restricts selectable dates to the given range.</summary>
    public DatePickerBuilder Range(DateTime min, DateTime max)
    {
        Control.MinDate = min;
        Control.MaxDate = max;
        return this;
    }

    /// <summary>Invokes the handler when the selected date changes (null when cleared).</summary>
    public DatePickerBuilder OnDateChanged(Action<DateTime?> handler)
    {
        Control.DateChanged += handler;
        return this;
    }
}
