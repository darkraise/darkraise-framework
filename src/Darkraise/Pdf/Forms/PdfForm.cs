using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Pdf.Forms;

/// <summary>The form of a document. <see cref="Writing.PdfWriter"/> fills it.</summary>
public sealed class PdfForm
{
    private readonly Dictionary<string, PdfField> _names = new(StringComparer.Ordinal);

    internal PdfForm(IReadOnlyList<PdfField> fields, bool hasXfa)
    {
        (Fields, HasXfa) = (fields, hasXfa);
        foreach (PdfField field in fields)
            _names.TryAdd(field.Name, field);
    }

    /// <summary>The fields, in the order of the file.</summary>
    public IReadOnlyList<PdfField> Fields { get; }

    /// <summary>
    /// Whether the file has the form a second time, in the format XFA, which is neither read nor changed. Few programs show
    /// that one, but those that do show its values and not the ones of <see cref="Fields"/>.
    /// </summary>
    public bool HasXfa { get; }

    /// <summary>Finds a field by its full name.</summary>
    /// <param name="name">The name.</param>
    /// <param name="field">The field.</param>
    /// <returns>Whether there is one.</returns>
    public bool TryGetField(string name, [NotNullWhen(true)] out PdfField? field) => _names.TryGetValue(name, out field);
}
