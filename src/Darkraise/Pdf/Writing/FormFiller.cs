using System.Numerics;
using Darkraise.Pdf.Content;
using Darkraise.Pdf.Forms;
using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Writing;

/// <summary>Gives the fields of a form their values, and makes them a part of their pages.</summary>
internal sealed class FormFiller(PdfWriter writer)
{
    private readonly Dictionary<PdfField, IReadOnlyList<string>> _values = [];
    private readonly Dictionary<PdfDictionary, PdfDictionary> _changed = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<int, PdfDictionary> _drawn = [];
    private (PdfField Field, PdfReference Value, PdfReference? Look)? _signature;
    private readonly Dictionary<PdfDocument, Dictionary<PdfDictionary, PdfField>> _fields = [];

    /// <summary>Gives an empty field a signature.</summary>
    internal void SetSignature(PdfField field, PdfReference signature, PdfReference? look) =>
        _signature = (field, signature, look);

    internal void Set(PdfField field, IReadOnlyList<string> values) => _values[field] = values;

    /// <summary>Writes the fields that got values. It is called once.</summary>
    internal void Write()
    {
        var numbers = new Dictionary<int, PdfDictionary>();
        foreach ((PdfField field, IReadOnlyList<string> values) in _values)
        {
            writer.CancellationToken.ThrowIfCancellationRequested();
            PdfObject? value =
                values.Count == 0
                    ? field.IsSwitch
                        ? Values.Name(PdfField.Off)
                        : null
                    : field.IsSwitch
                        ? Values.Name(values[0])
                        : values.Count == 1
                            ? Values.Text(values[0])
                            : Values.Array(values.Select(Values.Text));
            var nodes = new HashSet<int>(field.Nodes.Select(node => node.Number));
            var wanted = new HashSet<string>(values, StringComparer.Ordinal);
            int[] chosen = [.. Enumerable.Range(0, field.Options.Count).Where(i => wanted.Contains(field.Options[i].Value))];
            foreach (FormNode node in field.Nodes)
                Change(
                    node,
                    ("V", value),
                    ("RV", null),
                    (
                        "I",
                        field.Kind == PdfFieldKind.ListBox && chosen.Length > 0
                            ? Values.Numbers(chosen.Select(i => (double)i))
                            : null
                    )
                );
            foreach (FormNode widget in field.Widgets)
            {
                // A place that has a value of its own would keep it.
                if (!nodes.Contains(widget.Number))
                    Change(widget, ("V", null));
                if (field.IsSwitch)
                    Switch(field, widget, values);
                else
                    Change(widget, ("AP", Values.Dictionary(("N", Draw(field, widget.Dictionary, values, null)))));
            }
        }

        if (_signature is { } signed)
        {
            Change(signed.Field.Nodes[0], ("V", signed.Value));
            if (signed.Look is not null)
                Change(signed.Field.Widgets[0], ("AP", Values.Dictionary(("N", signed.Look))));
        }

        foreach ((int number, PdfDictionary dictionary) in numbers)
            writer.File.Write(number, dictionary);

        void Change(FormNode node, params ReadOnlySpan<(string, PdfObject?)> entries)
        {
            PdfDictionary changed = _changed.GetValueOrDefault(node.Dictionary, node.Dictionary).With(entries);
            _changed[node.Dictionary] = changed;
            numbers[node.Number] = changed;
        }

        void Switch(PdfField field, FormNode widget, IReadOnlyList<string> values)
        {
            PdfDictionary? states = widget.Dictionary.GetDictionary("AP")?.GetDictionary("N");
            string? on = states?.Entries.Keys.FirstOrDefault(key => key != PdfField.Off);
            bool isOn = values.Count > 0 && (on is null || values[0] == on);
            // One without a look is drawn in both states.
            if (on is null)
            {
                on = values.Count > 0 ? values[0] : PdfWriter.On;
                Change(
                    widget,
                    (
                        "AP",
                        Values.Dictionary(
                            (
                                "N",
                                Values.Dictionary(
                                    (on, Add(FieldLook.DrawSwitch(writer, field, widget.Dictionary, true))),
                                    (PdfField.Off, Add(FieldLook.DrawSwitch(writer, field, widget.Dictionary, false)))
                                )
                            )
                        )
                    )
                );
            }

            Change(widget, ("AS", Values.Name(isOn ? on : PdfField.Off)));
        }
    }

