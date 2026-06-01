namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;

public class DatePickerBuilder : ViewBuilder<DatePicker, DatePickerBuilder>
{
    public DatePickerBuilder()
        : base(new DatePicker()) { }

    public DatePickerBuilder SelectedDate(DateTime d)
    {
        Control.SelectedDate = d;
        return this;
    }

    public DatePickerBuilder Format(string f)
    {
        Control.Format = f;
        Control.DisplayFormat = DateTimeFormat.Custom;
        return this;
    }

    public DatePickerBuilder DisplayFormat(DateTimeFormat f)
    {
        Control.DisplayFormat = f;
        return this;
    }

    public DatePickerBuilder Placeholder(string p)
    {
        Control.Placeholder = p;
        return this;
    }

    public DatePickerBuilder Range(DateTime min, DateTime max)
    {
        Control.MinDate = min;
        Control.MaxDate = max;
        return this;
    }

    public DatePickerBuilder OnDateChanged(Action<DateTime?> handler)
    {
        Control.DateChanged += handler;
        return this;
    }
}
