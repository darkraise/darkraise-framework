using System.Text.Json.Serialization;
using Darkraise.Net.Http;

namespace Darkraise.Tests.Net.Http;

public class RestRequestBuilderTests
{
    [Fact]
    public void Build_CreatesRequestWithCorrectMethod()
    {
        using var client = new RestClient();
        var builder = client.Get("test/resource");
        var request = builder.Build();

        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal("test/resource", request.Resource);
    }

    [Fact]
    public void AddHeader_AddsToRequest()
    {
        using var client = new RestClient();
        var request = client.Post("test").AddHeader("X-Custom", "value").Build();

        Assert.True(request.Headers.ContainsKey("X-Custom"));
        Assert.Equal("value", request.Headers["X-Custom"]);
    }

    [Fact]
    public void AddQueryParameter_AddsToRequest()
    {
        using var client = new RestClient();
        var request = client.Get("search").AddQueryParameter("q", "hello").AddQueryParameter("page", "1").Build();

        Assert.Equal(2, request.QueryParameters.Count);
        Assert.Equal("hello", request.QueryParameters["q"]);
        Assert.Equal("1", request.QueryParameters["page"]);
    }

    [Fact]
    public void AcceptJson_SetsAcceptHeader()
    {
        using var client = new RestClient();
        var request = client.Get("api/data").AcceptJson().Build();

        Assert.Equal(ContentType.Json, request.Headers["Accept"]);
    }

    [Fact]
    public void WithJsonBody_SetsBody()
    {
        using var client = new RestClient(o => o.TypeInfoResolver = RestRequestBuilderTestsJsonContext.Default);
        var request = client.Post("api/data").WithJsonBody(new NamedBody { Name = "test" }).Build();

        Assert.NotNull(request.BodyBytes);
    }

    [Fact]
    public void WithTimeout_SetsTimeout()
    {
        using var client = new RestClient();
        var request = client.Get("slow-endpoint").WithTimeout(TimeSpan.FromMinutes(5)).Build();

        Assert.Equal(TimeSpan.FromMinutes(5), request.Timeout);
    }

    [Fact]
    public void WithBearerToken_SetsAuthenticator()
    {
        using var client = new RestClient();
        var request = client.Get("secure").WithBearerToken("mytoken").Build();

        Assert.NotNull(request.Authenticator);
    }

    [Fact]
    public void WithFormBody_SetsBody()
    {
        using var client = new RestClient();
        var request = client
            .Post("form")
            .WithFormBody(form =>
            {
                form["key1"] = "value1";
                form["key2"] = "value2";
            })
            .Build();

        Assert.NotNull(request.BodyBytes);
    }

    [Fact]
    public void AllHttpMethods_CreateCorrectMethod()
    {
        using var client = new RestClient();

        Assert.Equal(HttpMethod.Get, client.Get("r").Build().Method);
        Assert.Equal(HttpMethod.Post, client.Post("r").Build().Method);
        Assert.Equal(HttpMethod.Put, client.Put("r").Build().Method);
        Assert.Equal(HttpMethod.Patch, client.Patch("r").Build().Method);
        Assert.Equal(HttpMethod.Delete, client.Delete("r").Build().Method);
    }
}

internal sealed class NamedBody
{
    public string Name { get; set; } = "";
}

[JsonSerializable(typeof(NamedBody))]
internal sealed partial class RestRequestBuilderTestsJsonContext : JsonSerializerContext;
