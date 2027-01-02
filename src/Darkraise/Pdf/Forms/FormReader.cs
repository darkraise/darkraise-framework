using Darkraise.Imaging;
using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Forms;

/// <summary>Finds the fields of a document's form (ISO 32000-2, 12.7).</summary>
internal sealed class FormReader
{
    private const int MaxDepth = 32;
    private const int NodeBytes = 256;
    private const int ItemBytes = 32;

    private readonly PdfDocument _document;
    private readonly PdfWork _work;
    private readonly CancellationToken _cancellationToken;
    private readonly Dictionary<PdfDictionary, int> _pages = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<PdfDictionary> _seen = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<string, PdfField> _fields = new(StringComparer.Ordinal);
    private readonly List<PdfField> _all = [];

    private FormReader(PdfDocument document, CancellationToken cancellationToken) =>
        (_document, _work, _cancellationToken) = (document, document.File.Structure, cancellationToken);

    internal PdfFile File => _document.File;

    /// <summary>Reads the form; null when the document has none.</summary>
    internal static PdfForm? Read(PdfDocument document, CancellationToken cancellationToken)
    {
        var reader = new FormReader(document, cancellationToken);
        List<(PdfDictionary Widget, PdfObject Written)> widgets = reader.FindWidgets();
        PdfDictionary? form = document.File.Root.GetDictionary("AcroForm");
        if (form is null && widgets.Count == 0)
            return null;
        if (form?.GetArray("Fields") is { } fields)
            reader.AddKids(fields, "", 0);
        // Fields that only a page knows are fields all the same.
        foreach ((PdfDictionary widget, PdfObject written) in widgets)
        {
            if (!reader._seen.Contains(widget))
                reader.AddLost(widget, written);
        }

        return new PdfForm(reader._all.AsReadOnly(), form?["XFA"] is not (null or PdfNull));
    }

    /// <summary>The value of an entry, which a node takes from those around it when it has none.</summary>
    internal static PdfObject Find(PdfDictionary node, string key)
    {
        PdfDictionary? next = node;
        for (int i = 0; i < MaxDepth && next is not null; i++, next = next.GetDictionary("Parent"))
        {
            if (next[key] is not PdfNull and var value)
                return value;
        }

        return PdfNull.Instance;
    }

    internal string ReadText(PdfObject value) =>
        value switch
        {
            PdfString text => TextString.Read(text.Bytes, _work),
            // Long texts may be written as streams.
            PdfStream stream => TextString.Read(
                stream.DecodeKnown(_work, File.Limits.MaxStreamBytes, _cancellationToken).Span,
                _work
            ),
            PdfName name => ReadName(name),
            _ => "",
        };

    private string ReadName(PdfName name)
    {
        _work.Charge(2L * name.Value.Length);
        return name.Value;
    }

    internal IReadOnlyList<string> ReadValues(PdfObject value)
    {
        if (value is not PdfArray several)
            return value is PdfNull or PdfDictionary ? [] : [ReadText(value)];
        var all = new List<string>();
        for (int i = 0; i < several.Count; i++)
        {
            _work.Charge(NodeBytes);
            _cancellationToken.ThrowIfCancellationRequested();
            all.Add(ReadText(several[i]));
        }

        return all.AsReadOnly();
    }

    internal IReadOnlyList<PdfFieldOption> ReadOptions(PdfArray? options)
    {
        var all = new List<PdfFieldOption>();
        for (int i = 0; i < (options?.Count ?? 0); i++)
        {
            _work.Charge(NodeBytes);
            _cancellationToken.ThrowIfCancellationRequested();
            if (options![i] is PdfArray { Count: >= 2 } pair)
                all.Add(new PdfFieldOption(ReadText(pair[0]), ReadText(pair[1])));
            else if (ReadText(options[i]) is var text)
                all.Add(new PdfFieldOption(text, text));
        }

        return all.AsReadOnly();
    }

