using System.Reflection;
using Darkraise.Testing.Platform;
using Darkraise.Testing.Running;

namespace Darkraise.Tests.Testing.Platform;

public sealed class RunSessionTests
{
    [Fact]
    public async Task The_runner_gets_every_public_option_of_the_request()
    {
        PropertyInfo[] properties =
        [
            .. typeof(TestRunOptions)
                .GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(property => property.Name != nameof(TestRunOptions.Observer)),
        ];
        TestRunOptions requested = new();
        foreach (PropertyInfo property in properties)
            property.SetValue(requested, Distinct(property));
        TestRunOptions? received = null;
        RunSession session = new(
            (selected, options, _, _, _, _) =>
            {
                received = options;
                return Task.FromResult(new TestRunSummary(0, 0, 0, selected.Count, [], EndedEarly: false, WriteFailed: false));
            }
        );

        await session.RunAsync(
            [],
            requested,
            new NodePublisher(_ => Task.CompletedTask),
            TextWriter.Null,
            CancellationToken.None
        );

        Assert.NotNull(received);
        Assert.NotNull(received.Observer);
        Assert.All(properties, property => Assert.Equal(property.GetValue(requested), property.GetValue(received)));
    }

    private static object Distinct(PropertyInfo property) =>
        property.PropertyType switch
        {
            Type type when type == typeof(int) => 3,
            Type type when type == typeof(bool) => true,
            Type type when type == typeof(TimeSpan) => TimeSpan.FromSeconds(7),
            Type type when type == typeof(string) => "requested " + property.Name,
            _ => throw new InvalidOperationException(
                $"TestRunOptions.{property.Name} is a {property.PropertyType}; give it a distinct value here"
            ),
        };
}
