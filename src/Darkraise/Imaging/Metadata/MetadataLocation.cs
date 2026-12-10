namespace Darkraise.Imaging.Metadata;

/// <summary>The location an image shows, as the IPTC fields and their XMP equivalents name it.</summary>
/// <param name="Sublocation">The place within the city (IPTC 2:92, <c>Iptc4xmpCore:Location</c>).</param>
/// <param name="City">The city (IPTC 2:90, <c>photoshop:City</c>).</param>
/// <param name="State">The province or state (IPTC 2:95, <c>photoshop:State</c>).</param>
/// <param name="Country">The country name (IPTC 2:101, <c>photoshop:Country</c>).</param>
public sealed record MetadataLocation(string? Sublocation, string? City, string? State, string? Country);
