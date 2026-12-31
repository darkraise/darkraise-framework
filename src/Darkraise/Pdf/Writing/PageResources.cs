using System.Globalization;
using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Writing;

/// <summary>The names by which a page, or a part of one, calls the objects it uses.</summary>
/// <param name="prefix">What names begin with that no other names of the page begin with.</param>
internal sealed class PageResources(string prefix)
{
    private readonly SortedDictionary<string, SortedDictionary<int, PdfObject>> _kinds = new(StringComparer.Ordinal);

    internal string Add(string kind, PdfReference reference)
    {
        if (!_kinds.TryGetValue(kind, out SortedDictionary<int, PdfObject>? all))
            _kinds.Add(kind, all = []);
        all[reference.Number] = reference;
        return prefix + reference.Number;
    }

    /// <summary>The resources, with those a page already had.</summary>
    internal PdfDictionary ToDictionary(PdfDictionary before)
    {
        var result = new Dictionary<string, PdfObject>(before.Entries);
        foreach ((string kind, SortedDictionary<int, PdfObject> all) in _kinds)
        {
            var entries = new Dictionary<string, PdfObject>(before.GetDictionary(kind)?.Entries ?? PdfDictionary.Empty.Entries);
            foreach ((int number, PdfObject reference) in all)
                entries[prefix + number] = reference;
            result[kind] = new PdfDictionary(entries);
        }

        return new PdfDictionary(result);
    }

    /// <summary>A beginning that none of a page's names has.</summary>
    internal static string FindPrefix(PdfDictionary resources)
    {
        const char First = 'D',
            Last = 'x';
        bool isFree = true;
        var taken = new HashSet<int>();
        foreach (string kind in resources.Entries.Keys)
        {
            foreach (string name in resources.GetDictionary(kind)?.Entries.Keys ?? Enumerable.Empty<string>())
            {
                if (!name.StartsWith(First))
                    continue;
                isFree = false;
                int end = name.IndexOf(Last);
                if (
                    end > 0
                    && int.TryParse(name.AsSpan(1, end - 1), NumberStyles.None, CultureInfo.InvariantCulture, out int one)
                )
                    taken.Add(one);
            }
        }

        if (isFree)
            return First.ToString();
        int number = 0;
        while (taken.Contains(number))
            number++;
        return string.Create(CultureInfo.InvariantCulture, $"{First}{number}{Last}");
    }
}
