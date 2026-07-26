namespace Darkraise.Win32UI.Draml;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public static partial class DramlRegistry
{
    private static void RegisterTierALeaves()
    {
        // -- G1: QrCode, RatingGroup, Steps, ColorPicker, Stat, CircularProgressBar --
        RegisterElement(
            "QrCode",
            () => new QrCode(),
            new Dictionary<string, DramlSetter>
            {
                ["Text"] = DramlSetter.BindableString((c, v) => ((QrCode)c).Text = v),
                ["ErrorCorrection"] = DramlSetter.Enum<QrEcc>((c, v) => ((QrCode)c).ErrorCorrection = v),
                ["Size"] = DramlSetter.Int((c, v) => ((QrCode)c).Size = v),
                ["ModuleShape"] = DramlSetter.Enum<QrModuleShape>((c, v) => ((QrCode)c).ModuleShape = v),
                ["EyeStyle"] = DramlSetter.Enum<QrEyeStyle>((c, v) => ((QrCode)c).EyeStyle = v),
                ["Palette"] = DramlSetter.Enum<QrPalette>((c, v) => ((QrCode)c).Palette = v),
            }
        );
        RegisterElement(
            "RatingGroup",
            () => new RatingGroup(),
            new Dictionary<string, DramlSetter>
            {
                ["Value"] = DramlSetter.BindableDouble(
                    (c, v) => ((RatingGroup)c).Value = v,
                    (c, push) => ((RatingGroup)c).ValueChanged += d => push(d)
                ),
                ["Max"] = DramlSetter.Int((c, v) => ((RatingGroup)c).Max = v),
                ["Icon"] = DramlSetter.Enum<IconKind>((c, v) => ((RatingGroup)c).Icon = v),
                ["IconSize"] = DramlSetter.Int((c, v) => ((RatingGroup)c).IconSize = v),
                ["AllowHalf"] = DramlSetter.Bool((c, v) => ((RatingGroup)c).AllowHalf = v),
                ["IsReadOnly"] = DramlSetter.Bool((c, v) => ((RatingGroup)c).IsReadOnly = v),
            }
        );
        RegisterElement(
            "Steps",
            () => new Steps(),
            new Dictionary<string, DramlSetter>
            {
                ["Labels"] = DramlSetter.String(
                    (c, v) => ((Steps)c).Labels = v.Split(';', StringSplitOptions.RemoveEmptyEntries)
                ),
                ["CurrentStep"] = DramlSetter.BindableInt((c, v) => ((Steps)c).CurrentStep = v),
            }
        );
        RegisterElement(
            "ColorPicker",
            () => new ColorPicker(),
            new Dictionary<string, DramlSetter>
            {
                ["Value"] = DramlSetter.BindableColor(
                    (c, v) => ((ColorPicker)c).Value = v,
                    (c, push) => ((ColorPicker)c).ValueChanged += col => push(col)
                ),
                ["Label"] = DramlSetter.String((c, v) => ((ColorPicker)c).Label = v),
                ["Embedded"] = DramlSetter.Bool((c, v) => ((ColorPicker)c).Embedded = v),
                ["ShowHexInput"] = DramlSetter.Bool((c, v) => ((ColorPicker)c).ShowHexInput = v),
                ["ShowTrigger"] = DramlSetter.Bool((c, v) => ((ColorPicker)c).ShowTrigger = v),
                ["ShowPresets"] = DramlSetter.Bool((c, v) => ((ColorPicker)c).ShowPresets = v),
                ["ShowArea"] = DramlSetter.Bool((c, v) => ((ColorPicker)c).ShowArea = v),
                ["ShowAlpha"] = DramlSetter.Bool((c, v) => ((ColorPicker)c).ShowAlpha = v),
                ["Disabled"] = DramlSetter.Bool((c, v) => ((ColorPicker)c).Disabled = v),
            }
        );
        RegisterElement(
            "Stat",
            () => new Stat(),
            new Dictionary<string, DramlSetter>
            {
                ["Label"] = DramlSetter.BindableString((c, v) => ((Stat)c).Label = v),
                ["Value"] = DramlSetter.BindableString((c, v) => ((Stat)c).Value = v),
                ["Trend"] = DramlSetter.BindableString((c, v) => ((Stat)c).Trend = v),
                ["TrendIsPositive"] = DramlSetter.Bool((c, v) => ((Stat)c).TrendIsPositive = v),
                ["Caption"] = DramlSetter.BindableString((c, v) => ((Stat)c).Caption = v),
                ["Icon"] = DramlSetter.Enum<IconKind>((c, v) => ((Stat)c).Icon = v),
            }
        );
        RegisterElement(
            "CircularProgressBar",
            () => new CircularProgressBar(),
            new Dictionary<string, DramlSetter>
            {
                ["Value"] = DramlSetter.BindableDouble((c, v) => ((CircularProgressBar)c).Value = v),
                ["Max"] = DramlSetter.Double((c, v) => ((CircularProgressBar)c).Max = v),
                ["IsIndeterminate"] = DramlSetter.Bool((c, v) => ((CircularProgressBar)c).IsIndeterminate = v),
                ["Shape"] = DramlSetter.Enum<CircularProgressBar.CircularProgressShape>(
                    (c, v) => ((CircularProgressBar)c).Shape = v
                ),
                ["Variant"] = DramlSetter.Enum<SemanticVariant>((c, v) => ((CircularProgressBar)c).Variant = v),
                ["Size"] = DramlSetter.Enum<CircularProgressBar.CircularProgressSize>(
                    (c, v) => ((CircularProgressBar)c).Size = v
                ),
                ["ShowLabel"] = DramlSetter.Bool((c, v) => ((CircularProgressBar)c).ShowLabel = v),
                ["Label"] = DramlSetter.String((c, v) => ((CircularProgressBar)c).Label = v),
            }
        );

        // -- G2: AngleSlider, Calendar, DateInput, TimePicker, DateRangePicker, CountdownTimer --
        // AngleSlider — ValueDegrees is a float with a matching ValueChanged event (two-way);
        // Step is float? (Double), Compact is a bool. No other scalar config surface.
        RegisterElement(
            "AngleSlider",
            () => new AngleSlider(),
            new Dictionary<string, DramlSetter>
            {
                ["ValueDegrees"] = DramlSetter.BindableDouble(
                    (c, v) => ((AngleSlider)c).ValueDegrees = (float)v,
                    (c, push) => ((AngleSlider)c).ValueChanged += d => push(d)
                ),
                ["Step"] = DramlSetter.Double((c, v) => ((AngleSlider)c).Step = (float)v),
                ["Compact"] = DramlSetter.Bool((c, v) => ((AngleSlider)c).Compact = v),
            }
        );

        // Calendar — SelectedDate (DateTime?, event SelectedDateChanged) two-way; the rest are enums/bools.
        RegisterElement(
            "Calendar",
            () => new Calendar(),
            new Dictionary<string, DramlSetter>
            {
                ["SelectedDate"] = DramlSetter.BindableDate(
                    (c, v) => ((Calendar)c).SelectedDate = v,
                    (c, push) => ((Calendar)c).SelectedDateChanged += d => push(d)
                ),
                ["SelectionMode"] = DramlSetter.Enum<CalendarSelectionMode>((c, v) => ((Calendar)c).SelectionMode = v),
                ["DisplayMode"] = DramlSetter.Enum<CalendarDisplayMode>((c, v) => ((Calendar)c).DisplayMode = v),
                ["FirstDayOfWeek"] = DramlSetter.Enum<System.DayOfWeek>((c, v) => ((Calendar)c).FirstDayOfWeek = v),
                ["ShowTodayButton"] = DramlSetter.Bool((c, v) => ((Calendar)c).ShowTodayButton = v),
                ["ShowOutOfMonthDays"] = DramlSetter.Bool((c, v) => ((Calendar)c).ShowOutOfMonthDays = v),
                ["TodaySelectsDate"] = DramlSetter.Bool((c, v) => ((Calendar)c).TodaySelectsDate = v),
            }
        );

        // DateInput — Value/MinDate/MaxDate are DateOnly? (no bindable-DateOnly factory, so String parse);
        // ValueChanged exists but cannot be wired without such a factory. HasError is a plain bool.
        RegisterElement(
            "DateInput",
            () => new DateInput(),
            new Dictionary<string, DramlSetter>
            {
                ["Value"] = DramlSetter.String((c, v) => ((DateInput)c).Value = ParseDateOnly(v)),
                ["MinDate"] = DramlSetter.String((c, v) => ((DateInput)c).MinDate = ParseDateOnly(v)),
                ["MaxDate"] = DramlSetter.String((c, v) => ((DateInput)c).MaxDate = ParseDateOnly(v)),
                ["HasError"] = DramlSetter.Bool((c, v) => ((DateInput)c).HasError = v),
            }
        );

        // TimePicker — Value is TimeOnly? and has NO change event, so it is one-way String(TimeOnly).
        RegisterElement(
            "TimePicker",
            () => new TimePicker(),
            new Dictionary<string, DramlSetter>
            {
                ["Value"] = DramlSetter.String((c, v) => ((TimePicker)c).Value = ParseTimeOnly(v)),
                ["MinuteStep"] = DramlSetter.Int((c, v) => ((TimePicker)c).MinuteStep = v),
                ["HasError"] = DramlSetter.Bool((c, v) => ((TimePicker)c).HasError = v),
            }
        );

        // DateRangePicker — RangeStart/RangeEnd are DateTime? (RangeChanged is two-arg, so one-way bindable);
        // MinDate/MaxDate are non-nullable DateTime (guarded BindableDate); Format/Placeholder are strings.
        RegisterElement(
            "DateRangePicker",
            () => new DateRangePicker(),
            new Dictionary<string, DramlSetter>
            {
                ["RangeStart"] = DramlSetter.BindableDate((c, v) => ((DateRangePicker)c).RangeStart = v),
                ["RangeEnd"] = DramlSetter.BindableDate((c, v) => ((DateRangePicker)c).RangeEnd = v),
                ["MinDate"] = DramlSetter.BindableDate(
                    (c, v) =>
                    {
                        if (v is { } d)
                            ((DateRangePicker)c).MinDate = d;
                    }
                ),
                ["MaxDate"] = DramlSetter.BindableDate(
                    (c, v) =>
                    {
                        if (v is { } d)
                            ((DateRangePicker)c).MaxDate = d;
                    }
                ),
                ["Format"] = DramlSetter.String((c, v) => ((DateRangePicker)c).Format = v),
                ["Placeholder"] = DramlSetter.String((c, v) => ((DateRangePicker)c).Placeholder = v),
            }
        );

        // CountdownTimer — Initial is a TimeSpan (String parse); CountingDown is a bool.
        // Remaining/IsRunning are read-only and Elapsed is event-only, so all are skipped.
        RegisterElement(
            "CountdownTimer",
            () => new CountdownTimer(),
            new Dictionary<string, DramlSetter>
            {
                ["Initial"] = DramlSetter.String((c, v) => ((CountdownTimer)c).Initial = ParseTimeSpan(v)),
                ["CountingDown"] = DramlSetter.Bool((c, v) => ((CountdownTimer)c).CountingDown = v),
            }
        );

        // -- G3: InputOTP, SignaturePad, Kbd, Highlight, Marquee, NotificationBell --
        RegisterElement(
            "InputOTP",
            () => new InputOTP(),
            new Dictionary<string, DramlSetter>
            {
                ["Length"] = DramlSetter.Int((c, v) => ((InputOTP)c).Length = v),
                ["Value"] = DramlSetter.BindableString(
                    (c, v) => ((InputOTP)c).Value = v,
                    (c, push) => ((InputOTP)c).ValueChanged += t => push(t)
                ),
                ["NumericOnly"] = DramlSetter.Bool((c, v) => ((InputOTP)c).NumericOnly = v),
                ["HasError"] = DramlSetter.BindableBool((c, v) => ((InputOTP)c).HasError = v),
                ["IsBusy"] = DramlSetter.BindableBool((c, v) => ((InputOTP)c).IsBusy = v),
                ["BusyText"] = DramlSetter.String((c, v) => ((InputOTP)c).BusyText = v),
            }
        );

        RegisterElement(
            "SignaturePad",
            () => new SignaturePad(),
            new Dictionary<string, DramlSetter>
            {
                ["StrokeColor"] = DramlSetter.Color((c, v) => ((SignaturePad)c).StrokeColor = v),
                ["PadColor"] = DramlSetter.Color((c, v) => ((SignaturePad)c).PadColor = v),
                ["StrokeWidth"] = DramlSetter.Double((c, v) => ((SignaturePad)c).StrokeWidth = (float)v),
                ["HasError"] = DramlSetter.BindableBool((c, v) => ((SignaturePad)c).HasError = v),
            }
        );

        RegisterElement(
            "Kbd",
            () => new Kbd(),
            new Dictionary<string, DramlSetter>
            {
                ["Text"] = DramlSetter.BindableString((c, v) => ((Kbd)c).Text = v),
                ["Size"] = DramlSetter.Enum<Kbd.KbdSize>((c, v) => ((Kbd)c).Size = v),
            }
        );

        RegisterElement(
            "Highlight",
            () => new Highlight(),
            new Dictionary<string, DramlSetter>
            {
                ["Text"] = DramlSetter.BindableString((c, v) => ((Highlight)c).Text = v),
                ["Query"] = DramlSetter.BindableString((c, v) => ((Highlight)c).Query = v),
            }
        );

        RegisterElement(
            "Marquee",
            () => new Marquee(),
            new Dictionary<string, DramlSetter>
            {
                ["Text"] = DramlSetter.BindableString((c, v) => ((Marquee)c).Text = v),
                ["PixelsPerSecond"] = DramlSetter.Double((c, v) => ((Marquee)c).PixelsPerSecond = (float)v),
                ["IsScrolling"] = DramlSetter.BindableBool((c, v) => ((Marquee)c).IsScrolling = v),
                ["PauseOnHover"] = DramlSetter.Bool((c, v) => ((Marquee)c).PauseOnHover = v),
            },
            // Content is a visual-node slot the ticker scrolls in place of Text (and wins over it), not a
            // child of the strip — a named slot, exactly as Animate's Child.
            children: new Dictionary<string, DramlChildHandler>
            {
                ["Content"] = new(
                    [],
                    allowsContent: true,
                    (c, ctx) =>
                    {
                        if (ctx.BuildContent() is { } content)
                            ((Marquee)c).Content = content;
                    }
                ),
            }
        );

        RegisterElement(
            "NotificationBell",
            () => new NotificationBell(),
            new Dictionary<string, DramlSetter>
            {
                ["UnreadCount"] = DramlSetter.BindableInt((c, v) => ((NotificationBell)c).UnreadCount = v),
            }
        );

        // -- G4: Pagination, Toggle, Banner, Box, Grid --
        RegisterElement(
            "Pagination",
            () => new Pagination(),
            new Dictionary<string, DramlSetter>
            {
                ["TotalPages"] = DramlSetter.BindableInt((c, v) => ((Pagination)c).TotalPages = v),
                ["CurrentPage"] = DramlSetter.BindableInt(
                    (c, v) => ((Pagination)c).CurrentPage = v,
                    (c, push) => ((Pagination)c).PageChanged += p => push(p)
                ),
                ["VisiblePageCount"] = DramlSetter.Int((c, v) => ((Pagination)c).VisiblePageCount = v),
                ["Variant"] = DramlSetter.Enum<PaginationVariant>((c, v) => ((Pagination)c).Variant = v),
                ["SizeVariant"] = DramlSetter.Enum<FontSize>((c, v) => ((Pagination)c).SizeVariant = v),
                ["ShowFirstLast"] = DramlSetter.Bool((c, v) => ((Pagination)c).ShowFirstLast = v),
            }
        );

        RegisterElement(
            "Toggle",
            () => new Toggle(),
            new Dictionary<string, DramlSetter>
            {
                ["Text"] = DramlSetter.BindableString((c, v) => ((Toggle)c).Text = v),
                ["Icon"] = DramlSetter.Enum<IconKind>((c, v) => ((Toggle)c).Icon = v),
                ["IconSize"] = DramlSetter.Double((c, v) => ((Toggle)c).IconSize = (float)v),
                ["IsOn"] = DramlSetter.BindableBool(
                    (c, v) => ((Toggle)c).IsOn = v,
                    (c, push) => ((Toggle)c).IsOnChanged += b => push(b)
                ),
            }
        );

        RegisterElement(
            "Banner",
            () => new Banner(),
            new Dictionary<string, DramlSetter>
            {
                ["Variant"] = DramlSetter.Enum<SemanticVariant>((c, v) => ((Banner)c).Variant = v),
                ["Text"] = DramlSetter.BindableString((c, v) => ((Banner)c).Text = v),
                ["Icon"] = DramlSetter.Enum<IconKind>((c, v) => ((Banner)c).Icon = v),
                ["Dismissible"] = DramlSetter.Bool((c, v) => ((Banner)c).Dismissible = v),
                ["Rounded"] = DramlSetter.Enum<Banner.BannerRounded>((c, v) => ((Banner)c).Rounded = v),
            }
        );

        RegisterElement(
            "Box",
            () => new Box(),
            new Dictionary<string, DramlSetter>
            {
                ["Spacing"] = DramlSetter.Enum<Box.BoxPadding>((c, v) => ((Box)c).Spacing = v),
                ["Variant"] = DramlSetter.Enum<Box.BoxSurfaceVariant>((c, v) => ((Box)c).Variant = v),
                ["Rounded"] = DramlSetter.Enum<Box.BoxRounded>((c, v) => ((Box)c).Rounded = v),
                ["Bordered"] = DramlSetter.Bool((c, v) => ((Box)c).Bordered = v),
                ["BorderVariant"] = DramlSetter.Enum<SemanticVariant>((c, v) => ((Box)c).BorderVariant = v),
                ["CustomBorderColor"] = DramlSetter.Color((c, v) => ((Box)c).CustomBorderColor = v),
            },
            allowsChildren: true
        );

        RegisterElement(
            "Grid",
            () => new Grid(),
            new Dictionary<string, DramlSetter>
            {
                ["Cols"] = DramlSetter.Enum<Grid.GridCols>((c, v) => ((Grid)c).Cols = v),
                ["Gap"] = DramlSetter.Enum<Grid.GridGap>((c, v) => ((Grid)c).Gap = v),
            },
            allowsChildren: true
        );
    }

    // Invariant-culture parse helpers for the date/time-shaped Tier A attributes (no Bindable* factory needed).
    private static DateOnly ParseDateOnly(string v) =>
        DateOnly.TryParse(
            v,
            System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None,
            out var d
        )
            ? d
            : throw new FormatException($"expected a date (e.g. 2026-07-03), got '{v}'");

    private static TimeOnly ParseTimeOnly(string v) =>
        TimeOnly.TryParse(
            v,
            System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None,
            out var t
        )
            ? t
            : throw new FormatException($"expected a time (e.g. 14:30), got '{v}'");

    private static TimeSpan ParseTimeSpan(string v) =>
        TimeSpan.TryParse(v, System.Globalization.CultureInfo.InvariantCulture, out var ts)
            ? ts
            : throw new FormatException($"expected a duration (e.g. 00:05:00), got '{v}'");
}
