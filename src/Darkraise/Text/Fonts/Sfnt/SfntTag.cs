namespace Darkraise.Text.Fonts.Sfnt;

// Four-byte table tags and signatures as big-endian numbers, whose order is the tags' byte order.
internal static class SfntTag
{
    public const uint TrueType = 0x00010000;
    public const uint AppleTrueType = 0x74727565; // true
    public const uint OpenTypeCff = 0x4F54544F; // OTTO
    public const uint Collection = 0x74746366; // ttcf

    public const uint Avar = 0x61766172; // avar
    public const uint Cbdt = 0x43424454; // CBDT
    public const uint Cblc = 0x43424C43; // CBLC
    public const uint Cff = 0x43464620; // "CFF "
    public const uint Cff2 = 0x43464632; // CFF2
    public const uint Cmap = 0x636D6170; // cmap
    public const uint Colr = 0x434F4C52; // COLR
    public const uint Cpal = 0x4350414C; // CPAL
    public const uint ControlValues = 0x63767420; // "cvt "
    public const uint Cvar = 0x63766172; // cvar
    public const uint Ebdt = 0x45424454; // EBDT
    public const uint Eblc = 0x45424C43; // EBLC
    public const uint FontProgram = 0x6670676D; // fpgm
    public const uint Fvar = 0x66766172; // fvar
    public const uint Gasp = 0x67617370; // gasp
    public const uint Glyf = 0x676C7966; // glyf
    public const uint Gvar = 0x67766172; // gvar
    public const uint Head = 0x68656164; // head
    public const uint Hhea = 0x68686561; // hhea
    public const uint Hmtx = 0x686D7478; // hmtx
    public const uint Hvar = 0x48564152; // HVAR
    public const uint Loca = 0x6C6F6361; // loca
    public const uint Maxp = 0x6D617870; // maxp
    public const uint Mvar = 0x4D564152; // MVAR
    public const uint Name = 0x6E616D65; // name
    public const uint Os2 = 0x4F532F32; // OS/2
    public const uint Post = 0x706F7374; // post
    public const uint ControlValueProgram = 0x70726570; // prep
    public const uint Sbix = 0x73626978; // sbix
    public const uint Vhea = 0x76686561; // vhea
    public const uint Vmtx = 0x766D7478; // vmtx
    public const uint Vorg = 0x564F5247; // VORG
    public const uint Vvar = 0x56564152; // VVAR

    public static bool IsFace(uint signature) => signature is TrueType or AppleTrueType or OpenTypeCff;

    public static string ToText(uint tag) =>
        string.Create(
            4,
            tag,
            static (text, value) =>
            {
                for (int i = 0; i < text.Length; i++)
                {
                    text[i] = (char)(byte)(value >> (24 - (8 * i)));
                }
            }
        );

    // A character past one byte matches no table, so the tag it stands in names none.
    public static bool TryParse(ReadOnlySpan<char> text, out uint tag)
    {
        tag = 0;
        foreach (char c in text)
        {
            if (c > 0xFF)
            {
                return false;
            }

            tag = (tag << 8) | c;
        }

        return text.Length == 4;
    }
}
