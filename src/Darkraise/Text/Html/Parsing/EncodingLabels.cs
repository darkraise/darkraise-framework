using System.Text;

namespace Darkraise.Text.Html.Parsing;

/// <summary>
/// The encodings of the web by their labels (https://encoding.spec.whatwg.org/#names-and-labels), which are not .NET's: a page
/// that says <c>iso-8859-1</c> or <c>gb2312</c> is read as <c>windows-1252</c> or <c>gb18030</c>. Nothing is registered for
/// the process. What cannot be read becomes U+FFFD, and so do the characters that .NET has no table for: those of Hong Kong
/// in Big5, of JIS X 0212 in EUC-JP and some of the rows that NEC and IBM added in Japan.
/// </summary>
internal static class EncodingLabels
{
    // Longer than every label.
    private const int MaxLabel = 24;

    private const string Latin6 =
        "\u00A0\u0104\u0112\u0122\u012A\u0128\u0136\u00A7\u013B\u0110\u0160\u0166\u017D\u00AD\u016A\u014A"
        + "\u00B0\u0105\u0113\u0123\u012B\u0129\u0137\u00B7\u013C\u0111\u0161\u0167\u017E\u2015\u016B\u014B"
        + "\u0100\u00C1\u00C2\u00C3\u00C4\u00C5\u00C6\u012E\u010C\u00C9\u0118\u00CB\u0116\u00CD\u00CE\u00CF"
        + "\u00D0\u0145\u014C\u00D3\u00D4\u00D5\u00D6\u0168\u00D8\u0172\u00DA\u00DB\u00DC\u00DD\u00DE\u00DF"
        + "\u0101\u00E1\u00E2\u00E3\u00E4\u00E5\u00E6\u012F\u010D\u00E9\u0119\u00EB\u0117\u00ED\u00EE\u00EF"
        + "\u00F0\u0146\u014D\u00F3\u00F4\u00F5\u00F6\u0169\u00F8\u0173\u00FA\u00FB\u00FC\u00FD\u00FE\u0138";

    private const string Latin8 =
        "\u00A0\u1E02\u1E03\u00A3\u010A\u010B\u1E0A\u00A7\u1E80\u00A9\u1E82\u1E0B\u1EF2\u00AD\u00AE\u0178"
        + "\u1E1E\u1E1F\u0120\u0121\u1E40\u1E41\u00B6\u1E56\u1E81\u1E57\u1E83\u1E60\u1EF3\u1E84\u1E85\u1E61"
        + "\u00C0\u00C1\u00C2\u00C3\u00C4\u00C5\u00C6\u00C7\u00C8\u00C9\u00CA\u00CB\u00CC\u00CD\u00CE\u00CF"
        + "\u0174\u00D1\u00D2\u00D3\u00D4\u00D5\u00D6\u1E6A\u00D8\u00D9\u00DA\u00DB\u00DC\u00DD\u0176\u00DF"
        + "\u00E0\u00E1\u00E2\u00E3\u00E4\u00E5\u00E6\u00E7\u00E8\u00E9\u00EA\u00EB\u00EC\u00ED\u00EE\u00EF"
        + "\u0175\u00F1\u00F2\u00F3\u00F4\u00F5\u00F6\u1E6B\u00F8\u00F9\u00FA\u00FB\u00FC\u00FD\u0177\u00FF";

    private const string Latin10 =
        "\u00A0\u0104\u0105\u0141\u20AC\u201E\u0160\u00A7\u0161\u00A9\u0218\u00AB\u0179\u00AD\u017A\u017B"
        + "\u00B0\u00B1\u010C\u0142\u017D\u201D\u00B6\u00B7\u017E\u010D\u0219\u00BB\u0152\u0153\u0178\u017C"
        + "\u00C0\u00C1\u00C2\u0102\u00C4\u0106\u00C6\u00C7\u00C8\u00C9\u00CA\u00CB\u00CC\u00CD\u00CE\u00CF"
        + "\u0110\u0143\u00D2\u00D3\u00D4\u0150\u00D6\u015A\u0170\u00D9\u00DA\u00DB\u00DC\u0118\u021A\u00DF"
        + "\u00E0\u00E1\u00E2\u0103\u00E4\u0107\u00E6\u00E7\u00E8\u00E9\u00EA\u00EB\u00EC\u00ED\u00EE\u00EF"
        + "\u0111\u0144\u00F2\u00F3\u00F4\u0151\u00F6\u015B\u0171\u00F9\u00FA\u00FB\u00FC\u0119\u021B\u00FF";

