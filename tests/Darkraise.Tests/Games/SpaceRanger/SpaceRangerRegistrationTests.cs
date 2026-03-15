using Darkraise.DependencyInjection;
using Darkraise.Games.SpaceRanger;
using Darkraise.Games.SpaceRanger.Services;

namespace Darkraise.Tests.Games.SpaceRanger;

public sealed class SpaceRangerRegistrationTests
{
    [Fact]
    public void AddSpaceRanger_RegistersAllServices()
    {
        var container = new ServiceContainer();
        container.AddSpaceRanger();

        Assert.NotNull(container.GetService(typeof(IModScanner)));
        Assert.NotNull(container.GetService(typeof(IDatFileService)));
        Assert.NotNull(container.GetService(typeof(IModComparator)));
        Assert.NotNull(container.GetService(typeof(IModExporter)));
        Assert.NotNull(container.GetService(typeof(ISpaceRangerService)));
        Assert.NotNull(container.GetService(typeof(SpaceRangerService)));
    }

    [Fact]
    public void AddSpaceRanger_SpaceRangerServiceIsFacade()
    {
        var container = new ServiceContainer();
        container.AddSpaceRanger();

        var facade = container.GetRequiredService<ISpaceRangerService>();
        Assert.IsType<SpaceRangerService>(facade);
    }

    [Fact]
    public void AddSpaceRanger_ConcreteAndInterfaceResolveToSame()
    {
        var container = new ServiceContainer();
        container.AddSpaceRanger();

        var byInterface = container.GetRequiredService<ISpaceRangerService>();
        var byConcrete = container.GetRequiredService<SpaceRangerService>();

        Assert.Same(byInterface, byConcrete);
    }

    [Fact]
    public void AddModScanner_RegistersOnlyScanner()
    {
        var container = new ServiceContainer();
        container.AddModScanner();

        Assert.NotNull(container.GetService(typeof(IModScanner)));
        Assert.Null(container.GetService(typeof(IDatFileService)));
        Assert.Null(container.GetService(typeof(ISpaceRangerService)));
    }

    [Fact]
    public void AddDatFileService_RegistersOnlyDatFileService()
    {
        var container = new ServiceContainer();
        container.AddDatFileService();

        Assert.NotNull(container.GetService(typeof(IDatFileService)));
        Assert.Null(container.GetService(typeof(IModScanner)));
        Assert.Null(container.GetService(typeof(ISpaceRangerService)));
    }

    [Fact]
    public void AddSpaceRanger_ReturnsRegistryForChaining()
    {
        var container = new ServiceContainer();
        var result = container.AddSpaceRanger();
        Assert.Same(container, result);
    }

    [Fact]
    public void AddModScanner_ReturnsRegistryForChaining()
    {
        var container = new ServiceContainer();
        var result = container.AddModScanner();
        Assert.Same(container, result);
    }

    [Fact]
    public void AddDatFileService_ReturnsRegistryForChaining()
    {
        var container = new ServiceContainer();
        var result = container.AddDatFileService();
        Assert.Same(container, result);
    }
}
