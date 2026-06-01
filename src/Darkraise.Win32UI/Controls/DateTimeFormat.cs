namespace Darkraise.Win32UI.Controls;

/// <summary>
/// Preset date/time display formats for DatePicker.
/// </summary>
public enum DateTimeFormat
{
    /// <summary>2026-03-28</summary>
    IsoDate,

    /// <summary>03/28/2026</summary>
    ShortDate,

    /// <summary>March 28, 2026</summary>
    LongDate,

    /// <summary>28 Mar 2026</summary>
    MediumDate,

    /// <summary>2026-03-28 14:30</summary>
    IsoDateTime,

    /// <summary>03/28/2026 2:30 PM</summary>
    ShortDateTime,

    /// <summary>March 28, 2026 2:30 PM</summary>
    LongDateTime,

    /// <summary>14:30</summary>
    ShortTime,

    /// <summary>2:30 PM</summary>
    Time12Hour,

    /// <summary>Custom — uses the Format string property</summary>
    Custom,
}

public static class DateTimeFormatExtensions
{
    public static string ToFormatString(this DateTimeFormat format) =>
        format switch
        {
            DateTimeFormat.IsoDate => "yyyy-MM-dd",
            DateTimeFormat.ShortDate => "MM/dd/yyyy",
            DateTimeFormat.LongDate => "MMMM dd, yyyy",
            DateTimeFormat.MediumDate => "dd MMM yyyy",
            DateTimeFormat.IsoDateTime => "yyyy-MM-dd HH:mm",
            DateTimeFormat.ShortDateTime => "MM/dd/yyyy h:mm tt",
            DateTimeFormat.LongDateTime => "MMMM dd, yyyy h:mm tt",
            DateTimeFormat.ShortTime => "HH:mm",
            DateTimeFormat.Time12Hour => "h:mm tt",
            _ => "yyyy-MM-dd",
        };
}
