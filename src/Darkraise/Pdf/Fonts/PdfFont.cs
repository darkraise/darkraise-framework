// Origin: https://pdfium.googlesource.com/pdfium/ (core/fpdfapi/font/cpdf_font.cpp)
// Version: PDFium 5f9b5daac01fad24c0d6604d120922ce10a7b910, ported to C#.
// Licence: BSD-3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Fonts;

/// <summary>What a font's descriptor says of it.</summary>
[Flags]
internal enum FontFlags
{
    None = 0,
    FixedPitch = 1 << 0,
    Serif = 1 << 1,
    Symbolic = 1 << 2,
    Nonsymbolic = 1 << 5,
    Italic = 1 << 6,
    AllCapitals = 1 << 16,
    ForceBold = 1 << 18,

    /// <summary>Not from a file: the descriptor says enough of the font's look to find one like it.</summary>
    HasOwnStyle = 1 << 19,
}

/// <summary>A font of a PDF file: what the codes of a text are, how far they go and what they say.</summary>
/// <remarks>Lengths are thousandths of the font's size.</remarks>
internal abstract class PdfFont
{
    // How the names of five Chinese fonts begin in GBK, which some files name without saying more.
    private static readonly string[] ChineseNames =
    [
        "\u00CB\u00CE\u00CC\u00E5",
        "\u00BF\u00AC\u00CC\u00E5",
        "\u00BA\u00DA\u00CC\u00E5",
        "\u00B7\u00C2\u00CB\u00CE",
        "\u00D0\u00C2\u00CB\u00CE",
    ];

    private readonly PdfFile _file;
    private readonly ToUnicodeMap? _texts;

    protected PdfFont(PdfDictionary dictionary, PdfFile file, PdfWork work, CancellationToken cancellationToken)
    {
        Dictionary = dictionary;
        _file = file;
        Name = ReadName(dictionary);
        if (dictionary["ToUnicode"] is PdfStream stream)
            _texts = ToUnicodeMap.Read(Decode(stream, work, cancellationToken), file, work);
    }

    internal PdfDictionary Dictionary { get; }

    /// <summary>The PostScript name the file gives.</summary>
    internal string Name { get; set; }

    internal FontFlags Flags { get; set; }

    internal int Weight { get; private set; }

    internal int Ascent { get; private set; }

    internal int Descent { get; private set; }

    /// <summary>A box that all glyphs are in.</summary>
    internal GlyphBox Box { get; set; }

    /// <summary>The font to draw with; null for a font whose glyphs are drawn by the file.</summary>
    internal FontProgram? Program { get; set; }

    /// <summary>Whether the file has the font.</summary>
    internal bool IsEmbedded { get; private set; }

    /// <summary>Whether its glyphs are another font's and are to be made as wide as this one's were.</summary>
    internal virtual bool HasOtherWidths => false;

    /// <summary>Whether texts run downwards.</summary>
    internal virtual bool IsVertical => false;

    protected PdfFile File => _file;

    protected int StemWidth { get; private set; }

    protected int ItalicAngle { get; private set; }

    protected bool HasTexts => Dictionary["ToUnicode"] is not PdfNull;

    /// <summary>Reads a font; null when it is of no use.</summary>
    internal static PdfFont? Create(PdfDictionary dictionary, PdfFile file, PdfWork work, CancellationToken cancellationToken)
    {
        // Its tables.
        const int FontBytes = 16 * 1024;
        work.Charge(FontBytes);
        switch (dictionary.GetName("Subtype"))
        {
            case "TrueType" when IsChineseName(ReadName(dictionary)) && !HasTrueTypeFile(dictionary):
                return CompositeFont.CreateChinese(dictionary, file, work, cancellationToken);
            case "TrueType":
                return new TrueTypeFont(dictionary, file, work, cancellationToken);
            case "Type3":
                return new DrawnFont(dictionary, file, work, cancellationToken);
            case "Type0":
                return CompositeFont.CreateNamed(dictionary, file, work, cancellationToken);
            default:
                return new Type1Font(dictionary, file, work, cancellationToken);
        }

        static bool IsChineseName(string name) =>
            Array.Exists(ChineseNames, start => name.StartsWith(start, StringComparison.Ordinal));

        static bool HasTrueTypeFile(PdfDictionary dictionary) =>
            dictionary.GetDictionary("FontDescriptor") is { } descriptor && descriptor["FontFile2"] is not PdfNull;
    }

