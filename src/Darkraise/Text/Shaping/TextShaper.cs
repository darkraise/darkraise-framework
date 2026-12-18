using Darkraise.Imaging;
using Darkraise.Text.Unicode;

namespace Darkraise.Text.Shaping;

/// <summary>Shapes runs of text: characters to positioned glyphs of one font, as HarfBuzz 11.4.5 does.</summary>
public static class TextShaper
{
    private const int MaxLanguageLength = 64;

    /// <summary>
    /// Shapes <c>text[start..(start + length)]</c>, with the text around it as context, as HarfBuzz's pre- and
    /// post-context.
    /// </summary>
    /// <param name="font">The font.</param>
    /// <param name="text">The text the run is part of.</param>
    /// <param name="start">The UTF-16 index of the run.</param>
    /// <param name="length">The run's length in UTF-16 code units.</param>
    /// <param name="options">How to shape it.</param>
    /// <param name="cancellationToken">Stops the shaping.</param>
    /// <returns>The glyphs, their clusters being UTF-16 indices in <paramref name="text"/>.</returns>
    /// <exception cref="ArgumentException">
    /// An argument is out of range: the run passes the text, the language has more than 64 characters, or a feature is
    /// the default value.
    /// </exception>
    /// <exception cref="ImageLimitExceededException">The run passes one of <see cref="ShapingFont.Limits"/>.</exception>
    /// <exception cref="MalformedFileException">A glyph's metrics cannot be read from the font.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    public static GlyphRun Shape(
        ShapingFont font,
        ReadOnlySpan<char> text,
        int start,
        int length,
        ShapingOptions options,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(font);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfNegative(start);
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(length, text.Length - start);
        if (options.Language is { Length: > MaxLanguageLength })
        {
            throw new ArgumentException($"A language tag has at most {MaxLanguageLength} characters.", nameof(options));
        }

        IReadOnlyList<FontFeature> features = options.Features ?? [];
        foreach (FontFeature feature in features)
        {
            if (feature.Tag is null)
            {
                throw new ArgumentException("A feature has no tag: it is the default value.", nameof(options));
            }
        }

        if (options.Direction is { } given && !Directions.IsValid(given))
        {
            throw new ArgumentException($"{given} is not a direction.", nameof(options));
        }

        cancellationToken.ThrowIfCancellationRequested();
        return ShapeWithin(font, text, new TextRange(0, text.Length), start, length, options, features, null, cancellationToken);
    }

    // Shapes a run whose arguments are checked, with the text of the context range around it as context, under its own
    // caps or, given a budget, under what is left of the budget, which it then charges.
    internal static GlyphRun ShapeWithin(
        ShapingFont font,
        ReadOnlySpan<char> text,
        TextRange context,
        int start,
        int length,
        ShapingOptions options,
        IReadOnlyList<FontFeature> features,
        ShapingBudget? budget,
        CancellationToken cancellationToken
    )
    {
        int characters = 0;
        for (int i = start; i < start + length; i += Utf16Width(text, i))
        {
            characters++;
        }

        ShapingLimits limits = font.Limits;
        var buffer = new ShapingBuffer(
            characters,
            budget?.Glyphs ?? limits.GlyphCap(characters),
            budget?.Operations ?? limits.OperationCap(characters),
            cancellationToken
        )
        {
            Flags = options.Flags,
            ClusterLevel = options.ClusterLevel,
            Metrics = budget is null ? new GlyphMetrics(font, cancellationToken) : new GlyphMetrics(font, budget.MetricWork),
        };
        AddText(buffer, text[..context.End], context.Start, start, length);

        // hb_buffer_guess_segment_properties: the first script that is not Common, Inherited or Unknown, and its
        // horizontal direction.
        UnicodeScript script = options.Script;
        if (script == UnicodeScript.None)
        {
            for (int i = 0; i < buffer.Len; i++)
            {
                UnicodeScript found = UnicodeProperties.GetScript(buffer.Info[i].Codepoint);
                if (found is not (UnicodeScript.Common or UnicodeScript.Inherited or UnicodeScript.Unknown))
                {
                    script = found;
                    break;
                }
            }
        }

        ShapingDirection direction = options.Direction ?? Directions.HorizontalDirection(script);
        if (!Directions.IsValid(direction))
        {
            direction = ShapingDirection.LeftToRight;
        }

        buffer.Script = script;
        buffer.Direction = direction;
        buffer.Language = OpenTypeTags.CanonicalLanguage(options.Language);

        if (buffer.Len == 0)
        {
            return new GlyphRun(font, direction, script, start, length, []);
        }

        ShapePlan plan = font.GetPlan(direction, script, buffer.Language, features, buffer);
        ShapingPipeline.Shape(plan, font, buffer, features);
        if (budget is not null)
        {
            budget.SpendGlyphs(buffer.Len);
            budget.Operations = buffer.MaxOperations;
        }

        var glyphs = new ShapedGlyph[buffer.Len];
        for (int i = 0; i < glyphs.Length; i++)
        {
            GlyphInfo info = buffer.Info[i];
            GlyphPosition pos = buffer.Pos[i];
            glyphs[i] = new ShapedGlyph(
                (ushort)info.Codepoint,
                info.Cluster,
                pos.XAdvance,
                pos.YAdvance,
                pos.XOffset,
                pos.YOffset,
                (ShapedGlyphFlags)(info.Mask & (GlyphFlag.UnsafeToBreak | GlyphFlag.UnsafeToConcat))
            );
        }

        return new GlyphRun(font, direction, script, start, length, glyphs);
    }

    // hb_buffer_add_utf16: up to five code points of context each side, ordered outward, and a lone surrogate read as
    // U+FFFD, HarfBuzz's replacement character.
    private static void AddText(ShapingBuffer buffer, ReadOnlySpan<char> text, int contextStart, int start, int length)
    {
        for (int at = start; at > contextStart && buffer.ContextLen[0] < ShapingBuffer.ContextLength; )
        {
            int width = 1;
            if (at >= contextStart + 2 && char.IsLowSurrogate(text[at - 1]) && char.IsHighSurrogate(text[at - 2]))
            {
                width = 2;
            }

            at -= width;
            buffer.Context[0][buffer.ContextLen[0]++] = Read(text, at);
        }

        int end = start + length;
        for (int at = start; at < end; )
        {
            int width = Utf16Width(text[..end], at);
            buffer.Add(Read(text[..end], at), at);
            at += width;
        }

        for (int at = end; at < text.Length && buffer.ContextLen[1] < ShapingBuffer.ContextLength; )
        {
            buffer.Context[1][buffer.ContextLen[1]++] = Read(text, at);
            at += Utf16Width(text, at);
        }
    }

    private static int Read(ReadOnlySpan<char> text, int index)
    {
        int codePoint = Utf16.Read(text, index, out _);
        return codePoint is >= 0xD800 and <= 0xDFFF ? 0xFFFD : codePoint;
    }

    private static int Utf16Width(ReadOnlySpan<char> text, int index)
    {
        Utf16.Read(text, index, out int width);
        return width;
    }
}
