namespace Darkraise.Pdf.Forms;

/// <summary>What a form's field takes.</summary>
public enum PdfFieldKind
{
    /// <summary>Nothing that is known.</summary>
    Unknown,

    /// <summary>Text.</summary>
    Text,

    /// <summary>A box that is ticked or not.</summary>
    CheckBox,

    /// <summary>Several buttons, of which one is on.</summary>
    RadioButtons,

    /// <summary>A button that does something, and has no value.</summary>
    PushButton,

    /// <summary>One entry of a list that opens, or, when it is editable, any text.</summary>
    DropDown,

    /// <summary>Entries of a list that is always seen.</summary>
    ListBox,

    /// <summary>A signature.</summary>
    Signature,
}
