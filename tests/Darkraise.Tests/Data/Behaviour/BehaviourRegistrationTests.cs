using System.Reflection;
using Darkraise.Data.Testing;
using Xunit;

namespace Darkraise.Tests.Data.Behaviour;

public sealed class BehaviourRegistrationTests
{
    [Fact]
    public void The_suite_lists_every_behaviour_test_once()
    {
        MethodInfo[] methods = [.. BehaviourRegistration.BehaviourMethods(typeof(BehaviourSuite).Assembly)];

        Assert.NotEmpty(methods);
        Assert.Empty(BehaviourRegistration.Problems(methods, BehaviourSuite.All));
    }

    [Fact]
    public void The_skeleton_suite_holds_only_the_opening_exchange_for_every_provider()
    {
        MethodInfo[] methods = [.. BehaviourRegistration.BehaviourMethods(typeof(BehaviourSuite).Assembly)];

        Assert.Equal(["Server_answers_its_opening_exchange"], methods.Select(method => method.Name));
        BehaviourTest only = Assert.Single(BehaviourSuite.All);
        Assert.Equal("Server_answers_its_opening_exchange", only.Name);
        Assert.Empty(only.Providers);
    }

    [Fact]
    public void The_guard_reports_missing_repeated_and_same_named_tests()
    {
        MethodInfo aFirst = Method(A.First);
        MethodInfo aSecond = Method(A.Second);
        MethodInfo bFirst = Method(B.First);

        Assert.Equal(
            ["Second is not in BehaviourSuite.All"],
            BehaviourRegistration.Problems([aFirst, aSecond], [BehaviourSuite.Test(A.First)])
        );
        Assert.Equal(
            ["First is listed 2 times in BehaviourSuite.All"],
            BehaviourRegistration.Problems([aFirst], [BehaviourSuite.Test(A.First), BehaviourSuite.Test(A.First)])
        );
        Assert.Equal(
            ["the name First is shared by 2 behaviour tests"],
            BehaviourRegistration.Problems([aFirst, bFirst], [BehaviourSuite.Test(A.First), BehaviourSuite.Test(B.First)])
        );
    }

    private static MethodInfo Method(Func<DatabaseServer, CancellationToken, Task> method) => method.Method;

    private static class A
    {
        public static Task First(DatabaseServer server, CancellationToken cancellation) => Task.CompletedTask;

        public static Task Second(DatabaseServer server, CancellationToken cancellation) => Task.CompletedTask;
    }

    private static class B
    {
        public static Task First(DatabaseServer server, CancellationToken cancellation) => Task.CompletedTask;
    }
}
