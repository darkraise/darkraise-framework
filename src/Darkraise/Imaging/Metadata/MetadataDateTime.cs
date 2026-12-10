namespace Darkraise.Imaging.Metadata;

/// <summary>A date and time read from metadata, with the UTC offset when the file records one.</summary>
/// <param name="Value">
/// The local date and time as written, sub-seconds included; parts a value leaves out (an XMP date without a time,
/// an IPTC date without 2:60) are midnight or the first of the month.
/// </param>
/// <param name="Offset">The offset from UTC, or null when the file records none.</param>
public readonly record struct MetadataDateTime(DateTime Value, TimeSpan? Offset);
