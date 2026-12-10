using System.Net;
using Darkraise.Net.Http;
using Darkraise.Net.Http.Retry;

namespace Darkraise.Tests.Net.Http.Retry;

public class RetryPolicyTests
{
    [Fact]
    public async Task Execute_SuccessOnFirstTry_ReturnsImmediately()
    {
        var policy = new RetryPolicy(new RetryOptions { MaxRetries = 3 });
        var attempts = 0;

        var response = await policy.ExecuteAsync(
            new RestRequest(HttpMethod.Get, "/"),
            () =>
            {
                attempts++;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
            }
        );

        Assert.Equal(1, attempts);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Execute_FailsThenSucceeds_Retries()
    {
        var policy = new RetryPolicy(
            new RetryOptions
            {
                MaxRetries = 3,
                BaseDelay = TimeSpan.FromMilliseconds(10),
                Strategy = BackoffStrategy.Fixed,
            }
        );
        var attempts = 0;

        var response = await policy.ExecuteAsync(
            new RestRequest(HttpMethod.Get, "/"),
            () =>
            {
                attempts++;
                return Task.FromResult(
                    new HttpResponseMessage(attempts < 3 ? HttpStatusCode.InternalServerError : HttpStatusCode.OK)
                );
            }
        );

        Assert.Equal(3, attempts);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Execute_AllFail_ReturnsLastResponse()
    {
        var policy = new RetryPolicy(
            new RetryOptions
            {
                MaxRetries = 2,
                BaseDelay = TimeSpan.FromMilliseconds(10),
                Strategy = BackoffStrategy.Fixed,
            }
        );
        var attempts = 0;

        var response = await policy.ExecuteAsync(
            new RestRequest(HttpMethod.Get, "/"),
            () =>
            {
                attempts++;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
            }
        );

        Assert.Equal(3, attempts); // 1 initial + 2 retries
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    [Fact]
    public async Task Execute_HttpException_Retries()
    {
        var policy = new RetryPolicy(new RetryOptions { MaxRetries = 1, BaseDelay = TimeSpan.FromMilliseconds(10) });
        var attempts = 0;

        var response = await policy.ExecuteAsync(
            new RestRequest(HttpMethod.Get, "/"),
            () =>
            {
                attempts++;
                if (attempts == 1)
                    throw new HttpRequestException("Connection refused");
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
            }
        );

        Assert.Equal(2, attempts);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Execute_NonRetryableStatus_DoesNotRetry()
    {
        var policy = new RetryPolicy(new RetryOptions { MaxRetries = 3 });
        var attempts = 0;

        var response = await policy.ExecuteAsync(
            new RestRequest(HttpMethod.Get, "/"),
            () =>
            {
                attempts++;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest)); // 400 is not retryable
            }
        );

        Assert.Equal(1, attempts);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Execute_CustomShouldRetry()
    {
        var policy = new RetryPolicy(
            new RetryOptions
            {
                MaxRetries = 2,
                BaseDelay = TimeSpan.FromMilliseconds(10),
                ShouldRetry = r => r.StatusCode == HttpStatusCode.BadRequest,
            }
        );
        var attempts = 0;

        var response = await policy.ExecuteAsync(
            new RestRequest(HttpMethod.Get, "/"),
            () =>
            {
                attempts++;
                return Task.FromResult(new HttpResponseMessage(attempts < 3 ? HttpStatusCode.BadRequest : HttpStatusCode.OK));
            }
        );

        Assert.Equal(3, attempts);
    }

    [Fact]
    public void DefaultOptions_HasCorrectValues()
    {
        var options = RetryOptions.Default;

        Assert.Equal(3, options.MaxRetries);
        Assert.Equal(TimeSpan.FromSeconds(1), options.BaseDelay);
        Assert.Equal(TimeSpan.FromSeconds(30), options.MaxDelay);
        Assert.Equal(BackoffStrategy.Exponential, options.Strategy);
        Assert.Null(options.ShouldRetry);
    }
}
