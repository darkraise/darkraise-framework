namespace Darkraise.Pdf.Forms;

/// <summary>An entry of a list.</summary>
/// <param name="Value">What the field has as its value when the entry is chosen.</param>
/// <param name="Label">What is shown.</param>
public readonly record struct PdfFieldOption(string Value, string Label);
