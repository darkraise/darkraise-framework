using Darkraise.Tests.Fonts;
using Darkraise.Text.Fonts;
using Darkraise.Text.Shaping;
using Darkraise.Text.Unicode;
using Xunit;

namespace Darkraise.Tests.Shaping;

public sealed class ArabicShaperTests
{
    [Fact]
    public void A_run_of_marks_between_joining_contexts_shapes_with_unsafe_to_concat()
    {
        // BEH, FATHA, BEH with only the FATHA shaped: the pre-context leaves the joining state willing to join and the
        // run has no joining character of its own, so the post-context's step has no previous glyph to mark.
        ShapingFont font = ShapingFont.Create(FontFile.Load(new SfntBuilder().Glyphs([], []).Build()).Faces[0].DefaultInstance);

        GlyphRun run = TextShaper.Shape(
            font,
            "\u0628\u064E\u0628",
            1,
            1,
            new ShapingOptions
            {
                Direction = ShapingDirection.RightToLeft,
                Script = UnicodeScript.Arabic,
                Flags = ShapingFlags.ProduceUnsafeToConcat,
            }
        );

        Assert.Equal(1, run.Glyphs.Length);
    }
}
