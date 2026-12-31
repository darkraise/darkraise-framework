using System.Text;
using System.Text.Json.Nodes;
using Darkraise.Net.JsonRpc;

namespace Darkraise.Tests.Net.JsonRpc;

public sealed class JsonRpcConnectionAnswerTests
{
    [Theory]
    [InlineData("\"boom\"")]
    [InlineData("5")]
    [InlineData("true")]
    [InlineData("[1]")]
    public async Task An_error_that_is_no_object_fails_the_request_and_is_its_data(string error)
    {
        var failure = await Assert.ThrowsAsync<JsonRpcException>(() =>
            AskAsync($$"""{"jsonrpc":"2.0","id":1,"error":{{error}}}""")
        );

        Assert.Equal(JsonRpcErrorCodes.InternalError, failure.Code);
        Assert.Equal("Unknown error", failure.Message);
        Assert.Equal(error, failure.ErrorData!.ToJsonString());
    }

    [Fact]
    public async Task An_error_that_is_null_is_no_error()
    {
        var result = await AskAsync("""{"jsonrpc":"2.0","id":1,"error":null,"result":5}""");

        Assert.Equal(5, result!.GetValue<int>());
    }

    [Theory]
    [InlineData("""{"code":-5,"message":"\ud800","data":[1]}""")]
    [InlineData("{\"code\":-5,\"message\":\"\u00ff\",\"data\":[1]}")]
    [InlineData("""{"code":-5,"message":7,"data":[1]}""")]
    [InlineData("""{"code":-5,"data":[1]}""")]
    public async Task An_error_message_that_is_no_text_counts_as_absent(string error)
    {
        var failure = await Assert.ThrowsAsync<JsonRpcException>(() =>
            AskAsync($$"""{"jsonrpc":"2.0","id":1,"error":{{error}}}""")
        );

        Assert.Equal(-5, failure.Code);
        Assert.Equal("Unknown error", failure.Message);
        Assert.Equal("[1]", failure.ErrorData!.ToJsonString());
    }

    [Fact]
    public async Task An_error_object_with_an_unreadable_member_name_still_fails_the_request()
    {
        var failure = await Assert.ThrowsAsync<JsonRpcException>(() =>
            AskAsync("{\"jsonrpc\":\"2.0\",\"id\":1,\"error\":{\"code\":-5,\"\u00ff\":1}}")
        );

        Assert.Equal(JsonRpcErrorCodes.InternalError, failure.Code);
        Assert.Equal("Unknown error", failure.Message);
    }

    [Fact]
    public async Task Text_that_is_no_text_is_answered_and_the_reading_goes_on()
    {
        string[] envelopes =
        [
            """{"jsonrpc":"2.0","id":1,"method":"ping","*":1}""",
            """{"jsonrpc":"*","id":1,"method":"ping"}""",
            """{"jsonrpc":"2.0","id":"*","method":"ping"}""",
            """{"jsonrpc":"2.0","id":1,"method":"*"}""",
        ];
        string[] broken =
        [
            .. envelopes.Select(line => line.Replace("*", "\\ud800")),
            .. envelopes.Select(line => line.Replace('*', '\u00ff')),
        ];
        var text = string.Join('\n', broken) + "\n" + """{"jsonrpc":"2.0","id":9,"method":"ping"}""" + "\n";
        using var input = new MemoryStream(Encoding.Latin1.GetBytes(text));
        using var output = new MemoryStream();
        using var connection = new JsonRpcConnection(input, output);
        connection.OnRequest("ping", (_, _) => Task.FromResult<JsonNode?>("pong"));

        await connection.RunAsync(TestTimeout.Token);

        var lines = Encoding
            .UTF8.GetString(output.ToArray())
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => JsonNode.Parse(line)!)
            .ToArray();
        Assert.Equal(broken.Length + 1, lines.Length);
        Assert.All(
            lines[..^1],
            line =>
            {
                Assert.Equal(JsonRpcErrorCodes.ParseError, line["error"]!["code"]!.GetValue<int>());
                Assert.Null(line["id"]);
            }
        );
        Assert.Equal("pong", lines[^1]["result"]!.GetValue<string>());
    }

    // Asks, and is given the answer as Latin-1, in which U+00FF is a byte that no UTF-8 text holds.
    private static async Task<JsonNode?> AskAsync(string answer)
    {
        using var script = new JsonRpcScript();
        var run = script.Connection.RunAsync(TestTimeout.Token);
        var ask = script.Connection.SendRequestAsync("ask", null, TestTimeout.Token);
        await script.SendAsync(Encoding.Latin1.GetBytes(answer));
        try
        {
            return await ask;
        }
        finally
        {
            script.Close();
            await run.Limited();
        }
    }
}