    /// <summary>Gets the encoding of a label, as an HTTP header has it.</summary>
    /// <param name="label">The label, in any case and with white space around it.</param>
    /// <returns>The encoding; null for a label the web does not know.</returns>
    public static Encoding? Find(ReadOnlySpan<char> label)
    {
        label = label.Trim("\t\n\f\r ");
        if (label.Length > MaxLabel)
            return null;
        Span<char> lower = stackalloc char[MaxLabel];
        return lower[..label.ToLowerInvariant(lower)] switch
        {
            "unicode-1-1-utf-8" or "unicode11utf8" or "unicode20utf8" or "utf-8" or "utf8" or "x-unicode20utf8" => Encoding.UTF8,
            "866" or "cp866" or "csibm866" or "ibm866" => SingleByte(866),
            "csisolatin2" or "iso-8859-2" or "iso-ir-101" or "iso8859-2" or "iso88592" => SingleByte(28592),
            "iso_8859-2" or "iso_8859-2:1987" or "l2" or "latin2" => SingleByte(28592),
            "csisolatin3" or "iso-8859-3" or "iso-ir-109" or "iso8859-3" or "iso88593" => SingleByte(28593),
            "iso_8859-3" or "iso_8859-3:1988" or "l3" or "latin3" => SingleByte(28593),
            "csisolatin4" or "iso-8859-4" or "iso-ir-110" or "iso8859-4" or "iso88594" => SingleByte(28594),
            "iso_8859-4" or "iso_8859-4:1988" or "l4" or "latin4" => SingleByte(28594),
            "csisolatincyrillic" or "cyrillic" or "iso-8859-5" or "iso-ir-144" => SingleByte(28595),
            "iso8859-5" or "iso88595" or "iso_8859-5" or "iso_8859-5:1988" => SingleByte(28595),
            "arabic" or "asmo-708" or "csiso88596e" or "csiso88596i" or "csisolatinarabic" => SingleByte(28596),
            "ecma-114" or "iso-8859-6" or "iso-8859-6-e" or "iso-8859-6-i" or "iso-ir-127" => SingleByte(28596),
            "iso8859-6" or "iso88596" or "iso_8859-6" or "iso_8859-6:1987" => SingleByte(28596),
            "csisolatingreek" or "ecma-118" or "elot_928" or "greek" or "greek8" or "iso-8859-7" => SingleByte(28597),
            "iso-ir-126" or "iso8859-7" or "iso88597" or "iso_8859-7" or "iso_8859-7:1987" => SingleByte(28597),
            "sun_eu_greek" => SingleByte(28597),
            "csiso88598e" or "csisolatinhebrew" or "hebrew" or "iso-8859-8" or "iso-8859-8-e" => SingleByte(28598),
            "iso-ir-138" or "iso8859-8" or "iso88598" or "iso_8859-8" or "iso_8859-8:1988" => SingleByte(28598),
            "visual" => SingleByte(28598),
            "csiso88598i" or "iso-8859-8-i" or "logical" => SingleByte(38598),
            "csisolatin6" or "iso-8859-10" or "iso-ir-157" or "iso8859-10" or "iso885910" => Latin("iso-8859-10", 28600, Latin6),
            "l6" or "latin6" => Latin("iso-8859-10", 28600, Latin6),
            "iso-8859-13" or "iso8859-13" or "iso885913" => SingleByte(28603),
            "iso-8859-14" or "iso8859-14" or "iso885914" => Latin("iso-8859-14", 28604, Latin8),
            "csisolatin9" or "iso-8859-15" or "iso8859-15" or "iso885915" or "iso_8859-15" or "l9" => SingleByte(28605),
            "iso-8859-16" => Latin("iso-8859-16", 28606, Latin10),
            "cskoi8r" or "koi" or "koi8" or "koi8-r" or "koi8_r" => SingleByte(20866),
            "koi8-ru" or "koi8-u" => SingleByte(21866),
            "csmacintosh" or "mac" or "macintosh" or "x-mac-roman" => SingleByte(10000),
            "dos-874" or "iso-8859-11" or "iso8859-11" or "iso885911" or "tis-620" or "windows-874" => SingleByte(874),
            "cp1250" or "windows-1250" or "x-cp1250" => SingleByte(1250),
            "cp1251" or "windows-1251" or "x-cp1251" => SingleByte(1251),
            "ansi_x3.4-1968" or "ascii" or "cp1252" or "cp819" or "csisolatin1" or "ibm819" => SingleByte(1252),
            "iso-8859-1" or "iso-ir-100" or "iso8859-1" or "iso88591" or "iso_8859-1" => SingleByte(1252),
            "iso_8859-1:1987" or "l1" or "latin1" or "us-ascii" or "windows-1252" or "x-cp1252" => SingleByte(1252),
            "cp1253" or "windows-1253" or "x-cp1253" => SingleByte(1253),
            "cp1254" or "csisolatin5" or "iso-8859-9" or "iso-ir-148" or "iso8859-9" or "iso88599" => SingleByte(1254),
            "iso_8859-9" or "iso_8859-9:1989" or "l5" or "latin5" or "windows-1254" or "x-cp1254" => SingleByte(1254),
            "cp1255" or "windows-1255" or "x-cp1255" => SingleByte(1255),
            "cp1256" or "windows-1256" or "x-cp1256" => SingleByte(1256),
            "cp1257" or "windows-1257" or "x-cp1257" => SingleByte(1257),
            "cp1258" or "windows-1258" or "x-cp1258" => SingleByte(1258),
            "x-mac-cyrillic" or "x-mac-ukrainian" => SingleByte(10017),
            "chinese" or "csgb2312" or "csiso58gb231280" or "gb2312" or "gb_2312" => Asian(54936),
            "gb_2312-80" or "gbk" or "iso-ir-58" or "x-gbk" or "gb18030" => Asian(54936),
            "big5" or "big5-hkscs" or "cn-big5" or "csbig5" or "x-x-big5" => Asian(950),
            "cseucpkdfmtjapanese" or "euc-jp" or "x-euc-jp" => Asian(51932),
            "csiso2022jp" or "iso-2022-jp" => Asian(50220),
            "csshiftjis" or "ms932" or "ms_kanji" or "shift-jis" => Asian(932),
            "shift_jis" or "sjis" or "windows-31j" or "x-sjis" => Asian(932),
            "cseuckr" or "csksc56011987" or "euc-kr" or "iso-ir-149" or "korean" => Asian(949),
            "ks_c_5601-1987" or "ks_c_5601-1989" or "ksc5601" or "ksc_5601" or "windows-949" => Asian(949),
            "unicodefffe" or "utf-16be" => Encoding.BigEndianUnicode,
            "csunicode" or "iso-10646-ucs-2" or "ucs-2" or "unicode" or "unicodefeff" => Encoding.Unicode,
            "utf-16" or "utf-16le" => Encoding.Unicode,
            "csiso2022kr" or "hz-gb-2312" or "iso-2022-cn" or "iso-2022-cn-ext" => ReplacementEncoding.Instance,
            "iso-2022-kr" or "replacement" => ReplacementEncoding.Instance,
            "x-user-defined" => new SingleByteEncoding("x-user-defined", 50000, From('\uF780', 128)),
            _ => null,
        };
    }

