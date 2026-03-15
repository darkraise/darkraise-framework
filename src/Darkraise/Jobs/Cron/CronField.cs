namespace Darkraise.Jobs.Cron;

/// <summary>
/// Represents a single field in a cron expression.
/// </summary>
public sealed class CronField
{
    /// <summary>
    /// Gets the raw field value string.
    /// </summary>
    public string RawValue { get; }

    /// <summary>
    /// Gets whether this field is a wildcard (*).
    /// </summary>
    public bool IsWildcard { get; }

    /// <summary>
    /// Gets the set of allowed values for this field.
    /// </summary>
    public IReadOnlySet<int> AllowedValues { get; }

    private CronField(string rawValue, HashSet<int> allowedValues)
    {
        RawValue = rawValue;
        IsWildcard = rawValue.Trim() == "*";
        AllowedValues = allowedValues;
    }

    /// <summary>
    /// Checks whether the given value matches this field.
    /// </summary>
    /// <param name="value">The value to check.</param>
    /// <returns>True if the value is allowed.</returns>
    public bool Matches(int value) => AllowedValues.Contains(value);

    /// <summary>
    /// Parses a cron field string.
    /// </summary>
    /// <param name="field">The field string.</param>
    /// <param name="min">The minimum allowed value.</param>
    /// <param name="max">The maximum allowed value.</param>
    /// <returns>A parsed cron field.</returns>
    public static CronField Parse(string field, int min, int max)
    {
        var values = CronParser.ParseField(field, min, max);
        return new CronField(field, values);
    }
}
