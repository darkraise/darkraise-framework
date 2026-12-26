using System.Text;
using Darkraise.Net.JsonRpc;

namespace Darkraise.Tests.Net.JsonRpc;

public sealed class JsonRpcMessageTests
{
    // U+00FF stands for the byte FF, which no UTF-8 text holds: the payloads are written as Latin-1.
    private static readonly (string Payload, string Expected)[] Cases =
    [
        ("""{"jsonrpc":"2.0","id":7,"method":"m","params":[1]}""", "Request 7 n7 m [1] 0 -"),
        ("""{"jsonrpc":"2.0","id":"7","method":"m"}""", "Request \"7\" s7 m - 0 -"),
        ("""{"jsonrpc":"2.0","method":"m","params":{"a":1}}""", "Notification - - m {\"a\":1} 0 -"),
        ("""{"jsonrpc":"2.0","method":"m","result":1}""", "Notification - - m - 0 -"),
        ("""{"jsonrpc":"2.0","id":1,"result":5}""", """Response 1 n1 - {"jsonrpc":"2.0","id":1,"result":5} 0 -"""),
        ("""{"jsonrpc":"2.0","id":1,"error":null}""", """Response 1 n1 - {"jsonrpc":"2.0","id":1,"error":null} 0 -"""),
        ("""{"jsonrpc":"2.0","id":null,"error":{"code":1}}""", "Ignored - - - - 0 -"),
        ("""{"jsonrpc":"2.0","result":5}""", "Ignored - - - - 0 -"),
        ("""{"jsonrpc":"1.0","id":1,"result":5}""", "Ignored - - - - 0 -"),
        ("""[{"jsonrpc":"2.0","id":1,"method":"m"}]""", "Rejected - - - - -32600 Batch requests are not supported"),
        ("null", "Rejected - - - - -32600 Invalid Request"),
        ("5", "Rejected - - - - -32600 Invalid Request"),
        ("{}", "Rejected - - - - -32600 Invalid Request"),
        ("""{"jsonrpc":"1.0","id":2,"method":"m"}""", "Rejected 2 n2 - - -32600 Invalid Request"),
        ("""{"jsonrpc":"2.0","id":2,"method":5}""", "Rejected 2 n2 - - -32600 Invalid Request"),
        ("""{"jsonrpc":"2.0","id":null,"method":"m"}""", "Rejected - - - - -32600 Invalid Request"),
        ("""{"jsonrpc":"2.0","id":[1],"method":"m"}""", "Rejected - - - - -32600 Invalid Request"),
        ("", "Rejected - - - - -32700 Parse error"),
        ("{", "Rejected - - - - -32700 Parse error"),
        ("{} {}", "Rejected - - - - -32700 Parse error"),
        ("""{"jsonrpc":"2.0","id":1,"id":2,"method":"m"}""", "Rejected - - - - -32700 Parse error"),
        ("""{"jsonrpc":"2.0","id":1,"\u0069d":2,"method":"m"}""", "Rejected - - - - -32700 Parse error"),
        ("""{"jsonrpc":"2.0","id":1,"method":"m","\ud800":1}""", "Rejected - - - - -32700 Parse error"),
        ("""{"jsonrpc":"\ud800","id":1,"method":"m"}""", "Rejected - - - - -32700 Parse error"),
        ("""{"jsonrpc":"2.0","id":"\udc00","method":"m"}""", "Rejected - - - - -32700 Parse error"),
        ("""{"jsonrpc":"2.0","id":1,"method":"\ud800"}""", "Rejected - - - - -32700 Parse error"),
        ("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"m\",\"\u00ff\":1}", "Rejected - - - - -32700 Parse error"),
        ("{\"jsonrpc\":\"\u00ff\",\"id\":1,\"method\":\"m\"}", "Rejected - - - - -32700 Parse error"),
        ("{\"jsonrpc\":\"2.0\",\"id\":\"\u00ff\",\"method\":\"m\"}", "Rejected - - - - -32700 Parse error"),
        ("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"\u00ff\"}", "Rejected - - - - -32700 Parse error"),
    ];

    [Fact]
    public void Read_SortsEveryMessageAndThrowsForNone()
    {
        var wrong = new List<string>();
        foreach (var (payload, expected) in Cases)
        {
            var actual = Describe(Encoding.Latin1.GetBytes(payload));
            if (actual != expected)
                wrong.Add($"{payload}\n  expected: {expected}\n  actual:   {actual}");
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    [Theory]
    [InlineData(64, "Rejected - - - - -32600 Batch requests are not supported")]
    [InlineData(65, "Rejected - - - - -32700 Parse error")]
    public void Read_BoundsTheNesting(int depth, string expected)
    {
        Assert.Equal(expected, Describe(Encoding.ASCII.GetBytes(new string('[', depth) + new string(']', depth))));
    }

    [Fact]
    public void Read_HandsOutNodesWithoutAParent()
    {
        var message = JsonRpcMessage.Read("""{"jsonrpc":"2.0","id":7,"method":"m","params":{"a":1}}"""u8);

        Assert.Null(message.Id!.Parent);
        Assert.Null(message.Body!.Parent);
    }

    private static string Describe(byte[] payload)
    {
        var message = JsonRpcMessage.Read(payload);
        return string.Join(
            ' ',
            message.Kind.ToString(),
            message.Id?.ToJsonString() ?? "-",
            message.Key ?? "-",
            message.Method ?? "-",
            message.Body?.ToJsonString() ?? "-",
            message.ErrorCode.ToString(System.Globalization.CultureInfo.InvariantCulture),
            message.Reason ?? "-"
        );
    }
}
