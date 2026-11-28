using System.Diagnostics.CodeAnalysis;
using System.Reflection;

namespace Darkraise.Data.AotSpike;

public sealed class Product
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public decimal Balance { get; set; }
}

public sealed class Supplier
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public double Score { get; set; }
}

/// <summary>Named by nothing but its set property's declaration.</summary>
public sealed class Warehouse
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public long Visits { get; set; }
}

public abstract class SpikeSetBase
{
    public abstract Type EntityType { get; }

    public abstract int BinderCount { get; }
}

public sealed class SpikeSet<[DynamicallyAccessedMembers(EntityShapeBuilder.EntityMembers)] T> : SpikeSetBase
    where T : class
{
    private EntityShape<T>? _shape;

    public override Type EntityType => typeof(T);

    public EntityShape<T> Shape => _shape ??= EntityShapeBuilder.Build<T>(new EnumRegistry());

    public override int BinderCount => Shape.Binders.Length;
}

public abstract class SpikeOptions
{
    public abstract void InitializeSets(SpikeContext context);
}

/// <summary>Finds a context's sets from its properties: the context type is known statically only here.</summary>
public sealed class SpikeOptions<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TContext> : SpikeOptions
    where TContext : SpikeContext
{
    public override void InitializeSets(SpikeContext context)
    {
        foreach (var property in typeof(TContext).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!property.PropertyType.IsGenericType || property.PropertyType.GetGenericTypeDefinition() != typeof(SpikeSet<>))
            {
                continue;
            }

            string how;
            try
            {
                // An expression-bodied property runs the application's own Set<T>() call, which names T statically.
                var set = (SpikeSetBase?)property.GetValue(context);
                how = "getter";
                if (set is null)
                {
                    set = context.CreateSet(property.PropertyType);
                    property.SetValue(context, set);
                    how = "created from the property type";
                }

                how += $", {set.EntityType.Name} with {set.BinderCount} binders";
            }
            catch (Exception exception)
            {
                var inner = exception is TargetInvocationException { InnerException: { } cause } ? cause : exception;
                how = $"{inner.GetType().Name}: {inner.Message}";
            }

            context.Discovery.Add($"{property.Name}: {how}");
        }
    }
}

public abstract class SpikeContext
{
    private readonly Dictionary<Type, SpikeSetBase> _sets = [];

    protected SpikeContext(SpikeOptions options) => options.InitializeSets(this);

    public List<string> Discovery { get; } = [];

    public SpikeSet<T> Set<[DynamicallyAccessedMembers(EntityShapeBuilder.EntityMembers)] T>()
        where T : class
    {
        if (!_sets.TryGetValue(typeof(T), out var set))
        {
            set = new SpikeSet<T>();
            _sets[typeof(T)] = set;
        }

        return (SpikeSet<T>)set;
    }

    [UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "Probe: can a set be created from its property's type?")]
    internal SpikeSetBase CreateSet(Type setType)
    {
        var set = (SpikeSetBase)Activator.CreateInstance(setType)!;
        _sets[set.EntityType] = set;
        return set;
    }
}

public sealed class GetterContext(SpikeOptions<GetterContext> options) : SpikeContext(options)
{
    public SpikeSet<Product> Products => Set<Product>();
}

public sealed class AutoContext(SpikeOptions<AutoContext> options) : SpikeContext(options)
{
    public SpikeSet<Supplier> Suppliers { get; set; } = null!;

    public SpikeSet<Warehouse> Warehouses { get; set; } = null!;
}
