using System.Net;
using Darkraise.Api;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Xunit;

namespace Darkraise.Tests.Api;

public sealed class SwaggerDefaultTests
{
    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public async Task Swagger_is_not_mapped_outside_Development_by_default(string environment)
    {
        var (document, page, health) = await StatusesAsync(environment, null);

        Assert.Equal(HttpStatusCode.NotFound, document);
        Assert.Equal(HttpStatusCode.NotFound, page);
        Assert.Equal(HttpStatusCode.OK, health);
    }

    [Theory]
    [InlineData("Development", null, true)]
    [InlineData("Production", true, true)]
    [InlineData("Development", false, false)]
    public async Task Swagger_follows_the_environment_or_the_explicit_choice(string environment, bool? choice, bool mapped)
    {
        var (document, page, health) = await StatusesAsync(environment, choice);

        var expected = mapped ? HttpStatusCode.OK : HttpStatusCode.NotFound;
        Assert.Equal(expected, document);
        Assert.Equal(expected, page);
        Assert.Equal(HttpStatusCode.OK, health);
    }

    private static async Task<(HttpStatusCode Document, HttpStatusCode Page, HttpStatusCode Health)> StatusesAsync(
        string environment,
        bool? swagger
    )
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var builder = DarkraiseApi
            .CreateBuilder(new WebApplicationOptions { EnvironmentName = environment })
            .WithoutHttpsRedirection();
        if (swagger is { } choice)
            builder.WithSwagger(choice);
        builder.Builder.WebHost.UseUrls("http://127.0.0.1:0");

        var app = builder.Build();
        await using (app)
        {
            await app.StartAsync(cancellationToken);
            try
            {
                using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
                return (
                    await StatusAsync(client, "/swagger/v1/swagger.json", cancellationToken),
                    await StatusAsync(client, "/swagger/index.html", cancellationToken),
                    await StatusAsync(client, "/health", cancellationToken)
                );
            }
            finally
            {
                await app.StopAsync(cancellationToken);
            }
        }
    }

    private static async Task<HttpStatusCode> StatusAsync(HttpClient client, string path, CancellationToken cancellationToken)
    {
        using var response = await client.GetAsync(path, cancellationToken);
        return response.StatusCode;
    }
}
