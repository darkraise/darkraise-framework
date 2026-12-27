using Darkraise.IO;
using Darkraise.Pdf.Navigation;
using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Writing;

/// <summary>Copies pages of another file with all that they need, each object once.</summary>
internal sealed class PageCopier
{
    // About what a value takes when it is written and kept.
    private const int ValueBytes = 16;

    private readonly PdfDocument _document;
    private readonly PdfFile _source;
    private readonly PdfFileWriter _file;
    private readonly CancellationToken _cancellationToken;
    private readonly PdfWork _work;
    private readonly Dictionary<int, PdfReference> _copies = [];
    private readonly Queue<int> _waiting = [];
    private readonly HashSet<PdfDictionary> _allPages = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<PdfDictionary, PdfReference> _pages = new(ReferenceEqualityComparer.Instance);

    // The nodes of the form that lead to fields on the copied pages, with their new names.
    private readonly Dictionary<int, PdfString?> _fields = [];
    private readonly List<int> _formRoots = [];
    private readonly HashSet<int> _notes = [];
    private DestinationReader? _destinations;

    internal PageCopier(PdfDocument document, PdfFileWriter file, CancellationToken cancellationToken)
    {
        (_document, _source, _file, _cancellationToken) = (document, document.File, file, cancellationToken);
        _work = new PdfWork(checked(_source.Limits.MaxStructureBytes + (4 * _source.Source.Length)), "copied streams");
        foreach (PdfPage page in document.Pages)
            _allPages.Add(page.Dictionary);
    }

    /// <summary>The form's root fields on the copied pages.</summary>
    internal IEnumerable<PdfReference> FormFields =>
        _formRoots.Select(number => _copies.GetValueOrDefault(number)).OfType<PdfReference>();

    internal PdfDictionary? Form => _source.Root.GetDictionary("AcroForm");

    internal PdfDictionary? Layers => _source.Root.GetDictionary("OCProperties");

    /// <summary>Notes a page, so that links lead to it, and the fields on it.</summary>
    /// <param name="page">The page.</param>
    /// <param name="names">The names of the form's fields that are taken.</param>
    internal void Prepare(PageEntry page, FieldNames names)
    {
        PdfDictionary dictionary = page.Page!.Dictionary;
        if (!_pages.TryAdd(dictionary, page.Reference) || (page.Dictionary ?? dictionary).GetArray("Annots") is not { } notes)
            return;
        for (int i = 0; i < notes.Count; i++)
        {
            if (notes.GetDictionary(i)?.GetName("Subtype") == "Widget" && Values.AsReference(notes.Items[i]) is { } field)
                AddField(field, names);
        }
    }

    /// <summary>The entries of a page as the new file has them, but for its parent.</summary>
    internal PdfDictionary Translate(PageEntry entry)
    {
        PdfDictionary page = PageEntry.GetWhole(entry.Dictionary ?? entry.Page!.Dictionary, entry.Page!);
        PdfObject? notes = page.GetArray("Annots") is not { } all
            ? null
            : Values.Array(
                Enumerable
                    .Range(0, all.Count)
                    .Select(i => Translate(all.Items[i], all.GetDictionary(i), entry.Reference))
                    .OfType<PdfObject>()
            );
        // The threads of an article and the parents of the page are those of the other file.
        return TranslateEntries(page.With(("Parent", null), ("B", null), ("Annots", null))).With(("Annots", notes));
    }

