using System.Numerics;
using Darkraise.Pdf.Forms;
using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Signatures;

/// <summary>Finds what a document shows other than it did when it ended earlier.</summary>
internal sealed class RevisionComparer
{
    private const int PairBytes = 64;

    private readonly PdfFile _before;
    private readonly PdfDocument _document;
    private readonly PdfWork _work;
    private readonly CancellationToken _cancellationToken;
    private readonly Stack<(PdfObject Before, PdfObject After, Role Role)> _waiting = [];
    private readonly HashSet<(int Before, int After, Role Role)> _seen = [];
    private readonly HashSet<int> _pages = [];
    private readonly HashSet<int> _widgets = [];
    private PdfLaterChanges _changes;

    internal RevisionComparer(PdfFile before, PdfDocument document, CancellationToken cancellationToken) =>
        (_before, _document, _work, _cancellationToken) = (before, document, document.File.Structure, cancellationToken);

    // What a pair of objects is in the document, which says what a difference means.
    private enum Role
    {
        // What pages show, which nothing that may change is a part of.
        Drawn,
        Contents,
        Notes,
        Form,
        Signatures,
        Catalog,
        Pages,
        AcroForm,
        Widget,
        FormValue,
    }

    internal PdfLaterChanges Compare()
    {
        // Only what was a page or a field's place then, and is one now, is compared where it is.
        (HashSet<int> pages, HashSet<int> widgets) = Find(new PdfDocument(_before));
        (HashSet<int> pagesNow, HashSet<int> widgetsNow) = Find(_document);
        _pages.UnionWith(pages.Intersect(pagesNow));
        _widgets.UnionWith(widgets.Intersect(widgetsNow));
        _waiting.Push((_before.Root, _document.File.Root, Role.Catalog));
        Run();
        return _changes;
    }

    private (HashSet<int> Pages, HashSet<int> Widgets) Find(PdfDocument document)
    {
        var pages = new HashSet<int>();
        var widgets = new HashSet<int>();
        foreach (PdfPage page in document.Pages)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            pages.Add(page.Number);
            foreach (PdfObject note in page.Dictionary.GetArray("Annots")?.Items ?? [])
            {
                _work.Charge(PairBytes);
                if (note is PdfReference { Resolved: PdfDictionary place } reference && place.GetName("Subtype") == "Widget")
                    widgets.Add(reference.Number);
            }
        }

