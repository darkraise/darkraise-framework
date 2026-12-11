using System.Net;
using Darkraise.Net.Http;

namespace Darkraise.Tests.Net.Http;

public sealed class RestClientTransportFailureTests(ITestOutputHelper output)
{
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(3);

    [Fact]
    public async Task A_closed_port_is_reported_as_a_connection_error()
    {
        using var client = new RestClient();

        var response = await client
            .Post($"http://127.0.0.1:{LoopbackServer.UnusedPort()}/")
            .WithStringBody("0123456789")
            .ExecuteAsync();

        var error = Assert.IsType<HttpRequestException>(AssertTransportFailure(response));
        Assert.Equal(HttpRequestError.ConnectionError, error.HttpRequestError);
    }

    [Theory]
    [InlineData("close")]
    [InlineData("reset")]
    [InlineData("reset-mid-body")]
    public async Task A_request_the_server_received_is_never_reported_as_unsent(string row)
    {
        await using var server = new LoopbackServer(async connection =>
        {
            var head = await connection.ReadRequestHeadAsync();
            if (row != "reset-mid-body")
                await connection.ReadBodyAsync(head!);

            if (row == "close")
                connection.Close();
            else
                connection.Reset();
        });
        using var client = new RestClient();
        var body = new string('x', row == "reset-mid-body" ? 16 * 1024 * 1024 : 10);

        var response = await client.Post(server.Url).WithStringBody(body).ExecuteAsync();

        output.WriteLine(
            $"{row}: {(response.ErrorException as HttpRequestException)?.HttpRequestError} ({response.ErrorException?.GetType().Name})"
        );
        var error = Assert.IsType<HttpRequestException>(AssertTransportFailure(response));
        Assert.NotEqual(HttpRequestError.ConnectionError, error.HttpRequestError);
        Assert.NotEqual(HttpRequestError.NameResolutionError, error.HttpRequestError);
        Assert.Equal(1, server.Connections);
    }

    [Theory]
    [InlineData("no-head")]
    [InlineData("stalled-body")]
    public async Task A_timeout_is_reported_with_status_0(string row)
    {
        await using var server = new LoopbackServer(async connection =>
        {
            await connection.ReadRequestHeadAsync();
            if (row == "stalled-body")
                await connection.SendAsync("HTTP/1.1 200 OK\r\nContent-Length: 10\r\n\r\nx");
        });
        using var client = new RestClient();

        var response = await client.Get(server.Url).WithTimeout(TimeSpan.FromMilliseconds(250)).ExecuteAsync();

        Assert.IsAssignableFrom<OperationCanceledException>(AssertTransportFailure(response));
    }

    [Fact]
    public async Task The_typed_overload_copies_a_transport_failure()
    {
        using var client = new RestClient();

        var response = await client.Get($"http://127.0.0.1:{LoopbackServer.UnusedPort()}/").ExecuteAsync<string>();

        Assert.Equal((HttpStatusCode)0, response.StatusCode);
        Assert.False(response.IsSuccessful);
        Assert.NotNull(response.ErrorException);
        Assert.Null(response.Data);
    }

    [Fact]
    public async Task A_server_answer_of_500_keeps_its_status()
    {
        await using var server = new LoopbackServer(async connection =>
        {
            await connection.ReadRequestHeadAsync();
            await connection.SendAsync(LoopbackServer.Response(500, "boom"));
        });
        using var client = new RestClient();

        var response = await client.Get(server.Url).ExecuteAsync();

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("boom", response.Content);
        Assert.Null(response.ErrorException);
        Assert.False(response.IsSuccessful);
    }

    [Theory]
    [InlineData("before-head")]
    [InlineData("during-body")]
    public async Task A_cancelled_caller_token_still_throws(string row)
    {
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var server = new LoopbackServer(async connection =>
        {
            await connection.ReadRequestHeadAsync();
            if (row == "during-body")
                await connection.SendAsync("HTTP/1.1 200 OK\r\nContent-Length: 10\r\n\r\nx");

            reached.TrySetResult();
        });
        using var client = new RestClient();
        using var cancellation = new CancellationTokenSource();

        var pending = client.Get(server.Url).ExecuteAsync(cancellation.Token);
        await reached.Task.WaitAsync(Guard);
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending.WaitAsync(Guard));
    }

    private static Exception AssertTransportFailure(RestResponse response)
    {
        Assert.Equal((HttpStatusCode)0, response.StatusCode);
        Assert.False(response.IsSuccessful);
        Assert.Null(response.Content);
        Assert.Null(response.RawBytes);
        var error = response.ErrorException;
        Assert.NotNull(error);
        Assert.Equal(error.Message, response.ErrorMessage);
        return error;
    }
}
