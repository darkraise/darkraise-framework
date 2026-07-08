namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;

/// <summary>Fluent builder for <see cref="Calendar"/>.</summary>
public class CalendarBuilder : ViewBuilder<Calendar, CalendarBuilder>
{
    public CalendarBuilder()
        : base(new Calendar()) { }

    /// <summary>Sets the initially selected date.</summary>
    public CalendarBuilder SelectedDate(DateTime d)
    {
        Control.SelectedDate = d;
        return this;
    }

    /// <summary>Sets the month initially shown (independent of the selection).</summary>
    public CalendarBuilder DisplayDate(DateTime d)
    {
        Control.DisplayDate = d;
        return this;
    }

    /// <summary>Restricts selectable dates to the given range.</summary>
    public CalendarBuilder Range(DateTime min, DateTime max)
    {
        Control.MinDate = min;
        Control.MaxDate = max;
        return this;
    }

    /// <summary>Sets which day starts the week row.</summary>
    public CalendarBuilder FirstDayOfWeek(DayOfWeek day)
    {
        Control.FirstDayOfWeek = day;
        return this;
    }

    /// <summary>Hides the leading/trailing days that belong to adjacent months.</summary>
    public CalendarBuilder HideOutOfMonthDays()
    {
        Control.ShowOutOfMonthDays = false;
        return this;
    }

    /// <summary>Hides the Today shortcut button.</summary>
    public CalendarBuilder HideTodayButton()
    {
        Control.ShowTodayButton = false;
        return this;
    }

    /// <summary>Sets the initial view (month, year, or decade).</summary>
    public CalendarBuilder DisplayMode(CalendarDisplayMode mode)
    {
        Control.DisplayMode = mode;
        return this;
    }

    /// <summary>Invokes the handler when the selected date changes (null when cleared).</summary>
    public CalendarBuilder OnSelectedDateChanged(Action<DateTime?> handler)
    {
        Control.SelectedDateChanged += handler;
        return this;
    }

    /// <summary>Invokes the handler when the displayed month changes.</summary>
    public CalendarBuilder OnDisplayDateChanged(Action<DateTime> handler)
    {
        Control.DisplayDateChanged += handler;
        return this;
    }
}
