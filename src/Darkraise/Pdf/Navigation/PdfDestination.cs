namespace Darkraise.Pdf;

/// <summary>A place in a document that a bookmark leads to.</summary>
/// <param name="PageIndex">The page's place in <see cref="PdfDocument.Pages"/>.</param>
/// <param name="Left">What to show at the left, in the page's points; null to leave that as it is.</param>
/// <param name="Top">What to show at the top, in the page's points; null to leave that as it is.</param>
/// <param name="Zoom">How large to show the page, 1 for its own size; null to leave that as it is, or to fit the page in.</param>
public readonly record struct PdfDestination(int PageIndex, double? Left, double? Top, double? Zoom);
