using System.Net;
using Darkraise.Api;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Xunit;

namespace Darkraise.Tests.Api;

public sealed class NetMailingApiDefectsAcceptanceTests
{
    private const string Document = "/swagger/v1/swagger.json";
    private const string Page = "/swagger/index.html";
    private const string Health = "/health";

    private static async Task<Dictionary<string, HttpStatusCode>> StatusesAsync(string environment, bool? swagger)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var builder = DarkraiseApi
            .CreateBuilder(new WebApplicationOptions { EnvironmentName = environment })
            .WithoutHttpsRedirection();
        if (swagger is { } enabled)
            builder.WithSwagger(enabled);
        builder.Builder.WebHost.UseUrls("http://127.0.0.1:0");

        var app = builder.Build();
        await using (app)
        {
            await app.StartAsync(cancellationToken);
            try
            {
                using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
                var statuses = new Dictionary<string, HttpStatusCode>();
                foreach (var path in new[] { Document, Page, Health })
                {
                    using var response = await client.GetAsync(path, cancellationToken);
                    statuses[path] = response.StatusCode;
                }

                return statuses;
            }
            finally
            {
                await app.StopAsync(cancellationToken);
            }
        }
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public async Task a31_Swagger_is_not_served_outside_Development_by_default(string environment)
    {
        var statuses = await StatusesAsync(environment, null);

        Assert.Equal(HttpStatusCode.NotFound, statuses[Document]);
        Assert.Equal(HttpStatusCode.NotFound, statuses[Page]);
    }

    [Theory]
    [InlineData("Development", null, HttpStatusCode.OK)]
    [InlineData("Production", true, HttpStatusCode.OK)]
    [InlineData("Development", false, HttpStatusCode.NotFound)]
    public async Task a32_Swagger_follows_the_environment_or_the_explicit_choice(
        string environment,
        bool? choice,
        HttpStatusCode expected
    )
    {
        var statuses = await StatusesAsync(environment, choice);

        Assert.Equal(expected, statuses[Document]);
        Assert.Equal(expected, statuses[Page]);
        Assert.Equal(HttpStatusCode.OK, statuses[Health]);
    }

    [Theory]
    [InlineData("Production", null)]
    [InlineData("Staging", null)]
    public async Task a32_the_health_check_answers_200_in_every_case(string environment, bool? choice)
    {
        var statuses = await StatusesAsync(environment, choice);

        Assert.Equal(HttpStatusCode.OK, statuses[Health]);
    }
}
