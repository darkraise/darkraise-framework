namespace Darkraise.Imaging.Metadata;

/// <summary>A GPS position in decimal degrees.</summary>
/// <param name="Latitude">The latitude; south is negative.</param>
/// <param name="Longitude">The longitude; west is negative.</param>
/// <param name="Altitude">The altitude in metres, negative below sea level, or null when the file records none.</param>
public readonly record struct GpsPosition(double Latitude, double Longitude, double? Altitude);
