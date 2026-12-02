using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Darkraise.Extensions;
using Darkraise.Tests.Serialization;

namespace Darkraise.Tests.Extensions;

public sealed class Payload
{
    public int Value { get; set; }
}

[JsonSerializable(typeof(Payload))]
internal sealed partial class PayloadContext : JsonSerializerContext;

public sealed class HttpClientExtensionsJsonTests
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
                Content = new StringContent("{\"value\":7}", Encoding.UTF8, "application/json"),
            };
        }
    }

    [Fact]
    public async Task GetAsync_uses_the_resolver_of_the_options()
    {
        using var client = new HttpClient(new StubHandler());
        var resolver = new RecordingResolver(PayloadContext.Default);
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) { TypeInfoResolver = resolver };

        var result = await client.GetAsync<Payload>("http://stub/x", options);

        Assert.Equal(7, result!.Value);
        Assert.Contains(typeof(Payload), resolver.Requested);
        Assert.False(options.IsReadOnly);
    }
}
