namespace Darkraise.Web.Networking;

/// <summary>What answered one step of a request, before anybody has looked whether it is a redirect.</summary>
internal sealed class StepAnswer(Stream content, IDisposable owner) : IDisposable
{
    public required int Status { get; init; }

    public string StatusText { get; init; } = "";

    /// <summary>Gets the headers without <c>Set-Cookie</c>.</summary>
    public IReadOnlyList<NetworkHeader> Headers { get; init; } = [];

    /// <summary>Gets the values of <c>Set-Cookie</c>, in the order in which they were sent.</summary>
    public IReadOnlyList<string> Cookies { get; init; } = [];

    /// <summary>Gets the size of <see cref="Content"/>, or null when it is not known.</summary>
    public long? Length { get; init; }

    public bool IsLocalNetwork { get; init; }

    public bool MayBeLocal { get; set; }

    /// <summary>Gets or sets the place among the open requests, which is free again when the answer is disposed.</summary>
    public IDisposable? Place { get; set; }

    /// <summary>Gets the decompressed body.</summary>
    public Stream Content => content;

    public IEnumerable<string> Values(string name) =>
        Headers.Where(header => header.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Select(header => header.Value);

    public void Dispose()
    {
        content.Dispose();
        owner.Dispose();
        Place?.Dispose();
    }
}