    private List<(PdfDictionary, PdfObject)> FindWidgets()
    {
        var all = new List<(PdfDictionary, PdfObject)>();
        foreach (PdfPage page in _document.Pages)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            if (page.Dictionary.GetArray("Annots") is not { } notes)
                continue;
            _work.Charge(ItemBytes * (long)notes.Count);
            for (int i = 0; i < notes.Count; i++)
            {
                if (notes.GetDictionary(i) is { } note && note.GetName("Subtype") == "Widget" && _pages.TryAdd(note, page.Index))
                    all.Add((note, notes.Items[i]));
            }
        }

        return all;
    }

    private void AddKids(PdfArray kids, string around, int depth)
    {
        _work.Charge(ItemBytes * (long)kids.Count);
        for (int i = 0; i < kids.Count; i++)
        {
            if (kids.GetDictionary(i) is { } kid)
                AddNode(new FormNode(kid, GetNumber(kids.Items[i])), around, depth);
        }
    }

    private void AddNode(FormNode node, string around, int depth)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        _work.Charge(NodeBytes);
        // One inside itself is left out.
        if (!_seen.Add(node.Dictionary))
            return;
        if (depth == MaxDepth)
            throw new MalformedFileException($"The PDF file's form fields lie more than {MaxDepth} nodes deep.");
        string name = around;
        if (node.Dictionary["T"] is PdfString own)
        {
            name = ReadText(own);
            if (around.Length > 0)
                name = $"{around}.{name}";
            _work.Charge(2L * name.Length);
        }

        PdfArray? kids = node.Dictionary.GetArray("Kids");
        _work.Charge(ItemBytes * (kids?.Count ?? 0L));
        // What has fields below it is a group, and what has none of its own name is a place of its field.
        if (kids is not null && Enumerable.Range(0, kids.Count).Any(i => kids.GetDictionary(i)?["T"] is PdfString))
        {
            AddKids(kids, name, depth + 1);
            return;
        }

        PdfField field = GetField(node, name);
        if (kids is null || node.Dictionary.GetName("Subtype") == "Widget")
            AddWidget(field, node);
        for (int i = 0; i < (kids?.Count ?? 0); i++)
        {
            if (kids!.GetDictionary(i) is { } kid && _seen.Add(kid))
                AddWidget(field, new FormNode(kid, GetNumber(kids.Items[i])));
        }
    }

    private PdfField GetField(FormNode node, string name)
    {
        var field = new PdfField(name, node.Dictionary, this);
        // Fields of one name have one value.
        if (_fields.TryGetValue(name, out PdfField? known) && known.Kind == field.Kind)
            field = known;
        else
            _all.Add(field);
        _fields.TryAdd(name, field);
        field.Nodes.Add(node);
        return field;
    }

    private void AddWidget(PdfField field, FormNode widget)
    {
        if (widget.Dictionary.GetName("Subtype") != "Widget" && widget.Dictionary.GetArray("Rect") is null)
            return;
        _work.Charge(NodeBytes);
        string? state =
            field.IsSwitch && widget.Dictionary.GetDictionary("AP")?.GetDictionary("N") is { } states
                ? states.Entries.Keys.FirstOrDefault(key => key != PdfField.Off)
                : null;
        field.Add(
            widget,
            new PdfFieldPlace(
                _pages.GetValueOrDefault(widget.Dictionary, -1),
                PdfRectangle.Read(widget.Dictionary.GetArray("Rect")) ?? default,
                state
            )
        );
    }

    private void AddLost(PdfDictionary widget, PdfObject written)
    {
        var node = new FormNode(widget, GetNumber(written));
        for (int i = 0; i < MaxDepth && node.Dictionary.GetDictionary("Parent") is { } parent; i++)
        {
            if (_seen.Contains(parent) || parent.GetName("Type") is "Page" or "Pages")
                break;
            node = new FormNode(parent, GetNumber(node.Dictionary.GetWritten("Parent")));
        }

        if (Find(node.Dictionary, "FT") is not PdfNull || node.Dictionary.GetArray("Kids") is not null)
            AddNode(node, "", 0);
    }

    private static int GetNumber(PdfObject? written) => (written as PdfReference)?.Number ?? 0;
}
