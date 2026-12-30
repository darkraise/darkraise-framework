namespace Darkraise.Documents.Kindle;

/// <summary>The limits of a Kindle book that is read.</summary>
/// <param name="MaxTextBytes">The size of its text, unpacked, with markup and styles.</param>
/// <param name="MaxResourceBytes">The size of one picture, font or sound.</param>
public sealed record KindleOptions(long MaxTextBytes = 64L * 1024 * 1024, long MaxResourceBytes = 256L * 1024 * 1024);

/// <summary>The formats that Kindle books have.</summary>
public enum KindleFormat
{
    /// <summary>Text of the time before Kindle, for Palm devices (<c>.pdb</c>, <c>.prc</c>).</summary>
    PalmDoc,

    /// <summary>The HTML of old Kindle books (<c>.mobi</c>, <c>.prc</c>, <c>.azw</c>).</summary>
    Mobi,

    /// <summary>Kindle Format 8: HTML 5 and CSS (<c>.azw3</c>, and as a second book in many <c>.mobi</c> files).</summary>
    Kf8,

    /// <summary>The newest format, which has no HTML: elements and styles as values of Amazon Ion (<c>.kfx</c>).</summary>
    Kfx,
}
