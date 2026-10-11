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
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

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
        // TimePicker was rebased on the masked segment engine (Phase 7.5b, decision 7): it no
        // longer subclasses TextBox, so Text/IsReadOnly are gone — typing still works, through the
        // engine's segments. Alt+Down/F4 open the dropdown from the keyboard (bare Up/Down step the
        // active segment instead); Esc/Enter/click-away all restore focus to the field (DR-24).
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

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
                // Click the clock glyph (or press Alt+Down / F4) to pick the hour and minute from
                // scrollable columns. Typing while the dropdown is open keeps editing the segments
                // and live-scrolls the columns to match.
                new TimePicker { Value = new TimeOnly(10, 15) }

                // 15-minute granularity in the minute column — typed off-step minutes still win.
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
                new TimePicker { Width = 160, Value = new TimeOnly(23, 15) }
                """,
                LabeledRow("Default width", new TimePicker()),
                LabeledRow("Custom width", new TimePicker { Width = 160, Value = new TimeOnly(23, 15) })
            )
        );

        stack.Add(
            Section(
                "States",
                """
                new TimePicker { Value = new TimeOnly(8, 30), HasError = true }
                new TimePicker { Value = new TimeOnly(8, 30), Enabled = false }
                """,
                LabeledRow("Error", new TimePicker { Value = new TimeOnly(8, 30), HasError = true }),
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
        // DatePicker was rebased on the masked segment engine + a calendar trigger strip (Phase
        // 7.5b, decision 8): Placeholder is gone (the placeholder is always the pattern letters, per
        // DateInput) and Format now feeds the segment pattern directly. Presets with textual month
        // tokens (MediumDate/LongDate: MMM/MMMM) no longer render as literal text under a masked
        // field — they're dropped from this demo; IsoDate/ShortDate stay fully numeric and unaffected.
        // Click the calendar glyph (or press Alt+Down / F4) to open the popover; Alt+Down/F4
        // additionally move focus into the grid for arrow-key browsing (Enter commits and closes).
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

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
                "Display formats",
                """
                // DisplayFormat/Format must be set BEFORE SelectedDate: Format re-derives the
                // segment pattern and wipes whatever was typed/held (decision 8, "invalidates" —
                // mirrors DateInput's Culture-before-Value ordering requirement), and C# object
                // initializers apply members in the order written.
                new DatePicker
                {
                    Width = 220,
                    DisplayFormat = DateTimeFormat.IsoDate,
                    SelectedDate = new DateTime(2026, 3, 28),
                }
                new DatePicker { DisplayFormat = DateTimeFormat.ShortDate }

                // Format feeds the segment pattern directly — any numeric .NET custom format works.
                new DatePicker
                {
                    DisplayFormat = DateTimeFormat.Custom,
                    Format = "dd-MM-yyyy",
                    SelectedDate = new DateTime(2026, 3, 28),
                }
                """,
                LabeledRow(
                    "ISO date",
                    new DatePicker
                    {
                        Width = 220,
                        DisplayFormat = DateTimeFormat.IsoDate,
                        SelectedDate = new DateTime(2026, 3, 28),
                    }
                ),
                LabeledRow(
                    "Short date",
                    new DatePicker
                    {
                        Width = 220,
                        DisplayFormat = DateTimeFormat.ShortDate,
                        SelectedDate = new DateTime(2026, 3, 28),
                    }
                ),
                LabeledRow(
                    "Custom format (dd-MM-yyyy)",
                    new DatePicker
                    {
                        Width = 220,
                        DisplayFormat = DateTimeFormat.Custom,
                        Format = "dd-MM-yyyy",
                        SelectedDate = new DateTime(2026, 3, 28),
                    }
                )
            )
        );

        stack.Add(
            Section(
                "Culture",
                """
                // Culture flows into the calendar popover (localized month + weekday names);
                // the field's segment pattern comes from DisplayFormat/Format, not Culture.
                new DatePicker
                {
                    Width = 220,
                    Culture = new CultureInfo("de-DE"),
                    SelectedDate = new DateTime(2026, 3, 28),
                }
                """,
                LabeledRow(
                    "German (open the calendar to see localized names)",
                    new DatePicker
                    {
                        Width = 220,
                        Culture = new System.Globalization.CultureInfo("de-DE"),
                        SelectedDate = new DateTime(2026, 3, 28),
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
                // Invalid is derived-only (no public HasError override — DatePicker's kept API
                // doesn't add one): a typed/held date outside [MinDate,MaxDate] shows it automatically.
                new DatePicker
                {
                    Width = 220,
                    MinDate = new DateTime(2026, 3, 1),
                    MaxDate = new DateTime(2026, 3, 31),
                    SelectedDate = new DateTime(2026, 6, 15), // outside March — marks invalid
                }
                new DatePicker
                {
                    Width = 220,
                    SelectedDate = new DateTime(2026, 3, 28),
                    Enabled = false,
                }
                """,
                LabeledRow(
                    "Error",
                    new DatePicker
                    {
                        Width = 220,
                        MinDate = new DateTime(2026, 3, 1),
                        MaxDate = new DateTime(2026, 3, 31),
                        SelectedDate = new DateTime(2026, 6, 15),
                    }
                ),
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
                new DatePicker { Width = 240 }
                """,
                RegionField("Appointment", new DatePicker { Width = 240 })
            )
        );

        stack.Add(BorderOptionsShowcase(() => new DatePicker { Width = 220, SelectedDate = new DateTime(2026, 3, 28) }));

        return stack;
    }

    private static Control BuildCalendar()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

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
                "Range selection",
                """
                new Calendar
                {
                    SelectionMode = CalendarSelectionMode.Range,
                    RangeStart = new DateTime(2026, 3, 5),
                    RangeEnd = new DateTime(2026, 3, 20),
                }
                new Calendar { SelectionMode = CalendarSelectionMode.Range }
                """,
                LabeledRow(
                    "Preset range",
                    new Calendar
                    {
                        DisplayDate = new DateTime(2026, 3, 1),
                        SelectionMode = CalendarSelectionMode.Range,
                        RangeStart = new DateTime(2026, 3, 5),
                        RangeEnd = new DateTime(2026, 3, 20),
                    }
                ),
                LabeledRow(
                    "Pick a range (click start, then end; Esc cancels a pending end)",
                    new Calendar { DisplayDate = new DateTime(2026, 3, 1), SelectionMode = CalendarSelectionMode.Range }
                )
            )
        );

        stack.Add(
            Section(
                "Browse only (None)",
                """
                new Calendar { SelectionMode = CalendarSelectionMode.None }
                """,
                LabeledRow(
                    "Display-only grid — clicks and Enter/Space are inert",
                    new Calendar { DisplayDate = new DateTime(2026, 3, 1), SelectionMode = CalendarSelectionMode.None }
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
                "Today button: navigate vs. select (opt-in)",
                """
                // DR-35 default: clicking "Today" only navigates display + grid focus — it never
                // selects, because Calendar sits inside DatePicker's popover and the DataGrid date
                // editor, both of which commit/close on selection. A bare navigation click would
                // otherwise auto-commit a grid edit. TodaySelectsDate opts a standalone calendar
                // into also selecting today (range mode: exactly as a normal cell click would).
                new Calendar { TodaySelectsDate = false } // default
                new Calendar { TodaySelectsDate = true }
                """,
                LabeledRow(
                    "Default — Today navigates only (DR-35)",
                    new Calendar { DisplayDate = new DateTime(2026, 3, 1), SelectedDate = new DateTime(2026, 3, 28) }
                ),
                LabeledRow(
                    "TodaySelectsDate = true — Today also selects",
                    new Calendar
                    {
                        DisplayDate = new DateTime(2026, 3, 1),
                        SelectedDate = new DateTime(2026, 3, 28),
                        TodaySelectsDate = true,
                    }
                )
            )
        );

        stack.Add(
            Section(
                "Culture",
                """
                // Culture localizes the month title and the weekday headers. It does not move
                // the week start — pair it with FirstDayOfWeek for the locale's convention.
                new Calendar
                {
                    Culture = new CultureInfo("fr-FR"),
                    FirstDayOfWeek = DayOfWeek.Monday,
                    DisplayDate = new DateTime(2026, 3, 1),
                }
                """,
                LabeledRow(
                    "French (fr-FR)",
                    new Calendar
                    {
                        Culture = new System.Globalization.CultureInfo("fr-FR"),
                        FirstDayOfWeek = DayOfWeek.Monday,
                        DisplayDate = new DateTime(2026, 3, 1),
                        SelectedDate = new DateTime(2026, 3, 28),
                    }
                ),
                LabeledRow(
                    "German (de-DE)",
                    new Calendar
                    {
                        Culture = new System.Globalization.CultureInfo("de-DE"),
                        FirstDayOfWeek = DayOfWeek.Monday,
                        DisplayDate = new DateTime(2026, 3, 1),
                        SelectedDate = new DateTime(2026, 3, 28),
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
            BorderOptionsShowcase(
                () => new Calendar { DisplayDate = new DateTime(2026, 3, 1), SelectedDate = new DateTime(2026, 3, 28) },
                null
            )
        );

        return stack;
    }

    private static Control LabeledRow(string label, Control control)
    {
        var row = new LPC.StackPanel { Gap = LPC.StackGap.Xs };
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