    /// <summary>
    /// Gets the encoding of a label that stands in the markup itself (https://html.spec.whatwg.org/#prescan-a-byte-stream-to-determine-its-encoding),
    /// which was read as ASCII and so is not in UTF-16.
    /// </summary>
    /// <param name="label">The label.</param>
    /// <returns>The encoding; null for a label the web does not know.</returns>
    public static Encoding? FindInMarkup(ReadOnlySpan<char> label) =>
        Find(label) switch
        {
            UnicodeEncoding => Encoding.UTF8,
            SingleByteEncoding { WebName: "x-user-defined" } => SingleByte(1252),
            var found => found,
        };

    // Where .NET has another character than the standard, by the byte.
    private static ReadOnlySpan<char> CorrectionsOf(int codePage) =>
        codePage switch
        {
            10000 => "\u00BD\u03A9",
            10017 => "\u00FF\u20AC",
            28597 => "\u00A1\u2018\u00A2\u2019\u00A4\u20AC\u00A5\u20AF\u00AA\u037A",
            28598 or 38598 => "\u00AF\u00AF\u00FD\u200E\u00FE\u200F",
            _ => "",
        };

    private static SingleByteEncoding SingleByte(int codePage)
    {
        Encoding encoding = CodePagesEncodingProvider.Instance.GetEncoding(codePage)!;
        Span<byte> bytes = stackalloc byte[128];
        for (int i = 0; i < bytes.Length; i++)
            bytes[i] = (byte)(128 + i);
        Span<char> upper = stackalloc char[128];
        encoding.GetChars(bytes, upper);
        // .NET has a private character for each byte that means nothing; U+F8FF is the Macintosh's apple.
        foreach (ref char c in upper)
            if (c is >= '\uE000' and < '\uF8FF')
                c = '\uFFFD';
        ReadOnlySpan<char> corrections = CorrectionsOf(codePage);
        for (int i = 0; i < corrections.Length; i += 2)
            upper[corrections[i] - 128] = corrections[i + 1];
        return new SingleByteEncoding(encoding.WebName, codePage, upper.ToString());
    }