    /// <summary>What a value of the other file is in the new one, whose objects are written by <see cref="WriteWaiting"/>.</summary>
    internal PdfObject Translate(PdfObject value)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        _work.Charge(
            ValueBytes
                + value switch
                {
                    PdfString text => text.Bytes.Length,
                    PdfName name => name.Value.Length,
                    _ => 0,
                }
        );
        return value switch
        {
            PdfReference reference when reference.IsOf(_source) => Copy(reference),
            PdfArray array => Values.Array(array.Items.Select(Translate)),
            PdfDictionary dictionary => TranslateEntries(dictionary),
            _ => value,
        };
    }

    /// <summary>The new object of one of the other file; null when it was not copied.</summary>
    internal PdfReference? Find(PdfObject written) =>
        written is PdfReference reference ? _copies.GetValueOrDefault(reference.Number) : null;

    /// <summary>Writes everything that what was translated so far needs.</summary>
    internal void WriteWaiting()
    {
        while (_waiting.TryDequeue(out int number))
        {
            _cancellationToken.ThrowIfCancellationRequested();
            PdfObject value = _source.Load(number);
            if (value is PdfDictionary field && _fields.TryGetValue(number, out PdfString? name))
                value = TranslateField(field, name);
            else if (value is PdfStream stream)
                value = TranslateStream(stream);
            else
                value = Translate(value);
            _file.Write(_copies[number].Number, value);
        }
    }

    private PdfObject Copy(PdfReference reference)
    {
        if (_copies.TryGetValue(reference.Number, out PdfReference? known))
            return known;
        PdfObject value = reference.Resolved;
        if (value is PdfNull)
            return value;
        if (value is PdfDictionary dictionary)
        {
            if (_pages.TryGetValue(dictionary, out PdfReference? page))
                return page;
            // What leads to other pages would bring them along.
            bool isElsewhere =
                _allPages.Contains(dictionary)
                || dictionary.GetName("Type") is "Pages" or "Catalog"
                || (dictionary.GetName("Subtype") == "Widget" && !_fields.ContainsKey(reference.Number));
            if (isElsewhere)
                return PdfNull.Instance;
        }

        return Add(reference.Number);
    }

    private PdfReference Add(int number)
    {
        PdfReference copy = _file.Reserve();
        _copies.Add(number, copy);
        _waiting.Enqueue(number);
        return copy;
    }

    private PdfDictionary TranslateEntries(PdfDictionary dictionary)
    {
        var all = new Dictionary<string, PdfObject>(dictionary.Count);
        foreach ((string key, PdfObject value) in dictionary.Entries)
        {
            _work.Charge(key.Length);
            // The tree of tags stays behind.
            if (key is not ("StructParent" or "StructParents"))
                all[key] = Translate(value);
        }

        string? place =
            dictionary.GetName("S") == "GoTo" ? "D"
            : all.ContainsKey("Dest") ? "Dest"
            : null;
        if (place is not null && FindPlace(dictionary[place]) is { } found)
            all[place] = (PdfObject?)TranslatePlace(found) ?? PdfNull.Instance;
        return new PdfDictionary(all);
    }

    private PdfStream TranslateStream(PdfStream stream)
    {
        byte[] data = stream.ReadRaw(_work);
        return new PdfStream(TranslateEntries(stream.Dictionary), ByteSource.FromMemory(data), 0, data.Length, null);
    }

    // A note belongs to one page, so each copy of a page has its own.
    private PdfObject? Translate(PdfObject written, PdfDictionary? note, PdfReference page)
    {
        if (written is PdfReference reference && !reference.IsOf(_source))
            return written;
        if (note is null || (note.GetName("Subtype") == "Link" && LeadsNowhere(note)))
            return null;
        if (written is not PdfReference { Number: var number })
            return TranslateEntries(note.With(("P", page)));
        // A field shows the same on every page that has it.
        if (_fields.ContainsKey(number))
            return _copies.GetValueOrDefault(number) ?? Add(number);
        PdfDictionary copy = TranslateEntries(note.With(("P", page)));
        if (_copies.TryGetValue(number, out PdfReference? own) && _notes.Add(number))
        {
            _file.Write(own.Number, copy);
            return own;
        }

        own = _file.Add(copy);
        if (_copies.TryAdd(number, own))
            _notes.Add(number);
        return own;
    }

    private bool LeadsNowhere(PdfDictionary link)
    {
        PdfObject place = link["Dest"];
        if (place is PdfNull && link.GetDictionary("A") is { } action && action.GetName("S") == "GoTo")
            place = action["D"];
        return place is not PdfNull && (FindPlace(place) is not { } found || TranslatePlace(found) is null);
    }

    private PdfArray? FindPlace(PdfObject written) =>
        (_destinations ??= new DestinationReader(_source, _document.Pages, _cancellationToken)).FindPlace(written);

    private PdfArray? TranslatePlace(PdfArray place)
    {
        // How the page is shown, and at most four numbers.
        const int MostNumbers = 5;
        _work.Charge(MostNumbers * ValueBytes);
        PdfDictionary? page = place[0] switch
        {
            PdfDictionary dictionary => dictionary,
            PdfNumber number when number.ToInt32() is var index && index >= 0 && index < _document.Pages.Count => _document
                .Pages[index]
                .Dictionary,
            _ => null,
        };
        return page is not null && _pages.TryGetValue(page, out PdfReference? copy)
            ? Values.Array([
                copy,
                .. place
                    .Items.Skip(1)
                    .Take(MostNumbers)
                    .Select(item => item is PdfName or PdfNumber ? Translate(item) : PdfNull.Instance),
            ])
            : null;
    }

    private void AddField(PdfReference field, FieldNames names)
    {
        const int MaxDepth = 64;
        for (int i = 0; i < MaxDepth && _fields.TryAdd(field.Number, null); i++)
        {
            if (field.Resolved is not PdfDictionary dictionary)
                return;
            if (HasParent(dictionary) && Values.AsReference(dictionary.GetWritten("Parent")) is { } parent)
            {
                field = parent;
                continue;
            }

            _formRoots.Add(field.Number);
            if (dictionary["T"] is not PdfString written)
                return;
            _work.Charge(2L * written.Bytes.Length);
            string name = TextString.Read(written.Bytes, _work),
                free = names.Take(name);
            if (free != name)
                _fields[field.Number] = Values.Text(free);
            return;
        }
    }

    // Some files name the page here.
    private bool HasParent(PdfDictionary field) => field["Parent"] is PdfDictionary parent && !_allPages.Contains(parent);

    private PdfDictionary TranslateField(PdfDictionary field, PdfString? name)
    {
        PdfDictionary copy = field;
        if (name is not null)
            copy = copy.With(("T", name));
        if (copy.GetArray("Kids") is { } kids)
            copy = copy.With(
                ("Kids", Values.Array(kids.Items.Where(kid => kid is PdfReference one && _fields.ContainsKey(one.Number))))
            );
        // What it signed is not this file.
        if (copy.GetName("FT") == "Sig")
            copy = copy.With(("V", null), ("Lock", null), ("SV", null));
        if (!HasParent(copy))
            copy = copy.With(("Parent", null));
        if (!HasParent(copy) && Form is { } form)
        {
            // What the form says for all its fields.
            foreach (string key in (ReadOnlySpan<string>)["DA", "Q"])
            {
                if (copy.GetWritten(key) is null && form.GetWritten(key) is { } value)
                    copy = copy.With((key, value));
            }
        }

        return TranslateEntries(copy);
    }
}