    /// <summary>The next code of a text.</summary>
    internal virtual uint ReadCode(ReadOnlySpan<byte> text, ref int at) => text[at++];

    /// <summary>How many bytes a code has.</summary>
    internal virtual int GetLength(uint code) => 1;

    /// <summary>The text of a code; empty when nothing says it.</summary>
    internal virtual string GetText(uint code) => _texts?.Find(code) ?? "";

    /// <summary>The code of a blank; null when the font has none, 0 when that is not known.</summary>
    internal virtual uint? FindSpace() => _texts?.Space ?? 0;

    /// <summary>How far a code moves the next one.</summary>
    internal abstract int GetWidth(uint code);

    internal abstract GlyphBox GetBox(uint code);

    /// <summary>The glyph of a code by the numbers of <see cref="FontProgram.GetGlyph"/>, or -1.</summary>
    internal abstract int GetGlyph(uint code);

    protected static string ReadName(PdfDictionary dictionary) =>
        dictionary["BaseFont"] switch
        {
            PdfName name => name.Value,
            PdfString text => System.Text.Encoding.Latin1.GetString(text.Bytes),
            _ => "",
        };

    protected ReadOnlyMemory<byte> Decode(PdfStream stream, PdfWork work, CancellationToken cancellationToken) =>
        stream.DecodeKnown(work, _file.Limits.MaxStreamBytes, cancellationToken);

    protected void ReadDescriptor(PdfDictionary descriptor, PdfWork work, CancellationToken cancellationToken)
    {
        Flags = (FontFlags)descriptor.GetInt32("Flags", (int)FontFlags.Nonsymbolic) & ~FontFlags.HasOwnStyle;
        if (descriptor.GetInt32("ItalicAngle") is var angle and < 0)
        {
            Flags |= FontFlags.Italic;
            ItalicAngle = angle;
        }

        StemWidth = descriptor.GetInt32("StemV");
        Weight = Math.Max(descriptor.GetInt32("FontWeight"), 0);
        Ascent = descriptor.GetInt32("Ascent");
        Descent = descriptor.GetInt32("Descent");
        if (Has("ItalicAngle") && Has("Ascent") && Has("CapHeight") && Has("Descent") && (Has("StemV") || Weight > 0))
            Flags |= FontFlags.HasOwnStyle;
        if (Descent > 10)
            Descent = -Descent;
        if (descriptor.GetArray("FontBBox") is { } box)
            Box = new GlyphBox(Get(box, 0), Get(box, 1), Get(box, 2), Get(box, 3));

        PdfStream? data =
            descriptor["FontFile"] as PdfStream ?? descriptor["FontFile2"] as PdfStream ?? descriptor["FontFile3"] as PdfStream;
        if (data is not null)
        {
            Program = File.Fonts.GetProgram(
                data,
                stream => FontProgram.Load(Decode(stream, work, cancellationToken), work, cancellationToken),
                cancellationToken
            );
            IsEmbedded = Program is not null;
        }

        bool Has(string key) => descriptor[key] is not PdfNull;
    }

    protected static int Get(PdfArray array, int index) => (array[index] as PdfNumber)?.ToInt32() ?? 0;

    // What the descriptor leaves out is the font's own.
    protected void CompleteMetrics()
    {
        if (Box == default)
        {
            if (Program is { } program)
            {
                Box = program.Box;
                Ascent = program.Ascent;
                Descent = program.Descent;
            }
            else
            {
                Box = GetCommonBox();
            }
        }

        if (Ascent != 0 || Descent != 0)
            return;
        GlyphBox high = GetBox('A'),
            low = GetBox('g');
        Ascent = high.Top == high.Bottom ? Box.Top : high.Top;
        Descent = low.Top == low.Bottom ? Box.Bottom : low.Bottom;
    }

    private GlyphBox GetCommonBox()
    {
        GlyphBox? all = null;
        for (uint code = 0; code < 256; code++)
        {
            GlyphBox box = GetBox(code);
            if (box.Left == box.Right)
                continue;
            all = all is { } known
                ? new GlyphBox(
                    Math.Min(known.Left, box.Left),
                    Math.Min(known.Bottom, box.Bottom),
                    Math.Max(known.Right, box.Right),
                    Math.Max(known.Top, box.Top)
                )
                : box;
        }

        return all ?? default;
    }
}
