using Darkraise.Imaging;
using Darkraise.Text.Fonts.Variations;

namespace Darkraise.Text.Fonts.Sfnt;

// What a face says about itself, read alike by a load and by a reader that fetches only these tables.
internal sealed record SfntDescription(
    FontFormat Format,
    HeadTable Head,
    Os2Table? Os2,
    PostTable? Post,
    FontNames Names,
    FvarTable? Variations
)
{
    public FontStyle Style =>
        Os2 is null
            ? new FontStyle
            {
                WeightClass = (Head.MacStyle & 0x01) != 0 ? 700 : 400,
                WidthClass =
                    (Head.MacStyle & 0x20) != 0 ? 3
                    : (Head.MacStyle & 0x40) != 0 ? 7
                    : 5,
                IsBold = (Head.MacStyle & 0x01) != 0,
                IsItalic = (Head.MacStyle & 0x02) != 0,
                IsMonospaced = Post?.IsMonospaced ?? false,
            }
            : new FontStyle
            {
                WeightClass = Os2.WeightClass,
                WidthClass = Os2.WidthClass,
                IsBold = Os2.IsBold,
                IsItalic = Os2.IsItalic,
                IsOblique = Os2.IsOblique,
                IsMonospaced = Post?.IsMonospaced ?? false,
                EmbeddingFlags = Os2.EmbeddingFlags,
            };

    // The tables `Read` takes bytes from.
    public static bool IsReadFrom(uint tag) => tag is SfntTag.Head or SfntTag.Os2 or SfntTag.Post or SfntTag.Name or SfntTag.Fvar;

    public static SfntDescription Read(SfntDirectory directory, LoadContext context, List<FontWarning> warnings)
    {
        FontFormat format = FormatOf(directory);
        var head = HeadTable.Parse(directory.Start(directory.Require(SfntTag.Head), HeadTable.Bytes).Span);
        Os2Table? os2 = Optional(directory, SfntTag.Os2, warnings, record => Os2Table.Parse(directory.Data(record).Span));
        PostTable? post = Optional(
            directory,
            SfntTag.Post,
            warnings,
            record => PostTable.Parse(directory.Start(record, PostTable.HeaderBytes).Span)
        );
        FontNames? names = Optional(
            directory,
            SfntTag.Name,
            warnings,
            record => context.Share(record, () => new FontNames(NameTable.Parse(directory.Data(record)), context))
        );
        FvarTable? variations = Optional(
            directory,
            SfntTag.Fvar,
            warnings,
            record => context.Share(record, () => FvarTable.Parse(directory.Data(record), context))
        );
        return new SfntDescription(format, head, os2, post, names ?? FontNames.None, variations);
    }

    // A malformed table the font can do without is left out with a warning; an absent one is not a fault.
    public static T? Optional<T>(SfntDirectory directory, uint tag, List<FontWarning> warnings, Func<TableRecord, T?> parse)
        where T : class
    {
        if (!directory.TryGet(tag, out TableRecord record))
        {
            return null;
        }

        try
        {
            return parse(record);
        }
        catch (MalformedFileException e)
        {
            warnings.Add(new FontWarning(SfntTag.ToText(tag), e.Message));
            return null;
        }
    }

    private static FontFormat FormatOf(SfntDirectory directory) =>
        directory.Has(SfntTag.Cff2) ? FontFormat.Cff2
        : directory.Has(SfntTag.Cff) ? FontFormat.Cff
        : directory.Has(SfntTag.Glyf) ? FontFormat.TrueType
        : throw new UnsupportedFormatException("The font has no glyf, CFF or CFF2 outline table.");
}
