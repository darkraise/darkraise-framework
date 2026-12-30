using Darkraise.Documents.Office.Packaging;

namespace Darkraise.Documents.Office;

/// <summary>A picture's file, in a document or for a new one.</summary>
internal sealed class OfficeImage : IEquatable<OfficeImage>
{
    private readonly OfficePackage? _package;
    private readonly string _path = "";
    private readonly byte[] _data = [];

    private OfficeImage(byte[] data, string mediaType) => (_data, MediaType) = (data, mediaType);

    private OfficeImage(OfficePackage package, string path) =>
        (_package, _path, MediaType) = (package, path, package.TypeOf(path));

    private OfficeImage(string address) => (Address, MediaType) = (address, "application/octet-stream");

    internal string MediaType { get; }

    internal string? Address { get; }

    internal long Length => _package?.LengthOf(_path) ?? _data.Length;

    internal static OfficeImage From(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        ReadOnlySpan<byte> start = data;
        string type =
            start.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47]) ? "image/png"
            : start.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]) ? "image/jpeg"
            : start.StartsWith("GIF8"u8) ? "image/gif"
            : start.StartsWith("BM"u8) ? "image/bmp"
            : start.StartsWith("II*\0"u8) || start.StartsWith("MM\0*"u8) ? "image/tiff"
            : throw new ArgumentException("The data are no PNG, JPEG, GIF, BMP or TIFF file.", nameof(data));
        return new OfficeImage(data, type);
    }

    /// <summary>The picture a relationship leads to.</summary>
    internal static OfficeImage? From(OfficePackage package, Relationship? relationship) =>
        relationship is null ? null
        : relationship.IsExternal ? new OfficeImage(relationship.Target)
        : package.Has(relationship.Target) ? new OfficeImage(package, relationship.Target)
        : null;

    // The same file may be shown many times.
    public bool Equals(OfficeImage? other) =>
        other is not null && (_package, _path, Address) == (other._package, other._path, other.Address) && _data == other._data;

    public override bool Equals(object? obj) => Equals(obj as OfficeImage);

    public override int GetHashCode() => HashCode.Combine(_package, _path, Address, _data);

    internal byte[] Read() => _package?.ReadBytes(_path) ?? _data;
}
