namespace Darkraise.Pdf.Forms;

/// <summary>Where a field is seen.</summary>
/// <param name="PageIndex">The page, from 0; -1 when no page has it.</param>
/// <param name="Area">The part of the page, in the page's own coordinates.</param>
/// <param name="State">What the field's value is when this button is on; null when it is no button that can be on.</param>
public readonly record struct PdfFieldPlace(int PageIndex, PdfRectangle Area, string? State);
