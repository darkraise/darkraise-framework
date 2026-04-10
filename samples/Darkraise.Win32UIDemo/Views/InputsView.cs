using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIDemo.ViewModels;

namespace Darkraise.Win32UIDemo.Views;

public class InputsView : ViewBase<InputsViewModel>
{
    protected override Control BuildView(InputsViewModel vm)
    {
        return View.ScrollViewer(
            View.Stack(Orientation.Vertical, 16,
                View.Label("Inputs").FontSize(FontSize.Xl).Bold(),
                View.Label("Text input controls for forms and data entry.").Muted(),

                View.Divider(),

                // TextBox variants
                View.Label("TextBox").FontSize(FontSize.Lg).Bold(),
                View.Stack(Orientation.Vertical, 8,
                    View.Label("Default").FontSize(FontSize.Sm).Muted(),
                    View.TextBox().Placeholder("Enter text...").Width(300),

                    View.Label("With Max Length (20)").FontSize(FontSize.Sm).Muted(),
                    View.TextBox().Placeholder("Max 20 characters").MaxLength(20).Width(300),

                    View.Label("Password").FontSize(FontSize.Sm).Muted(),
                    View.TextBox().Password().Placeholder("Enter password...").Width(300),

                    View.Label("Read-only").FontSize(FontSize.Sm).Muted(),
                    View.TextBox().ReadOnly().Width(300)
                ),

                View.Divider(),

                // DatePicker
                View.Label("DatePicker").FontSize(FontSize.Lg).Bold(),
                View.Label("Date input with calendar popup. Click or press Space/Enter to open.").Muted(),
                View.Stack(Orientation.Vertical, 8,
                    View.Label("Default (today)").FontSize(FontSize.Sm).Muted(),
                    View.DatePicker().SelectedDate(DateTime.Today).Width(200),

                    View.Label("Placeholder (no date selected)").FontSize(FontSize.Sm).Muted(),
                    View.DatePicker().Placeholder("Pick a date...").Width(200),

                    View.Label("Date range constraint (next 30 days)").FontSize(FontSize.Sm).Muted(),
                    View.DatePicker()
                        .SelectedDate(DateTime.Today)
                        .Range(DateTime.Today, DateTime.Today.AddDays(30))
                        .Width(200)
                ),

                View.Label("Display Formats").FontSize(FontSize.Md).Bold(),
                View.Stack(Orientation.Vertical, 8,
                    View.Label("ISO date (yyyy-MM-dd)").FontSize(FontSize.Sm).Muted(),
                    View.DatePicker().SelectedDate(DateTime.Today).DisplayFormat(DateTimeFormat.IsoDate).Width(200),

                    View.Label("Short date (MM/dd/yyyy)").FontSize(FontSize.Sm).Muted(),
                    View.DatePicker().SelectedDate(DateTime.Today).DisplayFormat(DateTimeFormat.ShortDate).Width(200),

                    View.Label("Long date (MMMM dd, yyyy)").FontSize(FontSize.Sm).Muted(),
                    View.DatePicker().SelectedDate(DateTime.Today).DisplayFormat(DateTimeFormat.LongDate).Width(280),

                    View.Label("Medium date (dd MMM yyyy)").FontSize(FontSize.Sm).Muted(),
                    View.DatePicker().SelectedDate(DateTime.Today).DisplayFormat(DateTimeFormat.MediumDate).Width(200),

                    View.Label("Custom format (ddd, dd/MM/yyyy)").FontSize(FontSize.Sm).Muted(),
                    View.DatePicker().SelectedDate(DateTime.Today).Format("ddd, dd/MM/yyyy").Width(220)
                ),

                View.Divider(),

                // Calendar
                View.Label("Calendar").FontSize(FontSize.Lg).Bold(),
                View.Label("Inline calendar with month, year, and decade navigation.").Muted(),

                View.Label("Default").FontSize(FontSize.Md).Bold(),
                View.Stack(Orientation.Horizontal, 24,
                    View.Calendar()
                        .SelectedDate(DateTime.Today),
                    View.Calendar()
                        .Range(DateTime.Today, DateTime.Today.AddMonths(3))
                ),

                View.Label("First day of week").FontSize(FontSize.Md).Bold(),
                View.Stack(Orientation.Horizontal, 24,
                    View.Calendar()
                        .SelectedDate(DateTime.Today)
                        .FirstDayOfWeek(DayOfWeek.Monday),
                    View.Calendar()
                        .SelectedDate(DateTime.Today)
                        .FirstDayOfWeek(DayOfWeek.Saturday)
                ),

                View.Label("Options").FontSize(FontSize.Md).Bold(),
                View.Stack(Orientation.Horizontal, 24,
                    View.Calendar()
                        .SelectedDate(DateTime.Today)
                        .HideOutOfMonthDays(),
                    View.Calendar()
                        .SelectedDate(DateTime.Today)
                        .HideTodayButton()
                ),

                View.Label("Display modes").FontSize(FontSize.Md).Bold(),
                View.Stack(Orientation.Horizontal, 24,
                    View.Calendar()
                        .DisplayMode(CalendarDisplayMode.Year),
                    View.Calendar()
                        .DisplayMode(CalendarDisplayMode.Decade)
                ),

                View.Divider(),

                // Slider
                View.Label("Slider").FontSize(FontSize.Lg).Bold(),
                View.Stack(Orientation.Vertical, 8,
                    View.Label("Default (0-100)").FontSize(FontSize.Sm).Muted(),
                    View.Slider().Value(50).Width(300),

                    View.Label("Custom range (0-10, step 1)").FontSize(FontSize.Sm).Muted(),
                    View.Slider().Range(0, 10).Step(1).Value(5).Width(300),

                    View.Label("Fine control (0-1, step 0.01)").FontSize(FontSize.Sm).Muted(),
                    View.Slider().Range(0, 1).Step(0.01).Value(0.5).Width(300),

                    View.Label("Thumb shapes").FontSize(FontSize.Md).Bold(),
                    View.Slider().Value(50).Width(300).ThumbShape(SliderThumbShape.Circle),
                    View.Slider().Value(50).Width(300).ThumbShape(SliderThumbShape.RoundedRect),
                    View.Slider().Value(50).Width(300).ThumbShape(SliderThumbShape.Square),
                    View.Slider().Value(50).Width(300).ThumbShape(SliderThumbShape.Diamond),
                    View.Slider().Value(50).Width(300).ThumbShape(SliderThumbShape.Line)
                ),

                View.Divider(),

                // Toggle Switch
                View.Label("Toggle Switch").FontSize(FontSize.Lg).Bold(),
                View.Stack(Orientation.Vertical, 12,
                    View.ToggleSwitch().Label("Enable notifications").IsOn(true),
                    View.ToggleSwitch().Label("Dark mode"),
                    View.ToggleSwitch().Label("Auto-save").IsOn(true),
                    View.ToggleSwitch().Label("Disabled toggle").Enabled(false)
                ),

                View.Spacer(16)
            ).Padding(24)
        );
    }
}