        return (pages, widgets);
    }

    /// <summary>Whether two values are the same, and refer to objects of the same numbers.</summary>
    internal static bool IsSame(PdfObject before, PdfObject after, PdfWork work)
    {
        var waiting = new Stack<(PdfObject, PdfObject)>([(before, after)]);
        while (waiting.TryPop(out (PdfObject Before, PdfObject After) pair))
        {
            work.Charge(PairBytes);
            switch (pair)
            {
                case (PdfReference one, PdfReference other):
                    if (one.Number != other.Number)
                        return false;
                    break;
                case (PdfArray one, PdfArray other):
                    if (one.Count != other.Count)
                        return false;
                    for (int i = 0; i < one.Count; i++)
                        waiting.Push((one.Items[i], other.Items[i]));
                    break;
                case (PdfDictionary one, PdfDictionary other):
                    if (one.Count != other.Count)
                        return false;
                    foreach ((string key, PdfObject value) in one.Entries)
                    {
                        if (other.GetWritten(key) is not { } match)
                            return false;
                        waiting.Push((value, match));
                    }

                    break;
                default:
                    if (!IsSamePlain(pair.Before, pair.After, work))
                        return false;
                    break;
            }
        }

        return true;
    }

    private static bool IsSamePlain(PdfObject before, PdfObject after, PdfWork work)
    {
        switch (before, after)
        {
            case (PdfNull, PdfNull):
                return true;
            case (PdfBoolean one, PdfBoolean other):
                return one.Value == other.Value;
            case (PdfNumber one, PdfNumber other):
                return one.Value.Equals(other.Value);
            case (PdfName one, PdfName other):
                return one.Value == other.Value;
            case (PdfString one, PdfString other):
                work.Charge(one.Bytes.Length);
                return one.Bytes.SequenceEqual(other.Bytes);
            default:
                return false;
        }
    }

    private void Run()
    {
        while (_waiting.TryPop(out (PdfObject Before, PdfObject After, Role Role) pair))
        {
            _cancellationToken.ThrowIfCancellationRequested();
            _work.Charge(PairBytes);
            (PdfObject before, PdfObject after, Role role) = pair;
            if (before is PdfReference one && after is PdfReference other)
            {
                // The tags of a page, and actions, lead to pages and fields, which have parts that may change.
                bool isElsewhere =
                    role == Role.Contents
                    && one.Number == other.Number
                    && (_pages.Contains(one.Number) || _widgets.Contains(one.Number));
                if (isElsewhere || !_seen.Add((one.Number, other.Number, role)))
                    continue;
            }

            Compare(before.Resolved, after.Resolved, role);
        }
    }

    private void Compare(PdfObject before, PdfObject after, Role role)
    {
        switch (before, after)
        {
            case (PdfStream one, PdfStream other):
                CompareEntries(one.Dictionary, other.Dictionary, role, isStream: true);
                if (!one.IsAt(other) && !one.ReadRaw(_work).AsSpan().SequenceEqual(other.ReadRaw(_work)))
                    Add(role);
                break;
            case (PdfDictionary one, PdfDictionary other):
                CompareEntries(one, other, role, isStream: false);
                break;
            case (PdfArray one, PdfArray other):
                if (one.Count != other.Count)
                {
                    Add(role);
                    break;
                }

                for (int i = 0; i < one.Count; i++)
                    _waiting.Push((one.Items[i], other.Items[i], role));
                break;
            default:
                if (!IsSamePlain(before, after, _work))
                    Add(role);
                break;
        }
    }

    private void CompareEntries(PdfDictionary before, PdfDictionary after, Role role, bool isStream)
    {
        bool isSignature = role == Role.Widget && FormReader.Find(after, "FT") is PdfName { Value: "Sig" },
            isSigned = isSignature && FormReader.Find(before, "V") is not PdfNull;
        foreach (string key in before.Entries.Keys.Union(after.Entries.Keys))
        {
            // Another length of the same bytes is none of the data.
            if (isStream && key == "Length")
                continue;
            PdfObject old = before.GetWritten(key) ?? PdfNull.Instance,
                changed = after.GetWritten(key) ?? PdfNull.Instance;
            switch (role, key)
            {
                // What the file says of itself is not shown, no more than the dictionary beside the catalog that says it too.
                case (Role.Catalog, "DSS" or "Extensions" or "Metadata"):
                case (Role.AcroForm, "SigFlags"):
                    break;
                case (Role.Catalog, "Pages"):
                    _waiting.Push((old, changed, Role.Pages));
                    break;
                case (Role.Catalog, "AcroForm"):
                    _waiting.Push((old.Resolved is PdfNull ? PdfDictionary.Empty : old, changed, Role.AcroForm));
                    break;
                case (Role.Catalog, "Perms") when old.Resolved is PdfNull:
                    Add(Role.Signatures);
                    break;
                case (Role.Pages, "Parent"):
                    CompareLink(old, changed, Role.Pages, Role.Contents);
                    break;
                case (Role.Pages, "Kids"):
                    _waiting.Push((old, changed, Role.Pages));
                    break;
                case (Role.Pages, "Contents" or "Resources" or "Group"):
                case (Role.Catalog, "OCProperties"):
                    _waiting.Push((old, changed, Role.Drawn));
                    break;
                case (Role.Pages, "Annots"):
                    CompareItems(old.Resolved as PdfArray, changed.Resolved as PdfArray, isForm: false);
                    break;
                case (Role.AcroForm, "Fields"):
                case (Role.Widget, "Kids"):
                    CompareItems(old.Resolved as PdfArray, changed.Resolved as PdfArray, isForm: true);
                    break;
                case (Role.AcroForm, "DR" or "NeedAppearances" or "XFA"):
                    _waiting.Push((old, changed, Role.FormValue));
                    break;
                case (Role.Widget or Role.Notes, "P"):
                    CompareLink(old, changed, Role.Contents, role);
                    break;
                case (Role.Widget, "Parent"):
                case (Role.Notes, "Parent" or "Popup" or "IRT"):
                    CompareLink(old, changed, role, role);
                    break;
                // What is signed stays, and looks as it did.
                case (Role.Widget, _) when isSigned:
                    _waiting.Push((old, changed, Role.Contents));
                    break;
                case (Role.Widget, "AP" or "AS" or "MK" or "DA" or "M" or "V" or "RV" or "I" or "F"):
                    _waiting.Push((old, changed, isSignature ? Role.Signatures : Role.FormValue));
                    break;
                default:
                    _waiting.Push(
                        (
                            old,
                            changed,
                            role is Role.Notes or Role.FormValue or Role.Signatures or Role.Drawn ? role : Role.Contents
                        )
                    );
                    break;
            }
        }
    }

    // What is linked need not be reached in another way, and leads back here where it is.
    private void CompareLink(PdfObject before, PdfObject after, Role role, Role difference)
    {
        if ((before as PdfReference)?.Number != (after as PdfReference)?.Number)
            Add(difference);
        else
            _waiting.Push((before, after, role));
    }

    // The items that are new, that are there no more, and what became of the others.
    private void CompareItems(PdfArray? before, PdfArray? after, bool isForm)
    {
        var old = new Dictionary<int, PdfObject>();
        var direct = new Queue<PdfObject>();
        foreach (PdfObject item in before?.Items ?? [])
        {
            _work.Charge(PairBytes);
            if (item is PdfReference reference)
                old[reference.Number] = item;
            else
                direct.Enqueue(item);
        }

        foreach (PdfObject item in after?.Items ?? [])
        {
            _work.Charge(PairBytes);
            bool isWidget = isForm || (item.Resolved as PdfDictionary)?.GetName("Subtype") == "Widget";
            PdfObject? match = item is PdfReference reference
                ? old.Remove(reference.Number, out PdfObject? found)
                    ? found
                    : null
                : direct.TryDequeue(out PdfObject? next)
                    ? next
                    : null;
            if (match is not null)
                _waiting.Push((match, item, isWidget ? Role.Widget : Role.Notes));
            else if (!isWidget)
                Add(Role.Notes);
            else
                Add(
                    item.Resolved is PdfDictionary own && FormReader.Find(own, "FT") is PdfName { Value: "Sig" }
                        ? Role.Signatures
                        : Role.Form
                );
        }

        foreach (PdfObject gone in old.Values.Concat(direct))
            Add(isForm || (gone.Resolved as PdfDictionary)?.GetName("Subtype") == "Widget" ? Role.Contents : Role.Notes);
    }

    private void Add(Role role) =>
        _changes |= role switch
        {
            Role.Notes => PdfLaterChanges.Notes,
            Role.Form or Role.FormValue or Role.Widget => PdfLaterChanges.Form,
            Role.Signatures => PdfLaterChanges.Signatures,
            _ => PdfLaterChanges.Contents,
        };
}
