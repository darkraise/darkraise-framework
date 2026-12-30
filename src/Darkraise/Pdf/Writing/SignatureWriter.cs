using Darkraise.Imaging.Primitives;
using Darkraise.Pdf.Forms;
using Darkraise.Pdf.Objects;
using Darkraise.Pdf.Signatures;

namespace Darkraise.Pdf.Writing;

/// <summary>Puts a signature into the form of a file, with its field.</summary>
internal sealed class SignatureWriter
{
    private const int UsualBytes = 1 << 14;

    private readonly PdfWriter _writer;
    private readonly PdfSigning _signing;
    private readonly PdfReference _signature;
    private readonly PdfField? _field;
    private PdfReference? _newField;

    internal SignatureWriter(PdfWriter writer, PdfSigning signing, PdfDocument? source)
    {
        if (signing.Signer is null && signing.TimeAuthority is null)
            throw new ArgumentException("There is neither a signer nor a time authority to sign with.");
        if (signing.Signer is null && signing.Certification is not null)
            throw new ArgumentException("A time stamp says nothing about later changes.");
        (_writer, _signing) = (writer, signing);
        _signature = writer.File.Reserve();
        if (source is null)
            return;
        if (signing.Certification is not null && source.GetSignatures(writer.CancellationToken).Count > 0)
            throw new InvalidOperationException("Only the first signature of a document says what may be changed.");
        if (signing.FieldName is { } name && source.GetForm(writer.CancellationToken)?.TryGetField(name, out _field) == true)
        {
            if (_field.Kind != PdfFieldKind.Signature || FormReader.Find(_field.Nodes[0].Dictionary, "V") is not PdfNull)
                throw new InvalidOperationException($"The field '{name}' takes no signature, or has one.");
            writer.RequireOwn(_field);
        }
    }

    /// <summary>Whether the field is none that the file has.</summary>
    internal bool IsNew => _field is null;

    /// <summary>Gives an empty field of the file its signature.</summary>
    internal void Fill(FormFiller filler)
    {
        if (_field is null)
            return;
        PdfReference? look = null;
        if (_field.Widgets is [var widget, ..])
        {
            PdfRectangle area = PdfRectangle.Read(widget.Dictionary.GetArray("Rect")) ?? default;
            look = Draw(area.Width, area.Height, FieldLook.GetRotation(widget.Dictionary));
        }

        filler.SetSignature(_field, _signature, look);
    }

    /// <summary>Adds a new field to its page.</summary>
    internal void AddField(IReadOnlyList<PageEntry> pages, FieldNames names)
    {
        if (_field is not null)
            return;
        if (_signing.PageIndex < 0 || _signing.PageIndex >= pages.Count)
            throw new InvalidOperationException($"The signature lies on page {_signing.PageIndex}, and there are {pages.Count}.");
        string wanted = _signing.FieldName ?? "Signature",
            name = names.Take(wanted);
        if (_signing.FieldName is not null && name != wanted)
            throw new InvalidOperationException($"There is a field '{wanted}' already.");
        PageEntry page = pages[_signing.PageIndex];
        PdfDictionary dictionary = page.Dictionary ?? page.Page!.Dictionary;
        _newField = _writer.File.Reserve();
        double[] rectangle = [0, 0, 0, 0];
        PdfReference? look = null;
        if (_signing.Area is { } area)
        {
            PointD one = page.ToPage.Transform(new PointD(area.X, area.Y)),
                other = page.ToPage.Transform(new PointD(area.X + area.Width, area.Y + area.Height));
            rectangle = [Math.Min(one.X, other.X), Math.Min(one.Y, other.Y), Math.Max(one.X, other.X), Math.Max(one.Y, other.Y)];
            look = Draw(area.Width, area.Height, page.Rotation);
        }

        _writer.File.Write(
            _newField.Number,
            Values.Dictionary(
                ("Type", Values.Name("Annot")),
                ("Subtype", Values.Name("Widget")),
                ("FT", Values.Name("Sig")),
                ("T", Values.Text(name)),
                ("V", _signature),
                ("Rect", Values.Numbers(rectangle.Select(value => Math.Round(value, 3)))),
                ("P", page.Reference),
                // Printed, and not to be moved.
                ("F", Values.Integer(132)),
                ("AP", look is null ? null : Values.Dictionary(("N", look)))
            )
        );
        // The notes of a page of another file are copied with it, and this one is none of them.
        page.Added.Add(_newField);
        if (page.Copier is null)
        {
            page.Dictionary = dictionary.With(
                ("Annots", Values.Array([.. dictionary.GetArray("Annots")?.Items ?? [], .. page.Added]))
            );
            page.Added.Clear();
        }
    }

