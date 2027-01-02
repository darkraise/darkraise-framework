using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Forms;

/// <summary>A field of a form, with its value.</summary>
public sealed class PdfField
{
    internal const string Off = "Off";

    private const int ReadOnly = 1,
        Required = 1 << 1,
        Multiline = 1 << 12,
        Password = 1 << 13,
        Radio = 1 << 15,
        Push = 1 << 16,
        Combo = 1 << 17,
        Edit = 1 << 18,
        MultiSelect = 1 << 21,
        Comb = 1 << 24;

    private readonly int _flags;

    internal PdfField(string name, PdfDictionary node, FormReader reader)
    {
        Name = name;
        File = reader.File;
        _flags = (FormReader.Find(node, "Ff") as PdfNumber)?.ToInt32() ?? 0;
        Kind = (FormReader.Find(node, "FT") as PdfName)?.Value switch
        {
            "Tx" => PdfFieldKind.Text,
            "Btn" => Has(Push) ? PdfFieldKind.PushButton
            : Has(Radio) ? PdfFieldKind.RadioButtons
            : PdfFieldKind.CheckBox,
            "Ch" => Has(Combo) ? PdfFieldKind.DropDown : PdfFieldKind.ListBox,
            "Sig" => PdfFieldKind.Signature,
            _ => PdfFieldKind.Unknown,
        };
        Label = node["TU"] is PdfString label ? reader.ReadText(label) : null;
        MaxLength =
            Kind == PdfFieldKind.Text && FormReader.Find(node, "MaxLen") is PdfNumber most && most.ToInt32() > 0
                ? most.ToInt32()
                : null;
        if (Kind is PdfFieldKind.DropDown or PdfFieldKind.ListBox)
            Options = reader.ReadOptions(FormReader.Find(node, "Opt") as PdfArray);
        Values = Kind is PdfFieldKind.PushButton or PdfFieldKind.Signature ? [] : reader.ReadValues(FormReader.Find(node, "V"));
        // A button that is off has no value.
        if (IsSwitch && Values is [Off])
            Values = [];
    }

    /// <summary>Its full name, with those of the groups it is in before it and points between them.</summary>
    public string Name { get; }

    /// <summary>What a person is told about it; null when the file does not say.</summary>
    public string? Label { get; }

    /// <summary>What it takes.</summary>
    public PdfFieldKind Kind { get; }

    /// <summary>
    /// Its value as text: what was written, the entry that was chosen, or the state of the button that is on; empty when
    /// there is none.
    /// </summary>
    public string Value => Values.Count > 0 ? Values[0] : "";

    /// <summary>Its values, of which only a list may have several.</summary>
    public IReadOnlyList<string> Values { get; }

    /// <summary>The entries of a list.</summary>
    public IReadOnlyList<PdfFieldOption> Options { get; } = [];

    /// <summary>Whether the file asks not to change it. A host has to honour that itself.</summary>
    public bool IsReadOnly => Has(ReadOnly);

    /// <summary>Whether it has to have a value when the form is sent.</summary>
    public bool IsRequired => Has(Required);

    /// <summary>Whether its text may have several lines.</summary>
    public bool IsMultiline => Kind == PdfFieldKind.Text && Has(Multiline);

    /// <summary>Whether its text is not to be shown.</summary>
    public bool IsPassword => Kind == PdfFieldKind.Text && Has(Password);

    /// <summary>Whether a list takes other values than its entries.</summary>
    public bool IsEditable => Kind == PdfFieldKind.DropDown && Has(Edit);

    /// <summary>Whether several entries of a list may be chosen.</summary>
    public bool TakesSeveral => Kind == PdfFieldKind.ListBox && Has(MultiSelect);

    /// <summary>How many characters its text may have; null for any number.</summary>
    public int? MaxLength { get; }

    /// <summary>Where it is seen.</summary>
    public IReadOnlyList<PdfFieldPlace> Places => _places.AsReadOnly();

    /// <summary>Whether each character has a cell of its own.</summary>
    internal bool IsComb =>
        Kind == PdfFieldKind.Text && MaxLength is not null && (_flags & (Comb | Multiline | Password)) == Comb;

    internal bool IsSwitch => Kind is PdfFieldKind.CheckBox or PdfFieldKind.RadioButtons;

    internal PdfFile File { get; }

    /// <summary>The objects that have the value, which are several when a file has several fields of one name.</summary>
    internal List<FormNode> Nodes { get; } = [];

    /// <summary>What shows it on the pages, one for each of <see cref="Places"/>.</summary>
    internal List<FormNode> Widgets { get; } = [];

    private readonly List<PdfFieldPlace> _places = [];

    internal void Add(FormNode widget, PdfFieldPlace place)
    {
        Widgets.Add(widget);
        _places.Add(place);
    }

    private bool Has(int flag) => (_flags & flag) != 0;
}

/// <summary>An object of a form.</summary>
/// <param name="Dictionary">Its entries.</param>
/// <param name="Number">Its number; 0 when it is a part of another object.</param>
internal readonly record struct FormNode(PdfDictionary Dictionary, int Number);
