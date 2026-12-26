using System.Net;
using Darkraise.Net.Http;

namespace Darkraise.Tests.Net.Http;

public sealed class RestClientVerbTests
{
    [Fact]
    public async Task Each_verb_reaches_a_real_server_over_one_connection()
    {
        await using var site = new HttpSite(call =>
            call.AnswerAsync(202, $"{call.Request.Method} {call.Request.Text}", "Content-Type: text/plain", "X-Site: yes")
        );
        using var client = new RestClient(new RestClientOptions { BaseUrl = new Uri(site.Url) });
        string[] verbs = ["GET", "POST", "PUT", "PATCH", "DELETE", "OPTIONS"];

        foreach (var verb in verbs)
        {
            foreach (var body in new[] { null, "body" })
            {
                var response = await client.ExecuteAsync(
                    new RestRequest(HttpMethod.Parse(verb), "things")
                    {
                        BodyBytes = body is null ? null : "body"u8.ToArray(),
                        BodyContentType = body is null ? null : "text/plain",
                        Headers = { ["X-Request"] = verb },
                    }
                );

                Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
                Assert.True(response.IsSuccessful);
                Assert.Equal($"{verb} {body}", response.Content);
                Assert.Equal("text/plain", response.ContentType);
                Assert.Equal("yes", Assert.Single(response.Headers["X-Site"]));
            }
        }

        var requests = site.Requests;
        Assert.Equal(
            verbs.SelectMany(verb => new[] { $"{verb} ", $"{verb} body" }),
            requests.Select(r => $"{r.Method} {r.Text}")
        );
        Assert.All(requests, request => Assert.Equal(request.Method, request.Headers["X-Request"]));
        Assert.All(
            requests,
            request => Assert.Equal(request.Body.Length == 0 ? null : "text/plain", request.Headers["Content-Type"])
        );
        Assert.Single(requests.Select(request => request.ClientPort).Distinct());
    }

    [Fact]
    public async Task Json_goes_to_a_real_server_and_comes_back()
    {
        await using var site = new HttpSite(call =>
            call.AnswerAsync(200, call.Request.Body, "Content-Type: application/json; charset=utf-8")
        );
        using var client = new RestClient(
            new RestClientOptions { BaseUrl = new Uri(site.Url), TypeInfoResolver = NetPayloadContext.Default }
        );

        var response = await client
            .Put("things/1")
            .AcceptJson()
            .WithJsonBody(new NetPayload { Value = 7 })
            .ExecuteAsync<NetPayload>();

        Assert.True(response.IsSuccessful);
        Assert.Equal(7, response.Data!.Value);
        var request = Assert.Single(site.Requests);
        Assert.Contains("7", request.Text, StringComparison.Ordinal);
        Assert.Equal("application/json", request.Headers["Content-Type"]);
        Assert.Equal("application/json", request.Headers["Accept"]);
    }
}
