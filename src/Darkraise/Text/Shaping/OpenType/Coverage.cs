// Origin: https://github.com/harfbuzz/harfbuzz/blob/11.4.5/src/OT/Layout/Common/Coverage.hh
// Version: HarfBuzz 11.4.5, ported to C#.
// Licence: Old MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Text.Shaping.OpenType;

// Coverage formats 1 and 2 (CoverageFormat1_3, CoverageFormat2_4 without the 24-bit forms, which HarfBuzz builds only
// with its experimental API). Offset 0 is the Null coverage, which covers nothing.
internal readonly struct Coverage(TableReader table, int offset)
{
    public const int NotCovered = -1;

    // get_coverage: the glyph's index in the coverage, or NotCovered.
    public int GetIndex(int glyph)
    {
        if (offset == 0)
        {
            return NotCovered;
        }

        switch (table.UInt16(offset))
        {
            case 1:
            {
                int low = 0;
                int high = table.UInt16(offset + 2) - 1;
                while (low <= high)
                {
                    int middle = (low + high) >>> 1;
                    int found = table.UInt16(offset + 4 + (2 * middle));
                    if (glyph < found)
                    {
                        high = middle - 1;
                    }
                    else if (glyph > found)
                    {
                        low = middle + 1;
                    }
                    else
                    {
                        return middle;
                    }
                }

                return NotCovered;
            }
            case 2:
            {
                int low = 0;
                int high = table.UInt16(offset + 2) - 1;
                while (low <= high)
                {
                    int middle = (low + high) >>> 1;
                    int record = offset + 4 + (6 * middle);
                    int first = table.UInt16(record);
                    if (glyph < first)
                    {
                        high = middle - 1;
                    }
                    else if (glyph > table.UInt16(record + 2))
                    {
                        low = middle + 1;
                    }
                    else
                    {
                        // A reversed range never matches: bsearch's comparison cannot find it.
                        return table.UInt16(record + 4) + (glyph - first);
                    }
                }

                return NotCovered;
            }
            default:
                return NotCovered;
        }
    }

    // get_population: the glyphs the coverage names; an unknown format reports NOT_COVERED, as HarfBuzz's.
    public long GetPopulation()
    {
        if (offset == 0)
        {
            return 0;
        }

        switch (table.UInt16(offset))
        {
            case 1:
                return table.UInt16(offset + 2);
            case 2:
            {
                long total = 0;
                int count = table.UInt16(offset + 2);
                for (int i = 0; i < count; i++)
                {
                    int record = offset + 4 + (6 * i);
                    int first = table.UInt16(record);
                    int last = table.UInt16(record + 2);
                    total += last < first ? 0 : last - first + 1;
                }

                return Math.Min(total, uint.MaxValue);
            }
            default:
                return uint.MaxValue;
        }
    }

    // collect_coverage into a digest.
    // Returns the entries visited.
    public int Collect(ref SetDigest digest)
    {
        if (offset == 0)
        {
            return 0;
        }

        switch (table.UInt16(offset))
        {
            case 1:
            {
                int count = table.UInt16(offset + 2);
                for (int i = 0; i < count; i++)
                {
                    digest.Add(table.UInt16(offset + 4 + (2 * i)));
                }

                return count;
            }
            case 2:
            {
                int count = table.UInt16(offset + 2);
                for (int i = 0; i < count; i++)
                {
                    int record = offset + 4 + (6 * i);
                    if (!digest.AddRange(table.UInt16(record), table.UInt16(record + 2)))
                    {
                        return i + 1;
                    }
                }

                return count;
            }
            default:
                return 0;
        }
    }

    // Coverage::sanitize: the format, then its sorted array; an unknown format is accepted and covers nothing.
    public static bool Sanitize(Sanitizer sanitizer, int position)
    {
        if (!sanitizer.CheckStruct(position, 2))
        {
            return false;
        }

        return sanitizer.UInt16(position) switch
        {
            1 => sanitizer.CheckArray16(position + 2, 2),
            2 => sanitizer.CheckArray16(position + 2, 6),
            _ => true,
        };
    }
}
