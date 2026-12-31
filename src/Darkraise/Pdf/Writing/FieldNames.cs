using System.Globalization;

namespace Darkraise.Pdf.Writing;

/// <summary>The names of a form's fields. Fields of one name are one field, which those of two files are not.</summary>
internal sealed class FieldNames
{
    private readonly HashSet<string> _taken = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _next = new(StringComparer.Ordinal);

    /// <summary>Takes a name, or one like it when it is taken.</summary>
    internal string Take(string name)
    {
        string free = name;
        while (!_taken.Add(free))
        {
            int next = _next.GetValueOrDefault(name, 2);
            _next[name] = next + 1;
            free = string.Create(CultureInfo.InvariantCulture, $"{name}-{next}");
        }

        return free;
    }
}
