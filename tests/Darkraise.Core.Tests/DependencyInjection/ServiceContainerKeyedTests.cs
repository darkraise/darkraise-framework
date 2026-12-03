using Darkraise.DependencyInjection;

namespace Darkraise.Tests.DependencyInjection;

// Test service types
public interface IGreeter
{
    string Greet();
}

public class FormalGreeter : IGreeter
{
    public string Greet() => "Good day";
}

public class CasualGreeter : IGreeter
{
    public string Greet() => "Hey";
}

public class DefaultGreeter : IGreeter
{
    public string Greet() => "Hello";
}

public class DisposableGreeter : IGreeter, IDisposable
{
    public bool Disposed { get; private set; }

    public string Greet() => "Hi";

    public void Dispose()
    {
        Disposed = true;
        GC.SuppressFinalize(this);
    }
}

public class ServiceContainerKeyedTests : IDisposable
{
    private readonly ServiceContainer _container = new();

    public void Dispose()
    {
        _container.Dispose();
        GC.SuppressFinalize(this);
    }

    #region Registration

    [Fact]
    public void AddKeyedSingleton_ByType_Resolves()
    {
        _container.AddKeyedSingleton<IGreeter, FormalGreeter>("formal");

        var greeter = _container.GetRequiredKeyedService<IGreeter>("formal");

        Assert.IsType<FormalGreeter>(greeter);
    }

    [Fact]
    public void AddKeyedSingleton_ByFactory_Resolves()
    {
        _container.AddKeyedSingleton<IGreeter>("formal", _ => new FormalGreeter());

        var greeter = _container.GetRequiredKeyedService<IGreeter>("formal");

        Assert.IsType<FormalGreeter>(greeter);
    }

    [Fact]
    public void AddKeyedSingleton_ByInstance_Resolves()
    {
        var instance = new FormalGreeter();
        _container.AddKeyedSingleton<IGreeter>("formal", instance);

        var greeter = _container.GetRequiredKeyedService<IGreeter>("formal");

        Assert.Same(instance, greeter);
    }

    [Fact]
    public void AddKeyedTransient_ByType_Resolves()
    {
        _container.AddKeyedTransient<IGreeter, FormalGreeter>("formal");

        var greeter = _container.GetRequiredKeyedService<IGreeter>("formal");

        Assert.IsType<FormalGreeter>(greeter);
    }

    [Fact]
    public void AddKeyedTransient_ByFactory_Resolves()
    {
        _container.AddKeyedTransient<IGreeter>("formal", _ => new FormalGreeter());

        var greeter = _container.GetRequiredKeyedService<IGreeter>("formal");

        Assert.IsType<FormalGreeter>(greeter);
    }

    [Fact]
    public void AddKeyedScoped_ByType_Resolves()
    {
        _container.AddKeyedScoped<IGreeter, FormalGreeter>("formal");

        using var scope = _container.CreateScope();
        var greeter = scope.Resolver.GetRequiredKeyedService<IGreeter>("formal");

        Assert.IsType<FormalGreeter>(greeter);
    }

    [Fact]
    public void AddKeyedScoped_ByFactory_Resolves()
    {
        _container.AddKeyedScoped<IGreeter>("formal", _ => new FormalGreeter());

        using var scope = _container.CreateScope();
        var greeter = scope.Resolver.GetRequiredKeyedService<IGreeter>("formal");

        Assert.IsType<FormalGreeter>(greeter);
    }

    #endregion

    #region Multiple keys for same type

    [Fact]
    public void DifferentKeys_ReturnDifferentImplementations()
    {
        _container.AddKeyedSingleton<IGreeter, FormalGreeter>("formal");
        _container.AddKeyedSingleton<IGreeter, CasualGreeter>("casual");

        var formal = _container.GetRequiredKeyedService<IGreeter>("formal");
        var casual = _container.GetRequiredKeyedService<IGreeter>("casual");

        Assert.IsType<FormalGreeter>(formal);
        Assert.IsType<CasualGreeter>(casual);
    }

    [Fact]
    public void KeyedAndNonKeyed_AreIndependent()
    {
        _container.AddSingleton<IGreeter, DefaultGreeter>();
        _container.AddKeyedSingleton<IGreeter, FormalGreeter>("formal");

        var defaultGreeter = _container.GetRequiredService<IGreeter>();
        var formalGreeter = _container.GetRequiredKeyedService<IGreeter>("formal");

        Assert.IsType<DefaultGreeter>(defaultGreeter);
        Assert.IsType<FormalGreeter>(formalGreeter);
    }

