using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Darkraise.Net.Http;
using Darkraise.Net.Http.Serialization;
using Darkraise.Tests.Serialization;

namespace Darkraise.Tests.Net.Http;

public sealed class NetPayload
{
    public int Value { get; set; }
}

[JsonSerializable(typeof(NetPayload))]
internal sealed partial class NetPayloadContext : JsonSerializerContext;

public sealed class RestClientJsonTests
{
    private sealed class StubHandler : HttpMessageHandler
    {
        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            if (request.Content is not null)
            {
                Body = await request.Content.ReadAsStringAsync(cancellationToken);
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"value\":4}", Encoding.UTF8, "application/json"),
            };
        }
    }

    private static RestClient Client(RestClientOptions options, StubHandler stub)
    {
        options.BaseUrl = new Uri("http://stub/");
        return new RestClient(options, TimeProvider.System, stub);
    }

    [Fact]
    public async Task Resolver_is_used_for_body_and_response()
    {
        var stub = new StubHandler();
        var resolver = new RecordingResolver(NetPayloadContext.Default);
        using var client = Client(new RestClientOptions { TypeInfoResolver = resolver }, stub);

        var response = await client.Post("x").WithJsonBody(new NetPayload { Value = 3 }).ExecuteAsync<NetPayload>();

        Assert.Contains("3", stub.Body);
        Assert.Equal(4, response.Data!.Value);
        Assert.Contains(typeof(NetPayload), resolver.Requested);
    }

    [Fact]
    public async Task No_resolver_falls_back_to_reflection()
    {
        var stub = new StubHandler();
        using var client = Client(new RestClientOptions(), stub);

        var response = await client.Post("x").WithJsonBody(new NetPayload { Value = 3 }).ExecuteAsync<NetPayload>();

        Assert.Contains("3", stub.Body);
        Assert.Equal(4, response.Data!.Value);
    }

    [Fact]
    public async Task Per_call_options_use_the_client_resolver()
    {
        var stub = new StubHandler();
        var resolver = new RecordingResolver(NetPayloadContext.Default);
        using var client = Client(new RestClientOptions { TypeInfoResolver = resolver }, stub);

        await client
            .Post("x")
            .WithJsonBody(new NetPayload { Value = 3 }, new JsonSerializerOptions { WriteIndented = true })
            .ExecuteAsync<NetPayload>();

        Assert.Contains("\n", stub.Body);
        Assert.Contains("3", stub.Body);
        Assert.Contains(typeof(NetPayload), resolver.Requested);
    }

    [Fact]
    public void JsonContentSerializer_uses_its_resolver()
    {
        var resolver = new RecordingResolver(NetPayloadContext.Default);
        var serializer = new JsonContentSerializer(options: new JsonSerializerOptions(), resolver: resolver);

        Assert.Equal("{\"Value\":5}", serializer.Serialize(new NetPayload { Value = 5 }));
        Assert.Equal(6, serializer.Deserialize<NetPayload>("{\"Value\":6}")!.Value);
        Assert.Contains(typeof(NetPayload), resolver.Requested);
    }
}
