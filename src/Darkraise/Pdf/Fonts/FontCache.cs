using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Fonts;

/// <summary>The fonts of a file, which are kept until they take too much memory.</summary>
internal sealed class FontCache(PdfFile file)
{
    /// <summary>The font of texts whose own font the page does not have.</summary>
    internal static readonly PdfDictionary Default = new(
        new Dictionary<string, PdfObject>
        {
            ["Type"] = new PdfName("Font"),
            ["Subtype"] = new PdfName("Type1"),
            ["BaseFont"] = new PdfName("Helvetica"),
            ["Encoding"] = new PdfName("WinAnsiEncoding"),
        }
    );

    private const long MaxBytes = 256L << 20;

    private readonly ConcurrentDictionary<PdfDictionary, SharedValue<PdfFont?>> _fonts = new();
    private readonly ConcurrentDictionary<PdfStream, SharedValue<FontProgram?>> _programs = new();
    private long _bytes;

    /// <summary>A font, whose reading is counted by the first page that asks for it.</summary>
    internal PdfFont? Get(PdfDictionary dictionary, PdfWork work, CancellationToken cancellationToken)
    {
        return Get(_fonts, dictionary, Create, cancellationToken);

        PdfFont? Create(PdfDictionary key)
        {
            long before = work.Done;
            try
            {
                return PdfFont.Create(key, file, work, cancellationToken);
            }
            finally
            {
                // A font that fails may have read its program, which is kept.
                Count(work.Done - before);
            }
        }
    }

    /// <summary>Counts what fonts keep, and forgets them all when that is too much.</summary>
    internal void Count(long bytes)
    {
        if (Interlocked.Add(ref _bytes, bytes) <= MaxBytes)
            return;
        Interlocked.Exchange(ref _bytes, 0);
        _fonts.Clear();
        _programs.Clear();
    }

    internal FontProgram? GetProgram(PdfStream data, Func<PdfStream, FontProgram?> load, CancellationToken cancellationToken) =>
        Get(_programs, data, load, cancellationToken);

    private static TValue? Get<
        TKey,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] TValue
    >(
        ConcurrentDictionary<TKey, SharedValue<TValue?>> values,
        TKey key,
        Func<TKey, TValue?> create,
        CancellationToken cancellationToken
    )
        where TKey : notnull
        where TValue : class => values.GetOrAdd(key, _ => new SharedValue<TValue?>()).Get(() => create(key), cancellationToken);
}
