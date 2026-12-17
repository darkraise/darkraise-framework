using Darkraise.Text.Fonts.Sfnt;

namespace Darkraise.Text.Fonts;

/// <summary>
/// The names a face carries. Each property is the Windows English string, else the Macintosh English one, else the last
/// in any language, and null when the font has none that can be decoded. A font without a <c>name</c> table because it
/// stands alone has the few names of its PostScript dictionary instead, which are in no language.
/// </summary>
public sealed class FontNames
{
    private readonly NameTable? _table;

    private FontNames() { }

    internal FontNames(NameTable table, LoadContext context)
    {
        _table = table;
        context.CancellationToken.ThrowIfCancellationRequested();
        string?[] names = table.FindAll([1, 2, 4, 5, 6, 16, 17], out long decoded);
        context.Charge(2 * decoded, "name table");
        Family = names[0];
        Subfamily = names[1];
        FullName = names[2];
        Version = names[3];
        PostScriptName = names[4];
        TypographicFamily = names[5];
        TypographicSubfamily = names[6];
    }

    internal FontNames(string? family, string? fullName, string? postScriptName, string? version)
    {
        Family = family;
        FullName = fullName;
        PostScriptName = postScriptName;
        Version = version;
    }

    internal static FontNames None { get; } = new();

    internal NameTable? Table => _table;

    /// <summary>The family name (name 1), which groups at most four styles.</summary>
    public string? Family { get; }

    /// <summary>The style's name within <see cref="Family"/> (name 2), such as <c>Bold</c>.</summary>
    public string? Subfamily { get; }

    /// <summary>The family name over all styles (name 16), present when it differs from <see cref="Family"/>.</summary>
    public string? TypographicFamily { get; }

    /// <summary>The style's name within <see cref="TypographicFamily"/> (name 17).</summary>
    public string? TypographicSubfamily { get; }

    /// <summary>The full name (name 4).</summary>
    public string? FullName { get; }

    /// <summary>The PostScript name (name 6).</summary>
    public string? PostScriptName { get; }

    /// <summary>The version string (name 5).</summary>
    public string? Version { get; }

    /// <summary>A name by its OpenType name id, in one language or in the order the properties use.</summary>
    /// <param name="nameId">The name id, such as 0 for the copyright notice or 13 for the licence.</param>
    /// <param name="languageId">
    /// A Windows language id, such as 0x0409 for English (United States); only a Windows string in exactly that language
    /// answers. Null picks the language as the properties do.
    /// </param>
    /// <returns>The name, or null when the font has none that can be decoded.</returns>
    public string? GetName(int nameId, int? languageId = null)
    {
        if (_table is not null)
        {
            return languageId is { } language ? _table.Find(nameId, language) : _table.Find(nameId);
        }

        return (languageId, nameId) switch
        {
            (null, 1) => Family,
            (null, 4) => FullName,
            (null, 5) => Version,
            (null, 6) => PostScriptName,
            _ => null,
        };
    }
}
