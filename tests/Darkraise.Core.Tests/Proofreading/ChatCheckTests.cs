using System.Globalization;
using Darkraise.Llm;
using Darkraise.Proofreading;
using Darkraise.Tests.Llm;

namespace Darkraise.Tests.Proofreading;

public sealed class ChatCheckTests
{
    private const string Wrong = "He go home, and  she stay here.";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_changed_words_of_an_answer_are_the_issues()
    {
        using ScriptedChatClient client = new ScriptedChatClient().Answer("\nHe goes home, and she stays here.\n");
        ChatCheck check = new(
            client,
            new ChatCheckOptions
            {
                Instructions = "A short story.",
                Confidence = 0.25f,
                Chat = new ChatOptions { Temperature = 0, Reasoning = ReasoningEffort.None },
            }
        );

        IReadOnlyList<CheckedPassage> results = await check.CheckAsync([$" {Wrong} ", "* * *", "12."], cancellationToken: Token);

        Assert.Equal(
            [new TextIssue(4, 2, "go", "goes", "chat", 0.25f), new TextIssue(22, 4, "stay", "stays", "chat", 0.25f)],
            results[0].Issues
        );
        Assert.All(results, result => Assert.Null(result.Error));
        // What has no letter is not sent.
        ChatRequest request = Assert.Single(client.Requests);
        Assert.Equal(Wrong, Assert.Single(request.Messages).Text);
        Assert.EndsWith("Without an error, answer with the text as it is.\nA short story.", request.Options!.System!);
        Assert.Equal((0, ReasoningEffort.None), (request.Options.Temperature, request.Options.Reasoning));
    }

    [Fact]
    public async Task A_passage_that_fails_leaves_the_others_alone()
    {
        using ScriptedChatClient client = new ScriptedChatClient()
            .Answer("He went to his house while she remained in this place.")
            .Answer("   ")
            .Answer(new ChatResponse { Message = ChatMessage.Assistant("He go"), FinishReason = ChatFinishReason.Length })
            .Fail(LlmErrorKind.Refused, "The model refused.")
            .Answer("He goes home, and she stays here.");

        IReadOnlyList<CheckedPassage> results = await new ChatCheck(client, new ChatCheckOptions { MaxParallel = 1 }).CheckAsync(
            [Wrong, Wrong, Wrong, Wrong, Wrong],
            cancellationToken: Token
        );

        Assert.Equal(
            [
                "The model changed too many words, so its answer was thrown away.",
                "The model gave an empty answer.",
                "The answer was cut off at the token limit or at the end of the model's context.",
                "The model refused.",
                null,
            ],
            results.Select(result => result.Error)
        );
        Assert.Equal([0, 0, 0, 0, 2], results.Select(result => result.Issues.Count));
    }

    [Theory]
    [InlineData("Here is the corrected text:\n\n{0}")]
    [InlineData("Corrected text\n{0}")]
    [InlineData("{0} I hope that this helps.")]
    public async Task An_answer_with_words_about_the_text_is_thrown_away(string answer)
    {
        string text = string.Join(' ', Enumerable.Range(0, 5).Select(i => $"Man {i} go home, and he stay here."));
        using ScriptedChatClient client = new ScriptedChatClient().Answer(
            string.Format(CultureInfo.InvariantCulture, answer, text.Replace("go", "goes"))
        );

        CheckedPassage result = Assert.Single(await new ChatCheck(client).CheckAsync([text], cancellationToken: Token));

        Assert.Empty(result.Issues);
        Assert.Equal("The model added or left out a sentence, so its answer was thrown away.", result.Error);
    }

    [Fact]
    public async Task An_answer_without_a_sentence_of_the_text_is_thrown_away()
    {
        string text = string.Join(' ', Enumerable.Repeat(Wrong, 4));
        using ScriptedChatClient client = new ScriptedChatClient().Answer($"{text} She said so.").Answer(text);

        IReadOnlyList<CheckedPassage> results = await new ChatCheck(client, new ChatCheckOptions { MaxParallel = 1 }).CheckAsync(
            [$"{text} \"No.\" She said so.", $"{text} At 1030 etc"],
            cancellationToken: Token
        );

        Assert.Contains("left out a sentence", results[0].Error);
        Assert.Null(results[1].Error);
    }

    [Theory]
    [InlineData("Teh end", "The end", 0.3, 1)]
    [InlineData("Teh", "The", 0.3, 1)]
    [InlineData("Teh edn", "The end", 0.3, 0)]
    [InlineData("Teh end", "The end", 0, 0)]
    public async Task One_word_of_a_short_passage_may_change(string text, string answer, double share, int issues)
    {
        using ScriptedChatClient client = new ScriptedChatClient().Answer(answer);
        ChatCheck check = new(client, new ChatCheckOptions { MaxChangedShare = share });

        CheckedPassage result = Assert.Single(await check.CheckAsync([text], cancellationToken: Token));

        Assert.Equal(issues, result.Issues.Count);
        Assert.Equal(issues == 0, result.Error is not null);
    }

    [Theory]
    [InlineData(LlmErrorKind.Authentication, 1)]
    [InlineData(LlmErrorKind.Billing, 1)]
    [InlineData(LlmErrorKind.ServerError, 3)]
    public async Task A_failure_that_every_passage_would_have_ends_the_requests(LlmErrorKind kind, int requests)
    {
        using ScriptedChatClient client = new();
        for (int i = 0; i < requests; i++)
            client.Fail(kind);

        IReadOnlyList<CheckedPassage> results = await new ChatCheck(client, new ChatCheckOptions { MaxParallel = 1 }).CheckAsync(
            [Wrong, Wrong, Wrong],
            cancellationToken: Token
        );

        Assert.Equal(requests, client.Requests.Count);
        Assert.All(results, result => Assert.Equal("The script fails here.", result.Error));
    }

    [Fact]
    public async Task A_long_passage_is_sent_in_whole_sentences()
    {
        string passage = string.Join(' ', Enumerable.Repeat(Wrong, 300));
        using ScriptedChatClient client = new();
        for (int i = 0; i < 3; i++)
            client.Answer((request, _) => Task.FromResult(Correct(request)));

        CheckedPassage result = Assert.Single(await new ChatCheck(client).CheckAsync([passage], cancellationToken: Token));

        Assert.Equal(3, client.Requests.Count);
        Assert.All(client.Requests, request => Assert.InRange(request.Messages[0].Text.Length, 2, 4000));
        Assert.Equal(passage, string.Join(' ', client.Requests.Select(request => request.Messages[0].Text)));
        Assert.Equal(600, result.Issues.Count);
        Assert.All(result.Issues, issue => Assert.Equal(issue.Original, passage.Substring(issue.Start, issue.Length)));

        static ChatResponse Correct(ChatRequest request) =>
            new()
            {
                Message = ChatMessage.Assistant(request.Messages[0].Text.Replace("go ", "goes ").Replace("stay ", "stays ")),
                FinishReason = ChatFinishReason.Stop,
            };
    }

    [Fact]
    public void Options_that_cannot_be_are_refused()
    {
        using ScriptedChatClient client = new();
        foreach (
            ChatCheckOptions wrong in new ChatCheckOptions[]
            {
                new() { MaxChangedShare = 1.1 },
                new() { MaxChangedShare = double.NaN },
                new() { Confidence = -1 },
                new() { MaxParallel = 0 },
                new() { Chat = new ChatOptions { System = "x" } },
                new() { Chat = new ChatOptions { OutputFormat = new ChatOutputFormat("x", []) } },
            }
        )
            Assert.Throws<ArgumentException>(() => new ChatCheck(client, wrong));
    }
}
