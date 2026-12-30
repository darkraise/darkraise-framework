namespace Darkraise.Browser.Model;

/// <summary>The profile in a folder of the disk, which the first write creates.</summary>
public sealed class ProfileFolder : IProfileFolder
{
    /// <summary>Creates it for a folder, which need not be there.</summary>
    /// <param name="path">The folder's full path.</param>
    public ProfileFolder(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        Path = path;
    }

    /// <summary>Gets the folder's path.</summary>
    public string Path { get; }

    /// <inheritdoc/>
    public byte[]? Read(string name) => throw new NotImplementedException();

    /// <inheritdoc/>
    public void Write(string name, ReadOnlyMemory<byte> content) => throw new NotImplementedException();

    /// <inheritdoc/>
    public void SetAside(string name) => throw new NotImplementedException();

    /// <inheritdoc/>
    public void Delete(string name) => throw new NotImplementedException();
}
