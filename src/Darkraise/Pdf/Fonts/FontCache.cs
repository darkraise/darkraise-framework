using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Fonts;

/// <summary>The fonts of a file, each read at its first use and kept for as long as the file is open.</summary>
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

    private readonly ConcurrentDictionary<PdfDictionary, Lazy<PdfFont?>> _fonts = new();
    private readonly ConcurrentDictionary<PdfStream, Lazy<FontProgram?>> _programs = new();

    internal PdfFont? Get(PdfDictionary dictionary, CancellationToken cancellationToken) =>
        Get(_fonts, dictionary, key => PdfFont.Create(key, file, cancellationToken));

    internal FontProgram? GetProgram(PdfStream data, Func<PdfStream, FontProgram?> load) => Get(_programs, data, load);

    // A failure, such as the end of a token, is not kept.
    private static TValue Get<
        TKey,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] TValue
    >(ConcurrentDictionary<TKey, Lazy<TValue>> values, TKey key, Func<TKey, TValue> create)
        where TKey : notnull
    {
        Lazy<TValue> value = values.GetOrAdd(key, _ => new Lazy<TValue>(() => create(key)));
        try
        {
            return value.Value;
        }
        catch
        {
            values.TryRemove(new KeyValuePair<TKey, Lazy<TValue>>(key, value));
            throw;
        }
    }
}
