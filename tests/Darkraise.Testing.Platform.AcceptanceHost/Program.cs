using Darkraise.Testing.Platform;
using Darkraise.Testing.Running;

// Twelve groups of four hand-built cases: groups 0 to 5 share one resource, groups 6 to 8 another, groups 9 to 11 have none.
List<TestCase> cases = [];
for (int group = 0; group < 12; group++)
{
    string[] resources =
        group < 6 ? ["collection-one"]
        : group < 9 ? ["collection-two"]
        : [];
    for (int test = 0; test < 4; test++)
    {
        cases.Add(
            new TestCase
            {
                Id = $"Shards.Group{group:00}.Test{test}",
                Group = $"Shards.Group{group:00}",
                Resources = resources,
                Body = _ => default,
            }
        );
    }
}

return await DarkraisePlatform.RunAsync(args, cases);
