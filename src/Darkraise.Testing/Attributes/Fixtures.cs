namespace Darkraise.Testing;

/// <summary>Share a fixture between the selected tests of this class.</summary>
public interface IClassFixture<T>
    where T : class;

/// <summary>Mark a collection definition with a fixture shared by its classes.</summary>
public interface ICollectionFixture<T>
    where T : class;

/// <summary>Share one fixture across this assembly's selected tests for the duration of a run.</summary>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class AssemblyFixtureAttribute(Type fixtureType) : Attribute
{
    /// <summary>The fixture to construct.</summary>
    public Type FixtureType { get; } = fixtureType;
}
