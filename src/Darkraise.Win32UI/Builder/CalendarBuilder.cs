namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;

public class CalendarBuilder : ViewBuilder<Calendar, CalendarBuilder>
{
    public CalendarBuilder()
        : base(new Calendar()) { }

    public CalendarBuilder SelectedDate(DateTime d)
    {
        Control.SelectedDate = d;
        return this;
    }

    public CalendarBuilder DisplayDate(DateTime d)
    {
        Control.DisplayDate = d;
        return this;
    }

    public CalendarBuilder Range(DateTime min, DateTime max)
    {
        Control.MinDate = min;
        Control.MaxDate = max;
        return this;
    }

    public CalendarBuilder FirstDayOfWeek(DayOfWeek day)
    {
        Control.FirstDayOfWeek = day;
        return this;
    }

    public CalendarBuilder HideOutOfMonthDays()
    {
        Control.ShowOutOfMonthDays = false;
        return this;
    }

    public CalendarBuilder HideTodayButton()
    {
        Control.ShowTodayButton = false;
        return this;
    }

    public CalendarBuilder DisplayMode(CalendarDisplayMode mode)
    {
        Control.DisplayMode = mode;
        return this;
    }

    public CalendarBuilder OnSelectedDateChanged(Action<DateTime?> handler)
    {
        Control.SelectedDateChanged += handler;
        return this;
    }

    public CalendarBuilder OnDisplayDateChanged(Action<DateTime> handler)
    {
        Control.DisplayDateChanged += handler;
        return this;
    }
}
