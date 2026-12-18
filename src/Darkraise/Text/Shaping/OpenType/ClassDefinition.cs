// Origin: https://github.com/harfbuzz/harfbuzz/blob/11.4.5/src/hb-ot-layout-common.hh
// Version: HarfBuzz 11.4.5, ported to C#.
// Licence: Old MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Text.Shaping.OpenType;

// ClassDef formats 1 and 2 (ClassDefFormat1_3, ClassDefFormat2_4 without the 24-bit forms); offset 0 is the Null
// ClassDef, which gives every glyph class 0.
internal readonly struct ClassDefinition(TableReader table, int offset)
{
    public bool IsNull => offset == 0;

    public int GetClass(int glyph)
    {
        if (offset == 0)
        {
            return 0;
        }

        switch (table.UInt16(offset))
        {
            case 1:
            {
                int start = table.UInt16(offset + 2);
                int count = table.UInt16(offset + 4);
                int index = glyph - start;
                return (uint)index < (uint)count ? table.UInt16(offset + 6 + (2 * index)) : 0;
            }
            case 2:
            {
                // RangeRecord's bsearch: the records are meant to be sorted, and an unsorted list is searched as if
                // it were, as HarfBuzz does.
                int count = table.UInt16(offset + 2);
                int low = 0;
                int high = count - 1;
                while (low <= high)
                {
                    int middle = (low + high) >>> 1;
                    int record = offset + 4 + (6 * middle);
                    if (glyph < table.UInt16(record))
                    {
                        high = middle - 1;
                    }
                    else if (glyph > table.UInt16(record + 2))
                    {
                        low = middle + 1;
                    }
                    else
                    {
                        return table.UInt16(record + 4);
                    }
                }

                return 0;
            }
            default:
                return 0;
        }
    }

    // ClassDef's sanitize: the header and the arrays it declares lie in the table.
    public void Check()
    {
        if (offset == 0)
        {
            return;
        }

        switch (table.UInt16(offset))
        {
            case 1:
                table.Require(offset + 6, table.UInt16(offset + 4), 2);
                break;
            case 2:
                table.Require(offset + 4, table.UInt16(offset + 2), 6);
                break;
        }
    }
}
