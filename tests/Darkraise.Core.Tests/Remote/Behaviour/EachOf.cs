using Darkraise.Remote;

namespace Darkraise.Tests.Remote.Behaviour;

// One check for each of several things, each over a login of its own. Every one gets its turn, and the test fails with all that
// went wrong.
internal static class EachOf
{
    public static async Task CheckAsync<T>(IEnumerable<T> items, Func<T, Task> check)
    {
        var failures = new List<string>();
        foreach (T item in items)
        {
            try
            {
                await check(item);
            }
            catch (Exception e) when (e is RemoteException or AssertionFailedException)
            {
                failures.Add($"{item}: {e.Message}");
            }
        }

        Assert.True(failures.Count == 0, string.Join('\n', failures));
    }
}
