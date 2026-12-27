using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Writing;

/// <summary>Adds what copied pages need of their file's catalog to the new one: their form fields and layers.</summary>
internal static class CatalogMerger
{
    /// <summary>The names of the fields that a form has at its root.</summary>
    internal static HashSet<string> GetFieldNames(PdfDictionary catalog, PdfWork work)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        if (catalog.GetDictionary("AcroForm")?.GetArray("Fields") is { } fields)
        {
            for (int i = 0; i < fields.Count; i++)
            {
                if (fields.GetDictionary(i)?["T"] is PdfString name)
                    names.Add(TextString.Read(name.Bytes, work));
            }
        }

        return names;
    }

    internal static PdfDictionary AddForm(PdfDictionary catalog, PageCopier copier)
    {
        PdfReference[] fields = [.. copier.FormFields];
        if (fields.Length == 0)
            return catalog;
        PdfDictionary before = catalog.GetDictionary("AcroForm") ?? PdfDictionary.Empty;
        PdfDictionary resources = before.GetDictionary("DR") ?? PdfDictionary.Empty;
        foreach ((string kind, PdfObject value) in copier.Form?.GetDictionary("DR")?.Entries ?? PdfDictionary.Empty.Entries)
        {
            if (value.Resolved is not PdfDictionary added)
                continue;
            // A name that both forms have stays the first one's.
            var all = new Dictionary<string, PdfObject>(resources.GetDictionary(kind)?.Entries ?? PdfDictionary.Empty.Entries);
            foreach ((string name, PdfObject resource) in added.Entries)
            {
                if (!all.ContainsKey(name))
                    all.Add(name, copier.Translate(resource));
            }

            resources = resources.With((kind, new PdfDictionary(all)));
        }

        bool needsLook = before.GetBoolean("NeedAppearances", false) || copier.Form?.GetBoolean("NeedAppearances", false) == true;
        return catalog.With(
            (
                "AcroForm",
                before.With(
                    ("Fields", Values.Array([.. before.GetArray("Fields")?.Items ?? [], .. fields])),
                    ("DR", resources.Count == 0 ? null : resources),
                    ("NeedAppearances", needsLook ? PdfBoolean.True : null)
                )
            )
        );
    }

    /// <summary>Adds the layers that were copied, each shown or hidden as it was.</summary>
    internal static PdfDictionary AddLayers(PdfDictionary catalog, PageCopier copier)
    {
        PdfReference[] all = Find(copier, copier.Layers, "OCGs");
        if (all.Length == 0)
            return catalog;
        PdfDictionary settings = copier.Layers!.GetDictionary("D") ?? PdfDictionary.Empty;
        PdfReference[] shown = Find(copier, settings, "ON"),
            hidden = Find(copier, settings, "OFF");
        if (settings.GetName("BaseState") == "OFF")
            hidden = [.. all.Except(shown)];
        else
            shown = [.. all.Except(hidden)];

        PdfDictionary before = catalog.GetDictionary("OCProperties") ?? PdfDictionary.Empty,
            old = before.GetDictionary("D") ?? PdfDictionary.Empty;
        PdfDictionary merged = old.With(
            ("OFF", Join(old, "OFF", hidden)),
            // Only a file that hides its layers has to say which it shows.
            ("ON", old.GetName("BaseState") == "OFF" ? Join(old, "ON", shown) : old.GetWritten("ON")),
            ("Order", Join(old, "Order", all)),
            ("AS", Join(old, "AS", ReadEvents(copier, settings)))
        );
        return catalog.With(("OCProperties", before.With(("OCGs", Join(before, "OCGs", all)), ("D", merged))));
    }

    // When layers are shown by what the file is used for, such as printing.
    private static IEnumerable<PdfObject> ReadEvents(PageCopier copier, PdfDictionary settings)
    {
        PdfArray events = settings.GetArray("AS") ?? PdfArray.Empty;
        for (int i = 0; i < events.Count; i++)
        {
            if (events.GetDictionary(i) is { } one && Find(copier, one, "OCGs") is { Length: > 0 } layers)
                yield return Values.Dictionary(
                    ("Event", one.GetWritten("Event") is { } name ? copier.Translate(name) : null),
                    ("Category", one.GetWritten("Category") is { } kinds ? copier.Translate(kinds) : null),
                    ("OCGs", Values.Array(layers))
                );
        }
    }

    private static PdfArray? Join(PdfDictionary dictionary, string key, IEnumerable<PdfObject> added)
    {
        PdfObject[] all = [.. dictionary.GetArray(key)?.Items ?? [], .. added];
        return all.Length == 0 ? null : Values.Array(all);
    }

    private static PdfReference[] Find(PageCopier copier, PdfDictionary? from, string key) =>
        [.. (from?.GetArray(key)?.Items ?? []).Select(copier.Find).OfType<PdfReference>().Distinct()];
}