    internal PdfDictionary ChangeCatalog(PdfDictionary catalog)
    {
        const int HasSignatures = 3;
        PdfDictionary form = catalog.GetDictionary("AcroForm") ?? PdfDictionary.Empty;
        PdfObject[] fields = [.. form.GetArray("Fields")?.Items ?? []];
        catalog = catalog.With(
            (
                "AcroForm",
                form.With(
                    ("Fields", Values.Array(_newField is null ? fields : [.. fields, _newField])),
                    ("SigFlags", Values.Integer(HasSignatures))
                )
            )
        );
        return _signing.Certification is null
            ? catalog
            : catalog.With(("Perms", (catalog.GetDictionary("Perms") ?? PdfDictionary.Empty).With(("DocMDP", _signature))));
    }

    /// <summary>Writes the signature, which has to be the last object.</summary>
    internal void Write()
    {
        bool isTimestamp = _signing.Signer is null;
        PdfDictionary? limits = _signing.Certification is { } most
            ? Values.Dictionary(
                ("Type", Values.Name("SigRef")),
                ("TransformMethod", Values.Name("DocMDP")),
                (
                    "TransformParams",
                    Values.Dictionary(
                        ("Type", Values.Name("TransformParams")),
                        ("P", Values.Integer((int)most)),
                        ("V", Values.Name("1.2"))
                    )
                )
            )
            : null;
        PdfDictionary dictionary = Values.Dictionary(
            ("Type", Values.Name(isTimestamp ? "DocTimeStamp" : "Sig")),
            ("Filter", Values.Name("Adobe.PPKLite")),
            ("SubFilter", Values.Name(isTimestamp ? "ETSI.RFC3161" : "ETSI.CAdES.detached")),
            ("Name", GetText(_signing.Name)),
            ("Reason", GetText(_signing.Reason)),
            ("Location", GetText(_signing.Location)),
            ("ContactInfo", GetText(_signing.ContactInfo)),
            ("M", _signing.Time is { } time ? Values.Date(time) : null),
            ("Reference", limits is null ? null : Values.Array(limits))
        );
        int bytes = _signing.ReservedBytes ?? (_signing.TimeAuthority is null ? UsualBytes : 2 * UsualBytes);
        _writer.File.WriteSignature(_signature.Number, dictionary, bytes);
    }

    private static PdfString? GetText(string? text) => text is null ? null : Values.Text(text);

    // The coordinates are those of the page as it is shown, which may be turned.
    private PdfReference? Draw(double width, double height, int rotation)
    {
        if (_signing.Draw is null || !(width > 0) || !(height > 0))
            return null;
        if (rotation % 180 != 0 && _field is not null)
            (width, height) = (height, width);
        var page = new PdfPageWriter(_writer, new PageEntry(_signature, new PdfRectangle(0, 0, width, height), 0), width, height);
        _signing.Draw(page);
        (PdfDictionary form, ReadOnlyMemory<byte> content) = page.FinishForm();
        return _writer.File.AddStream(form.With(("Matrix", FieldLook.GetMatrix(rotation, width, height))), content);
    }
}
