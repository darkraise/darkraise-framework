using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Darkraise.Net.Http;
using Darkraise.Telegram;

namespace Darkraise.AotTests.Modules;

internal sealed class NetListed
{
    public int Value { get; set; }
}

internal sealed class NetUnlisted
{
    public int Value { get; set; }
}

[JsonSerializable(typeof(NetListed))]
internal sealed partial class NetChecksContext : JsonSerializerContext;

internal static class NetChecks
{
    internal static void Register(List<Check> checks)
    {
        checks.Add(new("Net/Http", "RestClient round-trips a body and a response through a context", RoundTrip));
        checks.Add(new("Net/Http", "Unlisted response type follows the runtime", Unlisted));
        checks.Add(new("Net/Http", "RestClient without a resolver completes a non-generic request", NonGeneric));
        checks.Add(new("Net/Http", "TelegramBotClient constructs", Telegram));
    }

    private static RestClient Client(RestClientOptions options, Stub stub)
    {
        options.BaseUrl = new Uri("http://stub/");
        return new RestClient(options, TimeProvider.System, stub);
    }

    private static void RoundTrip(CheckContext context)
    {
        var stub = new Stub();
        using var client = Client(new RestClientOptions { TypeInfoResolver = NetChecksContext.Default }, stub);
        var response = client
            .Post("x")
            .WithJsonBody(new NetListed { Value = 3 })
            .ExecuteAsync<NetListed>()
            .GetAwaiter()
            .GetResult();

        context.Require(stub.Body?.Contains('3', StringComparison.Ordinal) == true, $"the stub saw body '{stub.Body}'");
        context.Require(response.Data?.Value == 4, $"response value {response.Data?.Value}, expected 4");
    }

    private static void Unlisted(CheckContext context)
    {
        using var client = Client(new RestClientOptions { TypeInfoResolver = NetChecksContext.Default }, new Stub());
        if (JsonSerializer.IsReflectionEnabledByDefault)
        {
            var response = client.Get("x").ExecuteAsync<NetUnlisted>().GetAwaiter().GetResult();
            context.Require(response.Data?.Value == 4, $"response value {response.Data?.Value}, expected 4");
            return;
        }

        try
        {
            client.Get("x").ExecuteAsync<NetUnlisted>().GetAwaiter().GetResult();
            context.Require(false, "an unlisted response type did not throw");
        }
        catch (NotSupportedException ex)
        {
            context.Require(
                ex.Message.Contains(nameof(NetUnlisted), StringComparison.Ordinal),
                $"message lacks the type: {ex.Message}"
            );
        }
    }

    private static void NonGeneric(CheckContext context)
    {
        using var client = Client(new RestClientOptions(), new Stub());
        var response = client.Get("x").ExecuteAsync().GetAwaiter().GetResult();
        context.Require(response.StatusCode == HttpStatusCode.OK, $"status {response.StatusCode}, expected OK");
    }

    private static void Telegram(CheckContext context)
    {
        using var client = new TelegramBotClient("123456:check-token");
        context.Require(client is not null, "TelegramBotClient did not construct");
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
                Content = new StringContent("{\"value\":4}", Encoding.UTF8, "application/json"),
            };
        }
    }
}
