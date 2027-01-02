using System.Text;
using Darkraise.Text;

namespace Darkraise.Tests.Text;

public sealed class WordDiffTests
{
    [Theory]
    [InlineData("the same text", "the same text", "")]
    [InlineData("", "", "")]
    [InlineData("He go home.", "He goes home.", "3+2=goes")]
    [InlineData("he go home", "she goes home", "0+2=she|3+2=goes")]
    [InlineData("hello world", "hello, world", "5+0=,")]
    [InlineData("I have alot of it", "I have a lot of it", "7+4=a lot")]
    [InlineData("go in to it", "go into it", "3+5=into")]
    // Between other changes, so that the spaces on both sides of the word are as good.
    [InlineData("x in to y z", "q into y w", "0+1=q|2+5=into|10+1=w")]
    [InlineData("x alot y z", "q a lot y w", "0+1=q|2+4=a lot|9+1=w")]
    [InlineData("It is a a cat", "It is a cat", "8+2=")]
    [InlineData("the dog", "the dog barks", "7+0= barks")]
    [InlineData("the dog", "", "0+7=")]
    [InlineData("", "the dog", "0+0=the dog")]
    [InlineData("Дети играет во дворе", "Дети играют во дворе", "5+6=играют")]
    [InlineData("I dont know", "I don't know", "2+4=don't")]
    [InlineData("don't", "don\u2019t", "0+5=don\u2019t")]
    [InlineData("'so' it is", "\"so\" it is", "0+1=\"|3+1=\"")]
    [InlineData("a \U0001F600 b", "a \U0001F601 b", "2+2=\U0001F601")]
    [InlineData("caf\u00E9 cafe\u0301", "caf\u00E9 cafe", "5+5=cafe")]
    public void Changed_words_are_found_with_their_places(string original, string changed, string expected)
    {
        IReadOnlyList<WordEdit> edits = WordDiff.Compare(original, changed).Edits;

        Assert.Equal(expected, string.Join('|', edits.Select(edit => $"{edit.Start}+{edit.Length}={edit.Replacement}")));
    }

    [Theory]
    [InlineData("one two three four", "one 2 three four", 4, 1)]
    [InlineData("one two three four", "one two three four and five", 4, 2)]
    [InlineData("one two three four", "four", 4, 3)]
    [InlineData("one two, three", "one two three", 3, 0)]
    [InlineData("one two", "", 2, 2)]
    [InlineData("...", "one", 0, 1)]
    public void Changed_words_are_counted_without_punctuation(string original, string changed, int words, int changedWords)
    {
        WordChanges changes = WordDiff.Compare(original, changed);

        Assert.Equal((words, changedWords), (changes.WordCount, changes.ChangedWordCount));
    }

    [Theory]
    [InlineData("a b c", "a b c", "")]
    [InlineData("a b c d", "a x y d e", "1..3=1..3|4..4=4..5")]
    [InlineData("a b", "", "0..2=0..0")]
    [InlineData("b", "a b", "0..0=0..1")]
    public void Lists_of_words_are_compared_as_they_are(string original, string changed, string expected)
    {
        var changes = WordDiff.Compare(Split(original), Split(changed));

        Assert.Equal(expected, string.Join('|', changes.Select(change => $"{change.Removed}={change.Added}")));

        static string[] Split(string text) => text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    }

    [Fact]
    public void Another_white_space_is_no_difference()
    {
        Assert.Empty(WordDiff.Compare("one\u00A0two three", "one two\n three").Edits);
        Assert.Equal(new WordEdit(0, 7, "onetwo"), Assert.Single(WordDiff.Compare("one two", "onetwo").Edits));
    }

    [Fact]
    public void The_edits_make_the_changed_text_of_the_original()
    {
        var random = new Random(27);
        string[] words = ["a", "b", "c", "dd", ",", ".", " ", " ", " ", "\U0001F600", "e'e"];
        for (int run = 0; run < 3000; run++)
        {
            string original = Make(random.Next(30)),
                changed = Make(random.Next(30));

            WordChanges changes = WordDiff.Compare(original, changed);

            Assert.Equal(changed, Apply(original, changes.Edits));
            Assert.All(changes.Edits.Zip(changes.Edits.Skip(1)), pair =>
                Assert.True(pair.First.Start + pair.First.Length < pair.Second.Start)
            );
        }

        // Runs of white space would be equal and not the same.
        string Make(int count) =>
            string.Join(
                ' ',
                string.Concat(Enumerable.Range(0, count).Select(_ => words[random.Next(words.Length)]))
                    .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            );
    }

    [Fact]
    public void As_few_words_as_possible_are_changed()
    {
        string original = string.Join(' ', Enumerable.Range(0, 5000));
        string changed = string.Join(' ', Enumerable.Range(0, 5000).Where(one => one % 50 != 7));

        WordChanges changes = WordDiff.Compare(original, changed);

        Assert.Equal(100, changes.ChangedWordCount);
        Assert.Equal(100, changes.Edits.Count);
    }

    [Fact]
    public void Texts_with_little_in_common_are_one_edit()
    {
        string original = "Start " + string.Join(' ', Enumerable.Range(0, 100_000)) + " end";
        string changed = "Start " + string.Join(' ', Enumerable.Range(0, 100_000).Select(one => -one * 3)) + " end";

        WordEdit edit = Assert.Single(WordDiff.Compare(original, changed).Edits);

        Assert.Equal(changed, Apply(original, [edit]));
        Assert.True(edit.Start >= 6);
    }

    private static string Apply(string text, IReadOnlyList<WordEdit> edits)
    {
        var result = new StringBuilder(text);
        foreach (WordEdit edit in edits.Reverse())
            result.Remove(edit.Start, edit.Length).Insert(edit.Start, edit.Replacement);
        return result.ToString();
    }
}
