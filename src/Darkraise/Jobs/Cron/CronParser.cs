namespace Darkraise.Jobs.Cron;

/// <summary>
/// Internal parser for individual cron fields.
/// </summary>
internal static class CronParser
{
    /// <summary>
    /// Splits a cron expression into its 5 component fields.
    /// </summary>
    /// <param name="expression">The cron expression string.</param>
    /// <returns>An array of 5 field strings.</returns>
    /// <exception cref="FormatException">Thrown if the expression does not have exactly 5 fields.</exception>
    public static string[] SplitExpression(string expression)
    {
        var parts = expression.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 5)
            throw new FormatException($"Cron expression must have exactly 5 fields, got {parts.Length}: '{expression}'");
        return parts;
    }

    /// <summary>
    /// Parses a single cron field into a set of allowed integer values.
    /// </summary>
    /// <param name="field">The field string (e.g., "1,3,5", "1-5", "*/2", "*").</param>
    /// <param name="min">The minimum allowed value for this field.</param>
    /// <param name="max">The maximum allowed value for this field.</param>
    /// <returns>A sorted set of allowed values.</returns>
    /// <exception cref="FormatException">Thrown if the field cannot be parsed.</exception>
    public static HashSet<int> ParseField(string field, int min, int max)
    {
        var values = new HashSet<int>();

        foreach (var part in field.Split(','))
        {
            ParsePart(part.Trim(), min, max, values);
        }

        return values;
    }

    private static void ParsePart(string part, int min, int max, HashSet<int> values)
    {
        // Handle step: */2, 1-5/2, etc.
        var stepParts = part.Split('/');
        if (stepParts.Length > 2)
            throw new FormatException($"Invalid cron field: '{part}'");

        var step = 1;
        if (stepParts.Length == 2)
        {
            if (!int.TryParse(stepParts[1], out step) || step <= 0)
                throw new FormatException($"Invalid step value in cron field: '{part}'");
        }

        var rangePart = stepParts[0];

        if (rangePart == "*")
        {
            for (var i = min; i <= max; i += step)
                values.Add(i);
            return;
        }

        // Handle range: 1-5
        var rangeBounds = rangePart.Split('-');
        if (rangeBounds.Length == 2)
        {
            if (!int.TryParse(rangeBounds[0], out var rangeMin) || !int.TryParse(rangeBounds[1], out var rangeMax))
                throw new FormatException($"Invalid range in cron field: '{part}'");

            if (rangeMin < min || rangeMax > max || rangeMin > rangeMax)
                throw new FormatException($"Range {rangeMin}-{rangeMax} out of bounds [{min}-{max}] in cron field: '{part}'");

            for (var i = rangeMin; i <= rangeMax; i += step)
                values.Add(i);
            return;
        }

        if (rangeBounds.Length == 1)
        {
            if (stepParts.Length == 2)
            {
                // e.g., "5/10" means starting at 5, every 10
                if (!int.TryParse(rangePart, out var start))
                    throw new FormatException($"Invalid value in cron field: '{part}'");

                if (start < min || start > max)
                    throw new FormatException($"Value {start} out of bounds [{min}-{max}] in cron field: '{part}'");

                for (var i = start; i <= max; i += step)
                    values.Add(i);
                return;
            }

            // Single value
            if (!int.TryParse(rangePart, out var value))
                throw new FormatException($"Invalid value in cron field: '{part}'");

            if (value < min || value > max)
                throw new FormatException($"Value {value} out of bounds [{min}-{max}] in cron field: '{part}'");

            values.Add(value);
            return;
        }

        throw new FormatException($"Invalid cron field: '{part}'");
    }
}