    [Fact]
    public void NonKeyed_DoesNotResolveKeyed()
    {
        _container.AddKeyedSingleton<IGreeter, FormalGreeter>("formal");

        var result = _container.GetService<IGreeter>();

        Assert.Null(result);
    }

    [Fact]
    public void Keyed_DoesNotResolveNonKeyed()
    {
        _container.AddSingleton<IGreeter, DefaultGreeter>();

        var result = _container.GetKeyedService<IGreeter>("formal");

        Assert.Null(result);
    }

    #endregion

    #region IsRegistered

    [Fact]
    public void IsRegistered_WithKey_ReturnsTrue_WhenRegistered()
    {
        _container.AddKeyedSingleton<IGreeter, FormalGreeter>("formal");

        Assert.True(_container.IsRegistered("formal", typeof(IGreeter)));
    }

    [Fact]
    public void IsRegistered_WithKey_ReturnsFalse_WhenNotRegistered()
    {
        Assert.False(_container.IsRegistered("formal", typeof(IGreeter)));
    }

    [Fact]
    public void IsRegistered_WithKey_ReturnsFalse_ForNonKeyedRegistration()
    {
        _container.AddSingleton<IGreeter, DefaultGreeter>();

        Assert.False(_container.IsRegistered("formal", typeof(IGreeter)));
    }

    [Fact]
    public void IsRegistered_WithoutKey_ReturnsFalse_ForKeyedRegistration()
    {
        _container.AddKeyedSingleton<IGreeter, FormalGreeter>("formal");

        Assert.False(_container.IsRegistered(typeof(IGreeter)));
    }

    #endregion

    #region Resolution failure

    [Fact]
    public void GetKeyedService_ReturnsNull_WhenNotRegistered()
    {
        var result = _container.GetKeyedService<IGreeter>("nonexistent");

        Assert.Null(result);
    }

