using Darkraise.Inference.Evaluation;

namespace Darkraise.Tests.Inference.Evaluation;

public sealed class TranslationScoresTests
{
    private const double Tolerance = 0.01;

    [Fact]
    public void Each_line_scores_as_sacreBLEU_scores_it()
    {
        Assert.Equal(100, ReferenceScores.Lines.Length);
        Assert.All(ReferenceScores.Lines, line =>
        {
            Assert.Equal(line.Chrf, TranslationScores.Chrf([line.Translation], [line.Reference], wordOrder: 0), Tolerance);
            Assert.Equal(line.ChrfPlusPlus, TranslationScores.Chrf([line.Translation], [line.Reference]), Tolerance);
        });
    }

    [Theory]
    [InlineData(0, ReferenceScores.Chrf)]
    [InlineData(1, ReferenceScores.ChrfPlus)]
    [InlineData(2, ReferenceScores.ChrfPlusPlus)]
    public void All_lines_together_score_as_sacreBLEU_scores_them(int wordOrder, double expected)
    {
        string[] translations = [.. ReferenceScores.Lines.Select(line => line.Translation)];
        string[] references = [.. ReferenceScores.Lines.Select(line => line.Reference)];

        Assert.Equal(expected, TranslationScores.Chrf(translations, references, wordOrder), Tolerance);
    }

    [Fact]
    public void Texts_that_say_nothing_score_zero()
    {
        Assert.Equal(0, TranslationScores.Chrf([], []));
        Assert.Equal(0, TranslationScores.Chrf([" "], [""]));
    }

    [Fact]
    public void Wrong_arguments_are_refused()
    {
        Assert.Throws<ArgumentException>(() => TranslationScores.Chrf(["one", "two"], ["one"]));
        Assert.Throws<ArgumentOutOfRangeException>(() => TranslationScores.Chrf(["one"], ["one"], wordOrder: -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => TranslationScores.Chrf(["one"], ["one"], wordOrder: 3));
    }
}
