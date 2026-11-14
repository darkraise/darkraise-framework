using System.Security.Cryptography;
using System.Text;
using Darkraise.Git.Objects;

namespace Darkraise.Tests.Git;

public sealed class GitObjectTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    [Fact]
    public void ObjectId_round_trips_lower_and_upper_case_hex()
    {
        var hex = "0123456789abcdef0123456789abcdef01234567";

        var id = ObjectId.Parse(hex.ToUpperInvariant());

        Assert.Equal(ObjectId.Length, id.Length);
        Assert.Equal(0x01, id[0]);
        Assert.Equal(hex, ObjectId.ToHex(id));
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("0123456789abcdef0123456789abcdef0123456")]
    [InlineData("zz23456789abcdef0123456789abcdef01234567")]
    public void ObjectId_rejects_anything_but_40_hex_digits(string sha)
    {
        Assert.Throws<ArgumentException>(() => ObjectId.Parse(sha));
    }

    [Fact]
    public void Verify_accepts_git_ids_and_rejects_another_type_or_content()
    {
        // git hash-object of "hello\n"; F0's GitRunnerTests checks the same id.
        var id = ObjectId.Parse("ce013625030ba8dba906f756967f9e9ca394464a");

        ObjectId.Verify(id, GitObjectType.Blob, "hello\n"u8);
        Assert.Throws<InvalidDataException>(() => ObjectId.Verify(id, GitObjectType.Tree, "hello\n"u8));
        Assert.Throws<InvalidDataException>(() => ObjectId.Verify(id, GitObjectType.Blob, "hello!"u8));
    }

    [Fact]
    public void A_reused_hash_verifies_each_object_on_its_own()
    {
        var id = ObjectId.Parse("ce013625030ba8dba906f756967f9e9ca394464a");
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);

        ObjectId.Verify(hash, id, GitObjectType.Blob, "hello\n"u8);
        Assert.Throws<InvalidDataException>(() => ObjectId.Verify(hash, id, GitObjectType.Blob, "hello!"u8));
        ObjectId.Verify(hash, id, GitObjectType.Blob, "hello\n"u8);
    }

    [Fact]
    public void Object_types_use_the_pack_type_numbers()
    {
        Assert.Equal(new[] { 1, 2, 3, 4 }, Enum.GetValues<GitObjectType>().Select(type => (int)type));
    }

    [Fact]
    public async Task The_oracle_reads_types_and_exact_bytes_from_git()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var commit = await _environment.CommitFileAsync(repository, "a.txt", "hello\r\n", "first");
        await _environment.GitAsync(repository, "tag", "-a", "v1", "-m", "tagged");
        var blob = await _environment.GitAsync(repository, "rev-parse", "HEAD:a.txt");
        var tag = await _environment.GitAsync(repository, "rev-parse", "v1");

        var objects = await CatFileOracle.ReadAllAsync(_environment, repository);

        Assert.Equal(4, objects.Count);
        Assert.Equal(GitObjectType.Commit, objects[commit].Type);
        Assert.StartsWith("tree ", Encoding.UTF8.GetString(objects[commit].Content.Span));
        Assert.Equal(GitObjectType.Blob, objects[blob].Type);
        Assert.Equal("hello\r\n"u8.ToArray(), objects[blob].Content.ToArray());
        Assert.Equal(GitObjectType.Tag, objects[tag].Type);
        foreach (var (sha, gitObject) in objects)
            ObjectId.Verify(ObjectId.Parse(sha), gitObject.Type, gitObject.Content.Span);
    }

    public void Dispose() => _environment.Dispose();
}
