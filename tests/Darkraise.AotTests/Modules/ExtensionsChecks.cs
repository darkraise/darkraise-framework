using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Darkraise.Extensions;

namespace Darkraise.AotTests.Modules;

internal sealed class ExtensionsListed
{
    public int Value { get; set; }
}

internal sealed class ExtensionsUnlisted
{
    public int Value { get; set; }
}

[JsonSerializable(typeof(ExtensionsListed))]
internal sealed partial class ExtensionsChecksContext : JsonSerializerContext;

internal static class ExtensionsChecks
{
    internal static void Register(List<Check> checks)
    {
        checks.Add(new("Extensions", "HttpClientExtensions round-trip through a context", RoundTrip));
        checks.Add(new("Extensions", "Unlisted type follows the runtime", Unlisted));
    }

    private static JsonSerializerOptions Options() =>
        new(JsonSerializerDefaults.Web) { TypeInfoResolver = ExtensionsChecksContext.Default };

    private static void RoundTrip(CheckContext context)
    {
        var stub = new Stub();
        using var client = new HttpClient(stub);
        var options = Options();

        var got = client.GetAsync<ExtensionsListed>("http://stub/x", options).GetAwaiter().GetResult();
        context.Require(got?.Value == 7, $"GetAsync value {got?.Value}, expected 7");

        var posted = client
            .PostAsync<ExtensionsListed, ExtensionsListed>("http://stub/x", new ExtensionsListed { Value = 5 }, options)
            .GetAwaiter()
            .GetResult();
        context.Require(posted?.Value == 7, $"PostAsync value {posted?.Value}, expected 7");
        context.Require(stub.Body?.Contains('5', StringComparison.Ordinal) == true, $"the stub saw body '{stub.Body}'");
    }

    private static void Unlisted(CheckContext context)
    {
        using var client = new HttpClient(new Stub());
        if (JsonSerializer.IsReflectionEnabledByDefault)
        {
            var got = client.GetAsync<ExtensionsUnlisted>("http://stub/x", Options()).GetAwaiter().GetResult();
            context.Require(got?.Value == 7, $"GetAsync value {got?.Value}, expected 7");
            return;
        }

        try
        {
            client.GetAsync<ExtensionsUnlisted>("http://stub/x", Options()).GetAwaiter().GetResult();
            context.Require(false, "an unlisted type did not throw");
        }
        catch (NotSupportedException ex)
        {
            context.Require(
                ex.Message.Contains(nameof(ExtensionsUnlisted), StringComparison.Ordinal),
                $"message lacks the type: {ex.Message}"
            );
        }
    }

    private sealed class Stub : HttpMessageHandler
    {
        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            if (request.Content is not null)
                Body = await request.Content.ReadAsStringAsync(cancellationToken);

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"value\":7}", Encoding.UTF8, "application/json"),
            };
        }
    }
}
