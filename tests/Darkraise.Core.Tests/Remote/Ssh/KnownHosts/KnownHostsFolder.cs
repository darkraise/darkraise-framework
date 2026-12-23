using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.KnownHosts;

namespace Darkraise.Tests.Remote.Ssh.KnownHosts;

// A directory of one test's own with a known_hosts file in it, which does not exist until it is written. What is written and
// read has one character for each byte.
internal sealed class KnownHostsFolder : IDisposable
{
    // The full path: a runner's temporary directory may be named by a short name, which GetFullPath writes out.
    private readonly string _path = Path.GetFullPath(Directory.CreateTempSubdirectory("darkraise-known-hosts-").FullName);

    public string FilePath => PathOf("known_hosts");

    public string[] Names =>
        [.. Directory.EnumerateFileSystemEntries(_path).Select(entry => Path.GetFileName(entry)).Order(StringComparer.Ordinal)];

    public string PathOf(string name) => Path.Combine(_path, name);

    public KnownHostsFile Write(string content, RemoteLimits? limits = null)
    {
        File.WriteAllBytes(FilePath, Encoding.Latin1.GetBytes(content));
        return new KnownHostsFile(FilePath, limits);
    }

    public string Read() => Encoding.Latin1.GetString(File.ReadAllBytes(FilePath));

    public void Dispose() => Directory.Delete(_path, recursive: true);
}
