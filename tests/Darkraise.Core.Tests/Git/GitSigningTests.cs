using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Signing;

namespace Darkraise.Tests.Git;

public sealed class GitSigningTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private async Task<RepositoryLayout> LayoutAsync(string path)
    {
        var result = await RepositoryLocator.OpenAsync(_environment.Runner, path);
        Assert.True(result.Success, result.Message);
        return result.Layout;
    }

    // Runs Git for Windows' own ssh-keygen, the one git calls for gpg.format=ssh. Returns the public key's path.
    private async Task<string> CreateKeyAsync(string repository, string name)
    {
        var key = Path.Combine(_environment.Root, name);
        await _environment.GitAsync(
            repository,
            "-c",
            "alias.darkraise-keygen=!ssh-keygen -q -t ed25519 -N \"\" -C darkraise -f \"$1\" #",
            "darkraise-keygen",
            key
        );
        return key + ".pub";
    }

    // A repository whose commits are signed with key and verified against allowed signers holding it.
    private async Task<(string Repository, string Key, string Allowed)> SshRepositoryAsync()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var key = await CreateKeyAsync(repository, "key");
        var allowed = Path.Combine(_environment.Root, "allowed signers");
        await File.WriteAllTextAsync(allowed, "test@darkraise.invalid " + await File.ReadAllTextAsync(key));
        await _environment.GitAsync(repository, "config", "gpg.format", "ssh");
        await _environment.GitAsync(repository, "config", "user.signingkey", key);
        await _environment.GitAsync(repository, "config", "gpg.ssh.allowedSignersFile", allowed);
        return (repository, key, allowed);
    }

    [Theory]
    [InlineData('G', SignatureStatus.Good)]
    [InlineData('B', SignatureStatus.Bad)]
    [InlineData('U', SignatureStatus.UnknownValidity)]
    [InlineData('X', SignatureStatus.Expired)]
    [InlineData('Y', SignatureStatus.ExpiredKey)]
    [InlineData('R', SignatureStatus.Revoked)]
    [InlineData('E', SignatureStatus.CannotCheck)]
    [InlineData('N', SignatureStatus.None)]
    public void Every_status_letter_maps_to_a_status(char code, SignatureStatus expected)
    {
        Assert.Equal(expected, GitSigning.MapStatus(code));
    }

    [Fact]
    public void Records_are_read_in_groups_of_four_fields()
    {
        // git 2.53 output for a good SSH signature and a tampered commit (probe, 2026-10-06).
        const string output =
            "f26045b3cae5b45ef2dd1e1c66b1025555f5adcb\0G\0test@darkraise.invalid\0SHA256:k8s0XwUNnAPAbnf7sBxDUAzkrVIHoyDQBMPZSvpQTe8\0"
            + "fe903af49aef4bca2c7a8312ca547ede405a3ec7\0B\0\0\0";

        var signatures = GitSigning.Parse(output);

        Assert.Equal(
            new CommitSignature(
                "f26045b3cae5b45ef2dd1e1c66b1025555f5adcb",
                SignatureStatus.Good,
                "test@darkraise.invalid",
                "SHA256:k8s0XwUNnAPAbnf7sBxDUAzkrVIHoyDQBMPZSvpQTe8"
            ),
            signatures["f26045b3cae5b45ef2dd1e1c66b1025555f5adcb"]
        );
        Assert.Equal(
            new CommitSignature("fe903af49aef4bca2c7a8312ca547ede405a3ec7", SignatureStatus.Bad, null, null),
            signatures["fe903af49aef4bca2c7a8312ca547ede405a3ec7"]
        );
        Assert.Empty(GitSigning.Parse(""));
        Assert.Throws<FormatException>(() => GitSigning.Parse("abc\0G\0\0"));
        Assert.Throws<FormatException>(() => GitSigning.Parse("abc\0Q\0\0\0"));
    }

    [Fact]
    public async Task Ssh_signatures_are_verified_against_the_allowed_signers()
    {
        var (repository, _, _) = await SshRepositoryAsync();
        var stranger = await CreateKeyAsync(repository, "stranger");
        var good = await _environment.CommitFileAsync(repository, "a.txt", "a\n", "good", "-S");
        await _environment.GitAsync(repository, "config", "user.signingkey", stranger);
        var unknown = await _environment.CommitFileAsync(repository, "b.txt", "b\n", "unknown key", "-S");
        var unsigned = await _environment.CommitFileAsync(repository, "c.txt", "c\n", "unsigned");
        // The same signed content under another message: the signature no longer matches.
        var edited = Path.Combine(_environment.Root, "tampered.txt");
        var content = await _environment.GitAsync(repository, "cat-file", "commit", good) + "\n";
        await File.WriteAllTextAsync(edited, content.Replace("\n\ngood\n", "\n\ntampered\n"));
        var tampered = await _environment.GitAsync(repository, "hash-object", "-t", "commit", "-w", edited);
        var layout = await LayoutAsync(repository);

        var signatures = await GitSigning.ReadAsync(_environment.Runner, layout, [good, unknown, unsigned, tampered]);

        Assert.Equal(4, signatures.Count);
        Assert.Equal((SignatureStatus.Good, "test@darkraise.invalid"), (signatures[good].Status, signatures[good].Signer));
        Assert.StartsWith("SHA256:", signatures[good].KeyId);
        Assert.Equal((SignatureStatus.UnknownValidity, (string?)null), (signatures[unknown].Status, signatures[unknown].Signer));
        Assert.StartsWith("SHA256:", signatures[unknown].KeyId);
        Assert.NotEqual(signatures[good].KeyId, signatures[unknown].KeyId);
        Assert.Equal(new CommitSignature(unsigned, SignatureStatus.None, null, null), signatures[unsigned]);
        Assert.Equal(SignatureStatus.Bad, signatures[tampered].Status);
    }

    [Fact]
    public async Task Ssh_revocation_expiry_and_a_missing_allowed_signers_file_change_the_status()
    {
        var (repository, key, _) = await SshRepositoryAsync();
        var publicKey = await File.ReadAllTextAsync(key);
        var expired = Path.Combine(_environment.Root, "allowed expired");
        var revoked = Path.Combine(_environment.Root, "revoked");
        await File.WriteAllTextAsync(expired, "test@darkraise.invalid valid-before=\"20200101\" " + publicKey);
        await File.WriteAllTextAsync(revoked, publicKey);
        var sha = await _environment.CommitFileAsync(repository, "a.txt", "a\n", "signed", "-S");
        var layout = await LayoutAsync(repository);

        async Task<SignatureStatus> StatusAsync() => (await GitSigning.ReadAsync(_environment.Runner, layout, [sha]))[sha].Status;

        Assert.Equal(SignatureStatus.Good, await StatusAsync());
        await _environment.GitAsync(repository, "config", "gpg.ssh.revocationFile", revoked);
        Assert.Equal(SignatureStatus.Bad, await StatusAsync());
        await _environment.GitAsync(repository, "config", "--unset", "gpg.ssh.revocationFile");
        await _environment.GitAsync(repository, "config", "gpg.ssh.allowedSignersFile", expired);
        Assert.Equal(SignatureStatus.UnknownValidity, await StatusAsync());
        await _environment.GitAsync(repository, "config", "--unset", "gpg.ssh.allowedSignersFile");
        Assert.Equal(SignatureStatus.None, await StatusAsync());
    }

    [Fact]
    public async Task Log_show_signature_does_not_leak_into_the_records()
    {
        var (repository, _, _) = await SshRepositoryAsync();
        await _environment.GitAsync(repository, "config", "log.showSignature", "true");
        var sha = await _environment.CommitFileAsync(repository, "a.txt", "a\n", "signed", "-S");

        var signatures = await GitSigning.ReadAsync(_environment.Runner, await LayoutAsync(repository), [sha]);

        Assert.Equal(SignatureStatus.Good, Assert.Single(signatures).Value.Status);
    }

    [Fact]
    public async Task Requests_are_checked_before_git_runs()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var first = await _environment.CommitFileAsync(repository, "a.txt", "a\n", "first");
        var layout = await LayoutAsync(repository);

        Assert.Empty(await GitSigning.ReadAsync(_environment.Runner, layout, []));
        await Assert.ThrowsAsync<ArgumentException>(() => GitSigning.ReadAsync(_environment.Runner, layout, ["--all"]));
        await Assert.ThrowsAsync<ArgumentException>(() => GitSigning.ReadAsync(_environment.Runner, layout, ["a b"]));
        await Assert.ThrowsAsync<ArgumentException>(() => GitSigning.ReadAsync(_environment.Runner, layout, ["HEAD"]));
        await Assert.ThrowsAsync<ArgumentException>(() => GitSigning.ReadAsync(_environment.Runner, layout, ["^HEAD"]));
        await Assert.ThrowsAsync<ArgumentException>(() => GitSigning.ReadAsync(_environment.Runner, layout, [first[..7]]));
        await Assert.ThrowsAsync<GitCommandException>(() =>
            GitSigning.ReadAsync(_environment.Runner, layout, ["0123456789012345678901234567890123456789"])
        );
    }

    [Theory]
    [InlineData(39)]
    [InlineData(41)]
    [InlineData(64)]
    public async Task An_id_that_is_not_the_repositorys_full_length_is_refused(int length)
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var layout = await LayoutAsync(repository);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            GitSigning.ReadAsync(_environment.Runner, layout, [new string('a', length)])
        );
    }

    [Fact]
    public async Task A_sha256_repository_takes_full_length_ids_only()
    {
        var repository = await _environment.InitRepositoryAsync("sha256", "--object-format=sha256");
        var sha = await _environment.CommitFileAsync(repository, "a.txt", "a\n", "first");
        var layout = await LayoutAsync(repository);
        Assert.Equal(64, sha.Length);

        var signatures = await GitSigning.ReadAsync(_environment.Runner, layout, [sha]);

        Assert.Equal(SignatureStatus.None, Assert.Single(signatures).Value.Status);
        await Assert.ThrowsAsync<ArgumentException>(() => GitSigning.ReadAsync(_environment.Runner, layout, [sha[..40]]));
    }

    [Fact]
    public void A_status_field_longer_than_one_letter_is_malformed_output()
    {
        Assert.Throws<FormatException>(() => GitSigning.Parse("abc\0GG\0\0\0"));
    }

    [Fact]
    public async Task A_null_id_is_refused_before_git_runs()
    {
        var layout = await LayoutAsync(await _environment.InitRepositoryAsync("repo"));

        await Assert.ThrowsAsync<ArgumentException>(() => GitSigning.ReadAsync(_environment.Runner, layout, [null!]));
    }

    public void Dispose() => _environment.Dispose();
}