    [Fact]
    public void GetRequiredKeyedService_Throws_WhenNotRegistered()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => _container.GetRequiredKeyedService<IGreeter>("nonexistent"));

        Assert.Contains("IGreeter", ex.Message);
        Assert.Contains("nonexistent", ex.Message);
    }

    #endregion

    #region Singleton lifetime

    [Fact]
    public void KeyedSingleton_ReturnsSameInstance()
    {
        _container.AddKeyedSingleton<IGreeter, FormalGreeter>("formal");

        var first = _container.GetRequiredKeyedService<IGreeter>("formal");
        var second = _container.GetRequiredKeyedService<IGreeter>("formal");

        Assert.Same(first, second);
    }

    [Fact]
    public void KeyedSingleton_DifferentKeys_ReturnDifferentInstances()
    {
        _container.AddKeyedSingleton<IGreeter, FormalGreeter>("a");
        _container.AddKeyedSingleton<IGreeter, FormalGreeter>("b");

        var a = _container.GetRequiredKeyedService<IGreeter>("a");
        var b = _container.GetRequiredKeyedService<IGreeter>("b");

        Assert.NotSame(a, b);
    }

    #endregion

    #region Transient lifetime

    [Fact]
    public void KeyedTransient_ReturnsNewInstanceEachTime()
    {
        _container.AddKeyedTransient<IGreeter, FormalGreeter>("formal");

        var first = _container.GetRequiredKeyedService<IGreeter>("formal");
        var second = _container.GetRequiredKeyedService<IGreeter>("formal");

        Assert.NotSame(first, second);
    }

    #endregion

    #region Scoped lifetime

    [Fact]
    public void KeyedScoped_ReturnsSameInstanceWithinScope()
    {
        _container.AddKeyedScoped<IGreeter, FormalGreeter>("formal");

        using var scope = _container.CreateScope();
        var first = scope.Resolver.GetRequiredKeyedService<IGreeter>("formal");
        var second = scope.Resolver.GetRequiredKeyedService<IGreeter>("formal");

        Assert.Same(first, second);
    }

    [Fact]
    public void KeyedScoped_ReturnsDifferentInstancesAcrossScopes()
    {
        _container.AddKeyedScoped<IGreeter, FormalGreeter>("formal");

        using var scope1 = _container.CreateScope();
        using var scope2 = _container.CreateScope();
        var first = scope1.Resolver.GetRequiredKeyedService<IGreeter>("formal");
        var second = scope2.Resolver.GetRequiredKeyedService<IGreeter>("formal");

        Assert.NotSame(first, second);
    }

    [Fact]
    public void KeyedScoped_ThrowsFromRootContainer()
    {
        _container.AddKeyedScoped<IGreeter, FormalGreeter>("formal");

        Assert.Throws<InvalidOperationException>(() => _container.GetRequiredKeyedService<IGreeter>("formal"));
    }

    [Fact]
    public void KeyedScoped_DifferentKeys_ReturnDifferentInstances()
    {
        _container.AddKeyedScoped<IGreeter, FormalGreeter>("a");
        _container.AddKeyedScoped<IGreeter, FormalGreeter>("b");

        using var scope = _container.CreateScope();
        var a = scope.Resolver.GetRequiredKeyedService<IGreeter>("a");
        var b = scope.Resolver.GetRequiredKeyedService<IGreeter>("b");

        Assert.NotSame(a, b);
    }

    #endregion

    #region TryAddKeyed

    [Fact]
    public void TryAddKeyed_RegistersWhenNotPresent()
    {
        _container.TryAddKeyed<IGreeter, FormalGreeter>("formal", ServiceLifetime.Singleton);

        var greeter = _container.GetRequiredKeyedService<IGreeter>("formal");

        Assert.IsType<FormalGreeter>(greeter);
    }

    [Fact]
    public void TryAddKeyed_SkipsWhenAlreadyRegistered()
    {
        _container.AddKeyedSingleton<IGreeter, FormalGreeter>("formal");
        _container.TryAddKeyed<IGreeter, CasualGreeter>("formal", ServiceLifetime.Singleton);

        var greeter = _container.GetRequiredKeyedService<IGreeter>("formal");

        Assert.IsType<FormalGreeter>(greeter);
    }

    #endregion

    #region Re-registration

    [Fact]
    public void ReRegister_WithSameKey_ReplacesRegistration()
    {
        _container.AddKeyedSingleton<IGreeter, FormalGreeter>("formal");
        _container.AddKeyedSingleton<IGreeter, CasualGreeter>("formal");

        var greeter = _container.GetRequiredKeyedService<IGreeter>("formal");

        Assert.IsType<CasualGreeter>(greeter);
    }

    #endregion

    #region Disposal

    [Fact]
    public void KeyedSingleton_ByFactory_DisposedWithContainer()
    {
        DisposableGreeter? greeter = null;
        var container = new ServiceContainer();
        container.AddKeyedSingleton<IGreeter>(
            "formal",
            _ =>
            {
                greeter = new DisposableGreeter();
                return greeter;
            }
        );

        // Trigger creation
        container.GetRequiredKeyedService<IGreeter>("formal");
        Assert.NotNull(greeter);
        Assert.False(greeter.Disposed);

        container.Dispose();

        Assert.True(greeter.Disposed);
    }

    [Fact]
    public void KeyedScoped_DisposedWithScope()
    {
        _container.AddKeyedScoped<IGreeter>("formal", _ => new DisposableGreeter());

        DisposableGreeter resolved;
        using (var scope = _container.CreateScope())
        {
            resolved = (DisposableGreeter)scope.Resolver.GetRequiredKeyedService<IGreeter>("formal");
            Assert.False(resolved.Disposed);
        }

        Assert.True(resolved.Disposed);
    }

    #endregion

    #region Backward compatibility

    [Fact]
    public void NonKeyed_Registration_StillWorks()
    {
        _container.AddSingleton<IGreeter, DefaultGreeter>();

        var greeter = _container.GetRequiredService<IGreeter>();

        Assert.IsType<DefaultGreeter>(greeter);
    }

    [Fact]
    public void NonKeyed_Transient_StillWorks()
    {
        _container.AddTransient<IGreeter, DefaultGreeter>();

        var first = _container.GetRequiredService<IGreeter>();
        var second = _container.GetRequiredService<IGreeter>();

        Assert.NotSame(first, second);
    }

    [Fact]
    public void NonKeyed_Scoped_StillWorks()
    {
        _container.AddScoped<IGreeter, DefaultGreeter>();

        using var scope = _container.CreateScope();
        var first = scope.Resolver.GetRequiredService<IGreeter>();
        var second = scope.Resolver.GetRequiredService<IGreeter>();

        Assert.Same(first, second);
    }

    [Fact]
    public void NonKeyed_IsRegistered_StillWorks()
    {
        _container.AddSingleton<IGreeter, DefaultGreeter>();

        Assert.True(_container.IsRegistered(typeof(IGreeter)));
    }

    [Fact]
    public void NonKeyed_GetRequiredService_ThrowsWhenNotRegistered()
    {
        Assert.Throws<InvalidOperationException>(() => _container.GetRequiredService<IGreeter>());
    }

    #endregion
}
