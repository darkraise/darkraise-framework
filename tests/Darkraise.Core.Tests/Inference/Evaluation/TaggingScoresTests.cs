using Darkraise.Inference;
using Darkraise.Inference.Evaluation;

namespace Darkraise.Tests.Inference.Evaluation;

public sealed class TaggingScoresTests
{
    [Theory]
    [InlineData("B-PER I-PER O B-LOC", "0+3 PER|6+1 LOC")]
    [InlineData("B-PER B-PER", "0+1 PER|2+1 PER")]
    [InlineData("I-PER I-PER O I-PER", "0+3 PER|6+1 PER")]
    [InlineData("B-PER I-LOC I-LOC", "0+1 PER|2+3 LOC")]
    [InlineData("PER I-PER PER", "0+3 PER|4+1 PER")]
    [InlineData("O O", "")]
    [InlineData("", "")]
    public void Words_are_joined_to_spans(string labels, string expected)
    {
        // Words of one character with a space between them.
        TaggedWord[] words =
        [
            .. labels.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select((label, i) => new TaggedWord(2 * i, 1, label, 1)),
        ];

        IReadOnlyList<LabelledSpan> spans = TaggingScores.FromTags(words);

        Assert.Equal(expected, string.Join('|', spans.Select(span => $"{span.Start}+{span.Length} {span.Label}")));
    }

    [Fact]
    public void Spans_count_when_place_and_label_agree()
    {
        LabelledSpan person = new(0, 4, "PER"),
            place = new(9, 3, "LOC");
        IReadOnlyList<LabelledSpan>[] found =
        [
            [person, place, person],
            [place with { Length = 2 }, person with { Label = "ORG" }],
            [],
        ];
        IReadOnlyList<LabelledSpan>[] expected =
        [
            [place, person],
            [place, person],
            [person],
        ];

        SpanScore score = TaggingScores.Spans(found, expected);

        Assert.Equal((5, 5, 2), (score.Found, score.Expected, score.Correct));
        Assert.Equal(0.4, score.F, 1e-12);

        // Two of two are right, and two of four were found.
        score = TaggingScores.Spans([expected[0], []], [expected[0], expected[1]], beta: 0.5);
        Assert.Equal((1.0, 0.5), (score.Precision, score.Recall));
        Assert.Equal(1.25 * 0.5 / (0.25 + 0.5), score.F, 1e-12);
    }

    [Fact]
    public void A_share_of_nothing_is_zero()
    {
        Assert.Equal(default, TaggingScores.Spans([], []));
        Assert.Equal(
            new SpanScore(0, 0, 0, 0, 1, 0),
            TaggingScores.Spans(
                [
                    [],
                ],
                [
                    [new(0, 1, "x")],
                ]
            )
        );
        Assert.Throws<ArgumentException>(() =>
            TaggingScores.Spans(
                [
                    [],
                ],
                []
            )
        );
        Assert.Throws<ArgumentOutOfRangeException>(() => TaggingScores.Spans([], [], beta: 0));
    }
}
