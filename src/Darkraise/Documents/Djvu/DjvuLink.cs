using Darkraise.Imaging.Primitives;

namespace Darkraise.Documents.Djvu;

/// <summary>A link of a page.</summary>
/// <param name="Target">Where it leads, as the file has it: an address, or <c>#</c> and a page.</param>
/// <param name="PageIndex">The page it leads to; null when it leads elsewhere or nowhere.</param>
/// <param name="Description">What the file says about it.</param>
/// <param name="Bounds">Its place in pixels of the page as it is shown, from the upper left corner.</param>
/// <param name="Points">The corners of a link that is not a rectangle; empty otherwise.</param>
public sealed record DjvuLink(string Target, int? PageIndex, string Description, RectI Bounds, IReadOnlyList<PointI> Points);

/// <summary>An entry of the contents of a document.</summary>
/// <param name="Title">What it says.</param>
/// <param name="Target">Where it leads, as the file has it: an address, or <c>#</c> and a page.</param>
/// <param name="PageIndex">The page it leads to; null when it leads elsewhere or nowhere.</param>
/// <param name="Children">The entries under it.</param>
public sealed record DjvuOutlineItem(string Title, string Target, int? PageIndex, IReadOnlyList<DjvuOutlineItem> Children);
