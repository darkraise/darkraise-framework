using Darkraise.Llm;

namespace Darkraise.Tests.Llm;

public sealed class ToolCallIdsTests
{
    [Fact]
    public void An_id_that_every_provider_takes_stays()
    {
        var ids = ToolCallIds.Choose([ChatMessage.User("?"), Calls("toolu_01", "call-2"), Results("toolu_01", "call-2")], "x");

        Assert.Equal([], ids[0]);
        Assert.Equal(["toolu_01", "call-2"], ids[1]);
        Assert.Equal(ids[1], ids[2]);
    }

    [Fact]
    public void An_id_of_another_form_or_a_second_time_is_replaced_in_the_call_and_its_result()
    {
        var longId = new string('a', 65);
        var ids = ToolCallIds.Choose(
            [
                Calls("functions.get:0", "", longId),
                Results("functions.get:0", "", longId),
                Calls("same"),
                Results("same"),
                Calls("same", "call_3"),
                Results("same", "call_3"),
            ],
            "x"
        );

        Assert.Equal(["call_1", "call_2", "call_4"], ids[0]);
        Assert.Equal(["same"], ids[2]);
        Assert.Equal(["call_5", "call_3"], ids[4]);
        Assert.Equal((ids[0], ids[4]), (ids[1], ids[5]));
    }

    [Fact]
    public void A_message_that_goes_back_unchanged_keeps_its_ids()
    {
        var native = Calls("a.b", "id") with { Native = new ProviderContent("x", JsonText.Parse("[]")) };

        var ids = ToolCallIds.Choose([native, Results("a.b", "id"), Calls("id"), Results("id")], "x");
        var elsewhere = ToolCallIds.Choose([native, Results("a.b", "id")], "y");

        Assert.Equal(["a.b", "id"], ids[1]);
        Assert.Equal(["call_1"], ids[3]);
        Assert.Equal(["call_1", "id"], elsewhere[1]);
    }

    [Fact]
    public void A_server_can_want_ids_of_one_length_without_marks()
    {
        var ids = ToolCallIds.Choose(
            [
                Calls("D681PevKs", "000000001", "call_abcd", "D681PevKsx"),
                Results("D681PevKs", "000000001", "call_abcd", "D681PevKsx"),
            ],
            "x",
            9
        );

        Assert.Equal(["D681PevKs", "000000001", "000000002", "000000003"], ids[0]);
        Assert.Equal(ids[0], ids[1]);
    }

    [Fact]
    public void The_calls_of_an_answer_get_ids_that_are_free()
    {
        var ids = ToolCallIds.ForAnswer([ChatMessage.User("?"), Calls("call_2", "x"), Results("call_2", "x")]);

        Assert.Equal(["call_1", "call_3", "call_4"], ids.Take(3));
    }

    private static ChatMessage Calls(params string[] ids) =>
        new(ChatRole.Assistant, [.. ids.Select(id => new ToolCallPart(id, "tool", "{}"))]);

    private static ChatMessage Results(params string[] ids) =>
        ChatMessage.ToolResults([.. ids.Select(id => new ToolResultPart(id, "tool", ToolOutput.FromText("ok")))]);
}
