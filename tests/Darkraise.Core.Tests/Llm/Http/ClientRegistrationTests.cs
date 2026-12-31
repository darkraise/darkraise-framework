using Darkraise.DependencyInjection;
using Darkraise.Llm;
using Darkraise.Llm.Http;
using Darkraise.Logging;

namespace Darkraise.Tests.Llm.Http;

public sealed class ClientRegistrationTests
{
    [Fact]
    public void One_client_is_all_that_it_can_do_and_is_disposed_once()
    {
        var container = new ServiceContainer();
        Add(container, "a");

        var client = container.GetRequiredService<Client>();

        Assert.Same(client, container.GetRequiredService<IChatClient>());
        Assert.Same(client, container.GetRequiredService<IModelCatalog>());
        Assert.Null(container.GetService<IEmbeddingClient>());
        Assert.Null(container.GetService<ITokenCounter>());
        container.Dispose();
        Assert.Equal(1, client.Disposals);
    }

    [Fact]
    public void Clients_with_a_key_stand_beside_the_one_without()
    {
        using var container = new ServiceContainer();
        Add(container, "a");
        Add(container, "b", key: "local");

        Assert.Equal("a", container.GetRequiredService<IChatClient>().Model);
        Assert.Equal("b", container.GetRequiredKeyedService<IChatClient>("local").Model);
        Assert.Same(
            container.GetRequiredKeyedService<Client>("local"),
            container.GetRequiredKeyedService<IModelCatalog>("local")
        );
        Assert.Null(container.GetKeyedService<IChatClient>("other"));
    }

    [Fact]
    public void Of_two_clients_without_a_key_the_later_one_answers()
    {
        using var container = new ServiceContainer();
        Add(container, "a");
        Add(container, "b");

        Assert.Equal("b", container.GetRequiredService<IChatClient>().Model);
    }

    [Fact]
    public void The_logger_is_that_of_the_options_or_else_one_of_the_factory()
    {
        var own = new RecordingLogger();
        using var container = new ServiceContainer();
        container.AddSingleton<ISimpleLoggerFactory>(new SimpleLoggerFactory());
        Add(container, "a");
        Add(container, "b", own, "own");

        Assert.Contains(nameof(Client), container.GetRequiredService<Client>().Logger?.CategoryName);
        Assert.Same(own, container.GetRequiredKeyedService<Client>("own").Logger);
    }

    private static void Add(IServiceRegistry registry, string model, ISimpleLogger? logger = null, string? key = null) =>
        ClientRegistration.Add<Client, TestOptions>(
            registry,
            options =>
            {
                options.Model = model;
                options.Logger = logger;
            },
            options => new Client(options),
            key
        );

    private sealed class Client(TestOptions options) : IChatClient, IModelCatalog
    {
        public string Provider => "test";

        public string Model => options.Model;

        public ISimpleLogger? Logger => options.Logger;

        public int Disposals { get; private set; }

        public void Dispose() => Disposals++;

        public Task<ChatResponse> CompleteAsync(ChatRequest request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public IAsyncEnumerable<ChatUpdate> StreamAsync(ChatRequest request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<LlmResult<IReadOnlyList<ModelInfo>>> ListModelsAsync(CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