    private static AsianEncoding Asian(int codePage) =>
        new(
            CodePagesEncodingProvider.Instance.GetEncoding(
                codePage,
                EncoderFallback.ReplacementFallback,
                codePage == 54936 ? new GbkFallback() : new DecoderReplacementFallback("\uFFFD")
            )!,
            // Those of GB 18030 are its own, and those of Shift_JIS below U+F000 the user's. EUC-KR has none, and in Big5 they
            // stand for Hong Kong's.
            firstUnknown: codePage switch
            {
                54936 => '\uFFFD',
                949 or 950 => '\uE000',
                _ => '\uF8F0',
            }
        );

    private static SingleByteEncoding Latin(string name, int codePage, string upper) =>
        new(name, codePage, From('\u0080', 32) + upper);

    private static string From(char first, int count) =>
        string.Create(
            count,
            first,
            static (text, first) =>
            {
                for (int i = 0; i < text.Length; i++)
                    text[i] = (char)(first + i);
            }
        );

    // ASCII and 128 characters more.
    private sealed class SingleByteEncoding(string name, int codePage, string upper) : Encoding(codePage)
    {
        public override string WebName => name;

        public override bool IsSingleByte => true;

        public override int GetByteCount(char[] chars, int index, int count) => count;

        public override int GetBytes(char[] chars, int charIndex, int charCount, byte[] bytes, int byteIndex)
        {
            for (int i = 0; i < charCount; i++)
            {
                char c = chars[charIndex + i];
                int place = c is < '\u0080' or '\uFFFD' ? -1 : upper.IndexOf(c);
                bytes[byteIndex + i] = (byte)(
                    place >= 0 ? place + 128
                    : c < 128 ? c
                    : '?'
                );
            }
            return charCount;
        }

        public override int GetCharCount(byte[] bytes, int index, int count) => count;

        public override int GetChars(byte[] bytes, int byteIndex, int byteCount, char[] chars, int charIndex)
        {
            for (int i = 0; i < byteCount; i++)
            {
                byte b = bytes[byteIndex + i];
                chars[charIndex + i] = b < 128 ? (char)b : upper[b - 128];
            }
            return byteCount;
        }

        public override int GetMaxByteCount(int charCount) => charCount;

        public override int GetMaxCharCount(int byteCount) => byteCount;
    }

    // .NET's, but for the private characters it has for what it does not know, from the first of them up to U+F8FF.
    private sealed class AsianEncoding(Encoding encoding, char firstUnknown) : Encoding(encoding.CodePage)
    {
        public override string WebName => encoding.WebName;

        public override int GetByteCount(char[] chars, int index, int count) => encoding.GetByteCount(chars, index, count);

        public override int GetBytes(char[] chars, int charIndex, int charCount, byte[] bytes, int byteIndex) =>
            encoding.GetBytes(chars, charIndex, charCount, bytes, byteIndex);

        public override int GetCharCount(byte[] bytes, int index, int count) => encoding.GetCharCount(bytes, index, count);

        public override int GetChars(byte[] bytes, int byteIndex, int byteCount, char[] chars, int charIndex)
        {
            int count = encoding.GetChars(bytes, byteIndex, byteCount, chars, charIndex);
            Correct(chars.AsSpan(charIndex, count));
            return count;
        }

        // A character may be cut between two reads, which the methods above cannot see.
        public override Decoder GetDecoder() => new PieceDecoder(this, encoding.GetDecoder());

