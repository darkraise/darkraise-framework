using System.Globalization;
using System.Text;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Objects;

namespace Darkraise.Tests.Git;

// git cat-file is the oracle: every object it reports must read back with the same type and bytes.
internal static class CatFileOracle
{
    public static async Task<RepositoryLayout> LayoutAsync(GitTestEnvironment environment, string path)
    {
        var result = await RepositoryLocator.OpenAsync(environment.Runner, path);
        Assert.True(result.Success, result.Message);
        return result.Layout;
    }

    public static async Task<IReadOnlyList<string>> ListAllAsync(GitTestEnvironment environment, string repository)
    {
        var output = await environment.GitAsync(repository, "cat-file", "--batch-all-objects", "--batch-check=%(objectname)");
        return output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
    }

    public static async Task<IReadOnlyDictionary<string, GitObject>> ReadAllAsync(
        GitTestEnvironment environment,
        string repository
    )
    {
        var ids = await ListAllAsync(environment, repository);
        var objects = new Dictionary<string, GitObject>(StringComparer.Ordinal);
        if (ids.Count == 0)
            return objects;

        var input = Encoding.ASCII.GetBytes(string.Join('\n', ids) + "\n");
        var result = await environment.Runner.RunAsync(
            new GitInvocation(repository, ["cat-file", "--batch"]) { StandardInput = input }
        );
        Assert.True(result.Success, result.StandardError);

        var output = result.StandardOutput;
        var position = 0;
        while (position < output.Length)
        {
            var newline = Array.IndexOf(output, (byte)'\n', position);
            var header = Encoding.ASCII.GetString(output, position, newline - position).Split(' ');
            Assert.Equal(3, header.Length);
            var size = int.Parse(header[2], CultureInfo.InvariantCulture);
            var content = output.AsSpan(newline + 1, size).ToArray();
            objects[header[0]] = new GitObject(ParseType(header[1]), content);
            position = newline + 1 + size + 1;
        }

        Assert.Equal(ids.Count, objects.Count);
        return objects;
    }

    // read returns null for an object it cannot find.
    public static async Task<int> AssertMatchesGitAsync(
        GitTestEnvironment environment,
        string repository,
        Func<string, GitObject?> read
    )
    {
        var expected = await ReadAllAsync(environment, repository);
        foreach (var (sha, gitObject) in expected)
        {
            var actual = read(sha);
            Assert.True(actual is not null, $"{sha} was not found");
            Assert.Equal(gitObject.Type, actual.Type);
            Assert.True(gitObject.Content.Span.SequenceEqual(actual.Content.Span), $"{sha} content differs from git");
        }
        return expected.Count;
    }

    public static GitObjectType ParseType(string name) =>
        name switch
        {
            "commit" => GitObjectType.Commit,
            "tree" => GitObjectType.Tree,
            "blob" => GitObjectType.Blob,
            "tag" => GitObjectType.Tag,
            _ => throw new InvalidOperationException($"Unexpected object type '{name}'."),
        };
}
