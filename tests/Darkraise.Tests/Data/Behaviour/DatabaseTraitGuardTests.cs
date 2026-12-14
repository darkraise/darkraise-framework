using System.Reflection;
using Xunit;

namespace Darkraise.Tests.Data.Behaviour;

public sealed class DatabaseTraitGuardTests
{
    [Fact]
    public void A_database_test_outside_the_behaviour_host_is_reported()
    {
        Assert.Equal(
            [$"{typeof(Fixture).FullName}.{nameof(Fixture.Carries_the_trait)}"],
            DatabaseTraitGuard.Outside([typeof(BehaviourSuiteTests), typeof(Fixture)])
        );
        Assert.Equal([typeof(MarkedFixture).FullName!], DatabaseTraitGuard.Outside([typeof(MarkedFixture)]));
    }

    [Fact]
    public void Only_the_behaviour_host_carries_the_database_trait()
    {
        AssertNoDatabaseTraitIn(typeof(DatabaseTraitGuardTests).Assembly);
        Assert.Empty(DatabaseTraitGuard.Outside([typeof(BehaviourSuiteTests)]));
        Assert.Equal(
            2,
            typeof(BehaviourSuiteTests)
                .GetMethods(BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.Instance)
                .Count(method =>
                    method
                        .GetCustomAttributes<TraitAttribute>(inherit: false)
                        .Any(trait => trait.Name == "Category" && trait.Value == "Database")
                )
        );
    }

    internal static void AssertNoDatabaseTraitIn(Assembly assembly)
    {
        Type[] types = [.. assembly.GetTypes().Where(type => type != typeof(Fixture) && type != typeof(MarkedFixture))];
        Assert.Empty(DatabaseTraitGuard.Outside(types));
    }

    private static class Fixture
    {
        [Trait("Category", "Database")]
        public static void Carries_the_trait() { }

        [Trait("Category", "Corpus")]
        public static void Carries_another_trait() { }

        public static void Carries_no_trait() { }
    }

    [Trait("Category", "Database")]
    private static class MarkedFixture { }
}
