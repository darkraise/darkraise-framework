namespace Darkraise.Win32UIDemo.Demos;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UIDemo.ComponentDemos;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

internal static class DateTimeDemos
{
    public static IEnumerable<Entry> Entries()
    {
        yield return new Entry(
            "DateInput",
            IconKind.CalendarDays,
            () => Page("DateInput", "Masked, typing-first date entry with culture-ordered segments.", BuildDateInput())
        );
        yield return new Entry(
            "TimePicker",
            IconKind.Clock,
            () =>
                Page(
                    "TimePicker",
                    "HH:mm entry — type, or click the clock to pick the hour and minute from dropdowns.",
                    BuildTimePicker()
                )
        );
        yield return new Entry(
            "DatePicker",
            IconKind.CalendarDays,
            () => Page("DatePicker", "Text input with a calendar popup.", BuildDatePicker())
        );
        yield return new Entry(
            "Calendar",
            IconKind.CalendarRange,
            () => Page("Calendar", "Month grid with year and decade display modes.", BuildCalendar())
        );
    }

    private static Control BuildDateInput()
    {
        // DateInput was rebuilt on the masked segment engine (Phase 7.5a, DR-22): free text
        // (Text/Placeholder/IsReadOnly) is gone — segments are the only way in, and the
        // placeholder is always the culture's own pattern letters (dd/mm/yyyy), never prose.
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Placeholder",
                """
                new DateInput { Width = 180 }
                """,
                new DateInput { Width = 180 }
            )
        );

        stack.Add(
            Section(
                "With value",
                """
                new DateInput { Width = 180, Value = new DateOnly(2026, 3, 28) }
                """,
                new DateInput { Width = 180, Value = new DateOnly(2026, 3, 28) }
            )
        );

        stack.Add(
            Section(
                "Culture",
                """
                new DateInput { Width = 180, Culture = CultureInfo.InvariantCulture, Value = new DateOnly(2026, 3, 28) }
                new DateInput { Width = 180, Culture = new CultureInfo("de-DE"), Value = new DateOnly(2026, 3, 28) }
                """,
                LabeledRow(
                    "Invariant (MM/dd/yyyy)",
                    new DateInput
                    {
                        Width = 180,
                        Culture = System.Globalization.CultureInfo.InvariantCulture,
                        Value = new DateOnly(2026, 3, 28),
                    }
                ),
                LabeledRow(
                    "German (dd.MM.yyyy)",
                    new DateInput
                    {
                        Width = 180,
                        Culture = new System.Globalization.CultureInfo("de-DE"),
                        Value = new DateOnly(2026, 3, 28),
                    }
                )
            )
        );

        stack.Add(
            Section(
                "Bounded range",
                """
                new DateInput
                {
                    Width = 180,
                    Value = new DateOnly(2026, 3, 15),
                    MinDate = new DateOnly(2026, 3, 1),
                    MaxDate = new DateOnly(2026, 3, 31),
                }
                """,
                LabeledRow(
                    "Min/Max this month",
                    new DateInput
                    {
                        Width = 180,
                        Value = new DateOnly(2026, 3, 15),
                        MinDate = new DateOnly(2026, 3, 1),
                        MaxDate = new DateOnly(2026, 3, 31),
                    }
                )
            )
        );

        stack.Add(
            Section(
                "States",
                """
                new DateInput { Width = 180, HasError = true }
                new DateInput
                {
                    Width = 180,
                    Value = new DateOnly(2026, 3, 28),
                    Enabled = false,
                }
                """,
                LabeledRow("Error", new DateInput { Width = 180, HasError = true }),
                LabeledRow(
                    "Disabled",
                    new DateInput
                    {
                        Width = 180,
                        Value = new DateOnly(2026, 3, 28),
                        Enabled = false,
                    }
                )
            )
        );

        stack.Add(
            Section(
                "In context",
                """
                new DateInput { Width = 200 }
                new DateInput { Width = 200, Value = new DateOnly(2026, 12, 31) }
                """,
                RegionField("Start date", new DateInput { Width = 200 }),
                RegionField("End date", new DateInput { Width = 200, Value = new DateOnly(2026, 12, 31) })
            )
        );

        stack.Add(BorderOptionsShowcase(() => new DateInput { Width = 180, Value = new DateOnly(2026, 3, 28) }));

        return stack;
    }

    private static Control BuildTimePicker()
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Placeholder",
                """
                new TimePicker()
                """,
                new TimePicker()
            )
        );

        stack.Add(
            Section(
                "With value",
                """
                new TimePicker { Value = new TimeOnly(14, 30) }
                """,
                new TimePicker { Value = new TimeOnly(14, 30) }
            )
        );

        stack.Add(
            Section(
                "Values",
                """
                new TimePicker { Value = new TimeOnly(9, 0) }
                new TimePicker { Value = new TimeOnly(12, 0) }
                new TimePicker { Value = new TimeOnly(18, 45) }
                """,
                LabeledRow("Morning", new TimePicker { Value = new TimeOnly(9, 0) }),
                LabeledRow("Noon", new TimePicker { Value = new TimeOnly(12, 0) }),
                LabeledRow("Evening", new TimePicker { Value = new TimeOnly(18, 45) })
            )
        );

        stack.Add(
            Section(
                "Dropdown",
                """
                // Click the clock glyph to pick the hour and minute from scrollable columns.
                new TimePicker { Value = new TimeOnly(10, 15) }

                // 15-minute granularity in the minute column
                new TimePicker { Value = new TimeOnly(10, 0), MinuteStep = 15 }
                """,
                LabeledRow("Every minute", new TimePicker { Value = new TimeOnly(10, 15) }),
                LabeledRow("15-min step", new TimePicker { Value = new TimeOnly(10, 0), MinuteStep = 15 })
            )
        );

        stack.Add(
            Section(
                "Wider entry",
                """
                new TimePicker()
                new TimePicker { Width = 120, Value = new TimeOnly(23, 15) }
                """,
                LabeledRow("Default width", new TimePicker()),
                LabeledRow("Custom width", new TimePicker { Width = 120, Value = new TimeOnly(23, 15) })
            )
        );

        stack.Add(
            Section(
                "States",
                """
                new TimePicker { Value = new TimeOnly(8, 30), IsReadOnly = true }
                new TimePicker { Text = "99:99", HasError = true }
                new TimePicker { Value = new TimeOnly(8, 30), Enabled = false }
                """,
                LabeledRow("Read-only", new TimePicker { Value = new TimeOnly(8, 30), IsReadOnly = true }),
                LabeledRow("Error", new TimePicker { Text = "99:99", HasError = true }),
                LabeledRow("Disabled", new TimePicker { Value = new TimeOnly(8, 30), Enabled = false })
            )
        );

        stack.Add(
            Section(
                "In context",
                """
                new TimePicker { Value = new TimeOnly(9, 0) }
                new TimePicker { Value = new TimeOnly(17, 30) }
                """,
                RegionField("From", new TimePicker { Value = new TimeOnly(9, 0) }),
                RegionField("To", new TimePicker { Value = new TimeOnly(17, 30) })
            )
        );

        stack.Add(BorderOptionsShowcase(() => new TimePicker { Value = new TimeOnly(14, 30) }));

        return stack;
    }

    private static Control BuildDatePicker()
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Placeholder",
                """
                new DatePicker { Width = 220 }
                """,
                new DatePicker { Width = 220 }
            )
        );

        stack.Add(
            Section(
                "With value",
                """
                new DatePicker { Width = 220, SelectedDate = new DateTime(2026, 3, 28) }
                """,
                new DatePicker { Width = 220, SelectedDate = new DateTime(2026, 3, 28) }
            )
        );

        stack.Add(
            Section(
                "Custom placeholder",
                """
                new DatePicker { Width = 220, Placeholder = "Pick a delivery date" }
                """,
                new DatePicker { Width = 220, Placeholder = "Pick a delivery date" }
            )
        );

        stack.Add(
            Section(
                "Display formats",
                """
                new DatePicker
                {
                    Width = 220,
                    SelectedDate = new DateTime(2026, 3, 28),
                    DisplayFormat = DateTimeFormat.IsoDate,
                }
                new DatePicker { DisplayFormat = DateTimeFormat.ShortDate }
                new DatePicker { DisplayFormat = DateTimeFormat.MediumDate }
                new DatePicker { DisplayFormat = DateTimeFormat.LongDate }
                new DatePicker
                {
                    DisplayFormat = DateTimeFormat.Custom,
                    Format = "ddd, dd MMM yyyy",
                }
                """,
                LabeledRow(
                    "ISO date",
                    new DatePicker
                    {
                        Width = 220,
                        SelectedDate = new DateTime(2026, 3, 28),
                        DisplayFormat = DateTimeFormat.IsoDate,
                    }
                ),
                LabeledRow(
                    "Short date",
                    new DatePicker
                    {
                        Width = 220,
                        SelectedDate = new DateTime(2026, 3, 28),
                        DisplayFormat = DateTimeFormat.ShortDate,
                    }
                ),
                LabeledRow(
                    "Medium date",
                    new DatePicker
                    {
                        Width = 220,
                        SelectedDate = new DateTime(2026, 3, 28),
                        DisplayFormat = DateTimeFormat.MediumDate,
                    }
                ),
                LabeledRow(
                    "Long date",
                    new DatePicker
                    {
                        Width = 240,
                        SelectedDate = new DateTime(2026, 3, 28),
                        DisplayFormat = DateTimeFormat.LongDate,
                    }
                ),
                LabeledRow(
                    "Custom format",
                    new DatePicker
                    {
                        Width = 220,
                        SelectedDate = new DateTime(2026, 3, 28),
                        DisplayFormat = DateTimeFormat.Custom,
                        Format = "ddd, dd MMM yyyy",
                    }
                )
            )
        );

        stack.Add(
            Section(
                "Bounded range",
                """
                new DatePicker
                {
                    Width = 220,
                    SelectedDate = new DateTime(2026, 3, 15),
                    MinDate = new DateTime(2026, 3, 1),
                    MaxDate = new DateTime(2026, 3, 31),
                }
                """,
                LabeledRow(
                    "Min/Max this month",
                    new DatePicker
                    {
                        Width = 220,
                        SelectedDate = new DateTime(2026, 3, 15),
                        MinDate = new DateTime(2026, 3, 1),
                        MaxDate = new DateTime(2026, 3, 31),
                    }
                )
            )
        );

        stack.Add(
            Section(
                "States",
                """
                new DatePicker
                {
                    Width = 220,
                    SelectedDate = new DateTime(2026, 3, 28),
                    Enabled = false,
                }
                """,
                LabeledRow(
                    "Disabled",
                    new DatePicker
                    {
                        Width = 220,
                        SelectedDate = new DateTime(2026, 3, 28),
                        Enabled = false,
                    }
                )
            )
        );

        stack.Add(
            Section(
                "In context",
                """
                new DatePicker { Width = 240, Placeholder = "Select a date" }
                """,
                RegionField("Appointment", new DatePicker { Width = 240, Placeholder = "Select a date" })
            )
        );

        stack.Add(BorderOptionsShowcase(() => new DatePicker { Width = 220, SelectedDate = new DateTime(2026, 3, 28) }));

        return stack;
    }

    private static Control BuildCalendar()
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Month view",
                """
                new Calendar
                {
                    DisplayDate = new DateTime(2026, 3, 1),
                    SelectedDate = new DateTime(2026, 3, 28),
                }
                """,
                new Calendar { DisplayDate = new DateTime(2026, 3, 1), SelectedDate = new DateTime(2026, 3, 28) }
            )
        );

        stack.Add(
            Section(
                "Display modes",
                """
                new Calendar { DisplayMode = CalendarDisplayMode.Month }
                new Calendar { DisplayMode = CalendarDisplayMode.Year }
                new Calendar { DisplayMode = CalendarDisplayMode.Decade }
                """,
                LabeledRow(
                    "Month",
                    new Calendar
                    {
                        DisplayDate = new DateTime(2026, 3, 1),
                        SelectedDate = new DateTime(2026, 3, 28),
                        DisplayMode = CalendarDisplayMode.Month,
                    }
                ),
                LabeledRow(
                    "Year",
                    new Calendar
                    {
                        DisplayDate = new DateTime(2026, 3, 1),
                        SelectedDate = new DateTime(2026, 3, 28),
                        DisplayMode = CalendarDisplayMode.Year,
                    }
                ),
                LabeledRow(
                    "Decade",
                    new Calendar
                    {
                        DisplayDate = new DateTime(2026, 3, 1),
                        SelectedDate = new DateTime(2026, 3, 28),
                        DisplayMode = CalendarDisplayMode.Decade,
                    }
                )
            )
        );

        stack.Add(
            Section(
                "States",
                """
                new Calendar { DisplayDate = new DateTime(2026, 3, 1), SelectedDate = null }
                new Calendar
                {
                    DisplayDate = new DateTime(2026, 3, 1),
                    SelectedDate = new DateTime(2026, 3, 15),
                    MinDate = new DateTime(2026, 3, 8),
                    MaxDate = new DateTime(2026, 3, 22),
                }
                new Calendar { SelectedDate = new DateTime(2026, 3, 28), Enabled = false }
                """,
                LabeledRow("No selection", new Calendar { DisplayDate = new DateTime(2026, 3, 1), SelectedDate = null }),
                LabeledRow(
                    "Bounded range",
                    new Calendar
                    {
                        DisplayDate = new DateTime(2026, 3, 1),
                        SelectedDate = new DateTime(2026, 3, 15),
                        MinDate = new DateTime(2026, 3, 8),
                        MaxDate = new DateTime(2026, 3, 22),
                    }
                ),
                LabeledRow(
                    "Disabled",
                    new Calendar
                    {
                        DisplayDate = new DateTime(2026, 3, 1),
                        SelectedDate = new DateTime(2026, 3, 28),
                        Enabled = false,
                    }
                )
            )
        );

        stack.Add(
            Section(
                "Options",
                """
                new Calendar { ShowTodayButton = false }
                new Calendar { ShowOutOfMonthDays = false }
                new Calendar { FirstDayOfWeek = DayOfWeek.Monday }
                """,
                LabeledRow(
                    "Without today button",
                    new Calendar
                    {
                        DisplayDate = new DateTime(2026, 3, 1),
                        SelectedDate = new DateTime(2026, 3, 28),
                        ShowTodayButton = false,
                    }
                ),
                LabeledRow(
                    "Hide out-of-month days",
                    new Calendar
                    {
                        DisplayDate = new DateTime(2026, 3, 1),
                        SelectedDate = new DateTime(2026, 3, 28),
                        ShowOutOfMonthDays = false,
                    }
                ),
                LabeledRow(
                    "Week starts Monday",
                    new Calendar
                    {
                        DisplayDate = new DateTime(2026, 3, 1),
                        SelectedDate = new DateTime(2026, 3, 28),
                        FirstDayOfWeek = DayOfWeek.Monday,
                    }
                )
            )
        );

        stack.Add(
            Section(
                "Sizes",
                """
                new Calendar { Width = 340, DisplayDate = new DateTime(2026, 3, 1) }
                """,
                LabeledRow("Wider grid", new Calendar { Width = 340, DisplayDate = new DateTime(2026, 3, 1) })
            )
        );

        stack.Add(
            BorderOptionsShowcase(() =>
                new Calendar { DisplayDate = new DateTime(2026, 3, 1), SelectedDate = new DateTime(2026, 3, 28) }
            )
        );

        return stack;
    }

    private static Control LabeledRow(string label, Control control)
    {
        var row = new LPC.Stack { Gap = LPC.StackGap.Xs };
        row.Add(
            new Label
            {
                Text = label,
                FontSizeKind = FontSize.Sm,
                TextColor = ThemeColor.Muted,
            }
        );
        row.Add(control);
        return row;
    }

    private static Control RegionField(string label, Control control)
    {
        var panel = RegionPanel(label, SurfaceLevel.Surface1);
        panel.Add(control);
        return panel;
    }
}
