using Darkraise.Text.Fonts.Cff;

namespace Darkraise.Text.Fonts.Type1;

// The glyph names of 256 character codes, null for a code without one.
internal static class Type1Encoding
{
    private const int Codes = 256;

    public static IReadOnlyList<string?> Standard { get; } =
        Array.AsReadOnly([.. Enumerable.Range(0, Codes).Select(code => Name(CffEncoding.GetStandardId(code)))]);

    // ISOLatin1Encoding of the PostScript language: the Standard Encoding up to 126, but for the minus sign, and these.
    private static IReadOnlyList<string?> IsoLatin1 { get; } =
        Array.AsReadOnly([
            .. Standard.Take('~' + 1).Select((name, code) => code == '-' ? "minus" : name),
            .. Enumerable.Repeat<string?>(null, 144 - '~' - 1),
            .. """
            dotlessi grave acute circumflex tilde macron breve dotaccent dieresis .notdef ring cedilla .notdef hungarumlaut
            ogonek caron space exclamdown cent sterling currency yen brokenbar section dieresis copyright ordfeminine
            guillemotleft logicalnot hyphen registered macron degree plusminus twosuperior threesuperior acute mu paragraph
            periodcentered cedilla onesuperior ordmasculine guillemotright onequarter onehalf threequarters questiondown
            Agrave Aacute Acircumflex Atilde Adieresis Aring AE Ccedilla Egrave Eacute Ecircumflex Edieresis Igrave Iacute
            Icircumflex Idieresis Eth Ntilde Ograve Oacute Ocircumflex Otilde Odieresis multiply Oslash Ugrave Uacute
            Ucircumflex Udieresis Yacute Thorn germandbls agrave aacute acircumflex atilde adieresis aring ae ccedilla
            egrave eacute ecircumflex edieresis igrave iacute icircumflex idieresis eth ntilde ograve oacute ocircumflex
            otilde odieresis divide oslash ugrave uacute ucircumflex udieresis yacute thorn ydieresis
            """.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(name => name == ".notdef" ? null : name),
        ]);

    // Reads the value of a font's Encoding: the name of a predefined one, an array written out, or instructions that put
    // names into an array one by one. Null for anything else.
    public static IReadOnlyList<string?>? Read(ref PostScriptScanner scanner)
    {
        scanner.Next();
        if (scanner.IsWord("StandardEncoding"u8))
        {
            return Standard;
        }

        if (scanner.IsWord("ISOLatin1Encoding"u8))
        {
            return IsoLatin1;
        }

        if (scanner.Kind == PostScriptToken.OpenArray)
        {
            return Array.AsReadOnly(ReadArray(ref scanner));
        }

        if (!scanner.TryGetNumber(out _))
        {
            scanner.SkipNested();
            return null;
        }

        var names = new string?[Codes];
        while (scanner.Next() && !scanner.IsWord("def"u8) && !scanner.IsWord("readonly"u8))
        {
            // The loop that first fills the array with .notdef is a procedure.
            scanner.SkipNested();
            if (
                scanner.IsWord("dup"u8)
                && scanner.Next()
                && scanner.TryGetNumber(out double code)
                && scanner.Next()
                && scanner.Kind == PostScriptToken.Name
                && code is >= 0 and < Codes
            )
            {
                names[(int)code] = NameOf(scanner);
            }
        }

        return Array.AsReadOnly(names);
    }

    private static string?[] ReadArray(ref PostScriptScanner scanner)
    {
        var names = new string?[Codes];
        int code = 0;
        while (scanner.Next() && scanner.Kind != PostScriptToken.CloseArray)
        {
            if (scanner.Kind == PostScriptToken.Name && code < Codes)
            {
                names[code] = NameOf(scanner);
            }

            code++;
        }

        return names;
    }

    private static string? NameOf(in PostScriptScanner scanner) =>
        scanner.Text.SequenceEqual(".notdef"u8) ? null : scanner.Decode();

    private static string? Name(int id) => id == 0 ? null : CffStandardStrings.All[id];
}
