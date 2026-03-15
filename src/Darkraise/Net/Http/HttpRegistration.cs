using Darkraise.DependencyInjection;

namespace Darkraise.Net.Http;

public static class HttpRegistration
{
    public static IServiceRegistry AddRestClient(this IServiceRegistry registry, Action<RestClientOptions> configure)
    {
        registry.AddSingleton<IRestClient>(r =>
        {
            var options = new RestClientOptions();
            configure(options);
            return new RestClient(options);
        });
        return registry;
    }

    public static IServiceRegistry AddRestClient(this IServiceRegistry registry, RestClientOptions options)
    {
        registry.AddSingleton<IRestClient>(r => new RestClient(options));
        return registry;
    }

    public static IServiceRegistry AddRestClient(this IServiceRegistry registry)
    {
        registry.AddSingleton<IRestClient>(r => new RestClient());
        return registry;
    }
}
