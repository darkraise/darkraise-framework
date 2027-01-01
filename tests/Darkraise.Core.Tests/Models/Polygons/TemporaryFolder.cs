using System.Text;

namespace Darkraise.Tests.Models.Polygons;

/// <summary>A folder for the files of one test, gone with it.</summary>
internal sealed class TemporaryFolder : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("polygon-work-");

    public string Path(string name) => System.IO.Path.Combine(_folder.FullName, name);

    public void Write(string name, byte[] bytes) => File.WriteAllBytes(Path(name), bytes);

    public void Write(string name, string text) => Write(name, Encoding.UTF8.GetBytes(text));

    public void Dispose() => _folder.Delete(recursive: true);
}