    /// <summary>A page whose fields are a part of its content; null when it has none.</summary>
    internal PdfDictionary? Flatten(PageEntry entry)
    {
        const long ItemBytes = 64;
        const int Hidden = 2,
            NotOnScreen = 32;
        PdfDictionary page = entry.Dictionary ?? entry.Page!.Dictionary;
        if (page.GetArray("Annots") is not { } notes)
            return null;
        var kept = new List<PdfObject>();
        var drawn = new SyntaxWriter();
        PdfDictionary resources = page.GetDictionary("Resources") ?? entry.Page!.Resources;
        var forms = new Dictionary<string, PdfObject>((resources.GetDictionary("XObject") ?? PdfDictionary.Empty).Entries);
        PdfWork work = entry.Page!.File.Structure;
        work.Charge(ItemBytes * forms.Count);
        string prefix = PageResources.FindPrefix(resources);
        int count = 0;
        for (int i = 0; i < notes.Count; i++)
        {
            writer.CancellationToken.ThrowIfCancellationRequested();
            work.Charge(ItemBytes);
            if (notes.GetDictionary(i) is not { } note || note.GetName("Subtype") != "Widget")
            {
                kept.Add(notes.Items[i]);
                continue;
            }

            if ((note.GetInt32("F") & (Hidden | NotOnScreen)) != 0 || note.GetArray("Rect") is not { } rectangle)
                continue;
            if (FindLook(note, entry) is not { } look)
                continue;
            ContentBox place = ContentReader.ReadBox(rectangle),
                box = look.Dictionary.GetArray("BBox") is { } around ? ContentReader.ReadBox(around) : default;
            box = box.Transform(PdfMatrix.Read(look.Dictionary.GetArray("Matrix")) ?? Matrix3x2.Identity);
            double across = box.Width == 0 ? 1 : (double)place.Width / box.Width,
                down = box.Height == 0 ? 1 : (double)place.Height / box.Height;
            string name = FormattableString.Invariant($"{prefix}F{count++}");
            forms[name] = look.Reference;
            drawn.Raw("q ").Number(across, "0.########").Raw("0 0 ").Number(down, "0.########");
            drawn.Number(place.Left - (box.Left * across)).Number(place.Bottom - (box.Bottom * down)).Raw("cm ");
            drawn.Name(name).Operator("Do Q");
        }

        if (kept.Count == notes.Count)
            return null;
        page = page.With(("Annots", kept.Count == 0 ? null : Values.Array(kept)));
        return count == 0
            ? page
            : page.With(
                ("Contents", PageEntry.AddContent(writer.File, page, drawn.Written, isBeneath: false)),
                ("Resources", resources.With(("XObject", new PdfDictionary(forms))))
            );
    }

    private (PdfObject Reference, PdfDictionary Dictionary)? FindLook(PdfDictionary note, PageEntry entry)
    {
        PdfDictionary current = _changed.GetValueOrDefault(note, note);
        PdfDictionary? looks = current.GetDictionary("AP");
        PdfObject? written = looks?.GetWritten("N");
        if (written?.Resolved is PdfDictionary states)
        {
            string? state = current.GetName("AS") ?? (FormReader.Find(current, "V") as PdfName)?.Value;
            written = state is null ? null : states.GetWritten(state);
        }

        if (written?.Resolved is PdfStream look)
        {
            if (look.Dictionary.GetName("Subtype") == "Form")
                return (written, look.Dictionary);
            // As the look of a field it is drawn whatever it says it is, but as a part of a page it is not.
            ReadOnlyMemory<byte> content = look.DecodeKnown(
                entry.Page!.File.Structure,
                entry.Page.File.Limits.MaxStreamBytes,
                writer.CancellationToken
            );
            PdfDictionary form = look.Dictionary.With(
                ("Type", Values.Name("XObject")),
                ("Subtype", Values.Name("Form")),
                ("Filter", null),
                ("DecodeParms", null),
                ("Length", null)
            );
            return (Add((form, content), entry.Copier), form);
        }

        // One that was written just now is not read again.
        if (
            written is PdfReference own
            && _drawn.TryGetValue(own.Number, out PdfDictionary? known)
            && !own.IsOf(entry.Page!.File)
        )
            return (written, known);
        // Many files leave it to the program that shows them.
        if (
            Find(entry.Page!.Document, note) is not { IsSwitch: false } field
            || field.Kind is PdfFieldKind.Signature or PdfFieldKind.Unknown
        )
            return null;
        PdfReference drawn = Draw(field, note, field.Values, entry.Copier);
        return (drawn, _drawn[drawn.Number]);
    }

    private PdfField? Find(PdfDocument document, PdfDictionary widget)
    {
        if (!_fields.TryGetValue(document, out Dictionary<PdfDictionary, PdfField>? fields))
        {
            fields = new Dictionary<PdfDictionary, PdfField>(ReferenceEqualityComparer.Instance);
            foreach (PdfField field in document.GetForm(writer.CancellationToken)?.Fields ?? [])
            {
                foreach (FormNode one in field.Widgets)
                    fields.TryAdd(one.Dictionary, field);
            }

            _fields.Add(document, fields);
        }

        return fields.GetValueOrDefault(widget);
    }

    private PdfReference Draw(PdfField field, PdfDictionary widget, IReadOnlyList<string> values, PageCopier? copier) =>
        Add(FieldLook.Draw(writer, field, widget, values), copier);

    private PdfReference Add((PdfDictionary Dictionary, ReadOnlyMemory<byte> Content) look, PageCopier? copier = null)
    {
        PdfDictionary dictionary = copier is null ? look.Dictionary : (PdfDictionary)copier.Translate(look.Dictionary);
        PdfReference reference = writer.File.AddStream(dictionary, look.Content);
        _drawn.Add(reference.Number, dictionary);
        return reference;
    }
}