        // Gives whether there was one of the private characters.
        private bool Correct(Span<char> chars)
        {
            bool hasUnknown = false;
            for (int i = 0; i < chars.Length; i++)
                if (chars[i] >= firstUnknown && chars[i] <= '\uF8FF')
                    (chars[i], hasUnknown) = ('\uFFFD', true);
            return hasUnknown;
        }

        private sealed class PieceDecoder(AsianEncoding own, Decoder decoder) : Decoder
        {
            public override int GetCharCount(byte[] bytes, int index, int count) => GetCharCount(bytes, index, count, false);

            public override int GetCharCount(byte[] bytes, int index, int count, bool flush) =>
                GetCharCount(bytes.AsSpan(index, count), flush);

            // The one of the base class loses a flush.
            public override int GetCharCount(ReadOnlySpan<byte> bytes, bool flush) => Ready().GetCharCount(bytes, flush);

            public override int GetChars(byte[] bytes, int byteIndex, int byteCount, char[] chars, int charIndex) =>
                GetChars(bytes, byteIndex, byteCount, chars, charIndex, false);

            public override int GetChars(byte[] bytes, int byteIndex, int byteCount, char[] chars, int charIndex, bool flush) =>
                GetChars(bytes.AsSpan(byteIndex, byteCount), chars.AsSpan(charIndex), flush);

            public override int GetChars(ReadOnlySpan<byte> bytes, Span<char> chars, bool flush)
            {
                int count = Ready().GetChars(bytes, chars, flush);
                if (own.Correct(chars[..count]) && Fallback is DecoderExceptionFallback)
                    throw new DecoderFallbackException();
                return count;
            }

            public override void Reset() => decoder.Reset();

            private Decoder Ready()
            {
                if (Fallback is { } wanted && !ReferenceEquals(decoder.Fallback, wanted))
                    decoder.Fallback = wanted;
                return decoder;
            }
        }

        public override Encoder GetEncoder() => encoding.GetEncoder();

        public override int GetMaxByteCount(int charCount) => encoding.GetMaxByteCount(charCount);

        public override int GetMaxCharCount(int byteCount) => encoding.GetMaxCharCount(byteCount);
    }

    // The euro sign of GBK is a byte that .NET knows nothing of.
    private sealed class GbkFallback : DecoderFallback
    {
        public override int MaxCharCount => 1;

        public override DecoderFallbackBuffer CreateFallbackBuffer() => new Character();

        private sealed class Character : DecoderFallbackBuffer
        {
            private char _character;
            private bool _isLeft;
            private bool _isRead;

            public override int Remaining => _isLeft ? 1 : 0;

            public override bool Fallback(byte[] bytesUnknown, int index)
            {
                _character = bytesUnknown is [0x80] ? '\u20AC' : '\uFFFD';
                (_isLeft, _isRead) = (true, false);
                return true;
            }

            public override char GetNextChar()
            {
                (_isRead, _isLeft) = (_isLeft, false);
                return _isRead ? _character : '\0';
            }

            public override bool MovePrevious()
            {
                bool isBack = _isRead;
                (_isLeft, _isRead) = (_isLeft || isBack, false);
                return isBack;
            }

            public override void Reset() => (_isLeft, _isRead) = (false, false);
        }
    }

    // For encodings that hide markup from a filter: the whole text becomes one U+FFFD. What is written is UTF-8.
    private sealed class ReplacementEncoding : Encoding
    {
        public static ReplacementEncoding Instance { get; } = new();

        public override string WebName => "replacement";

        public override int GetByteCount(char[] chars, int index, int count) => UTF8.GetByteCount(chars, index, count);

        public override int GetBytes(char[] chars, int charIndex, int charCount, byte[] bytes, int byteIndex) =>
            UTF8.GetBytes(chars, charIndex, charCount, bytes, byteIndex);

        public override int GetCharCount(byte[] bytes, int index, int count) => Math.Min(count, 1);

        public override int GetChars(byte[] bytes, int byteIndex, int byteCount, char[] chars, int charIndex)
        {
            if (byteCount > 0)
                chars[charIndex] = '\uFFFD';
            return Math.Min(byteCount, 1);
        }

        public override int GetMaxByteCount(int charCount) => UTF8.GetMaxByteCount(charCount);

        public override int GetMaxCharCount(int byteCount) => Math.Min(byteCount, 1);
    }
}
