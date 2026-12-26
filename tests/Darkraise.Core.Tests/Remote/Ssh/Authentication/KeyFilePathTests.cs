using System.Collections.Concurrent;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Tests.Remote.Ssh.Keys;
using static Darkraise.Tests.Remote.Ssh.Authentication.LoginWire;

namespace Darkraise.Tests.Remote.Ssh.Authentication;

// The current directory belongs to the whole process, so no other test runs while this one changes it.
[CollectionDefinition(nameof(KeyFilePathTests), DisableParallelization = true)]
[Collection(nameof(KeyFilePathTests))]
public sealed class KeyFilePathTests : IDisposable
{
    private const int Limit = 60_000;

    // The full path: a runner's temporary directory may be named by a short name, which GetFullPath writes out.
    private readonly string _folder = Path.GetFullPath(Directory.CreateTempSubdirectory("darkraise-key-path-").FullName);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    // A reconnecting connection logs in with the same method each time, whatever the application has done meanwhile.
    [Fact(Timeout = Limit)]
    public async Task A_relative_path_is_the_same_file_at_every_attempt()
    {
        string first = Write("first", OpenSshKeyFileTests.Aes256Ctr);
        string second = Write("second", OpenSshKeyFileTests.P256);
        var asked = new ConcurrentQueue<string>();
        string before = Environment.CurrentDirectory;
        try
        {
            Environment.CurrentDirectory = Path.GetDirectoryName(first)!;
            string expected = Path.GetFullPath("id");
            var method = new SshPublicKeyAuthentication(
                ["id"],
                (request, _) =>
                {
                    asked.Enqueue(request.Path);
                    return ValueTask.FromResult<RemoteSecret?>(RemoteSecret.FromText(OpenSshKeyFileTests.Passphrase));
                }
            );
            foreach (string file in new[] { first, second })
            {
                Environment.CurrentDirectory = Path.GetDirectoryName(file)!;
                await using var login = new ScriptedLogin();
                await login.RunAsync(
                    [method],
                    static message =>
                        message.Method != "publickey" ? [Failure("publickey")]
                        : message.IsFlagged ? [Success]
                        : [PublicKeyOk(message)]
                );

                Assert.Equal(["none", "query file ssh-ed25519", "sign file ssh-ed25519"], login.Heard);
            }

            Assert.Equal([expected, expected], asked);
        }
        finally
        {
            Environment.CurrentDirectory = before;
        }
    }

    private string Write(string folder, string content)
    {
        string path = Path.Combine(Directory.CreateDirectory(Path.Combine(_folder, folder)).FullName, "id");
        File.WriteAllText(path, content);
        return path;
    }
}
