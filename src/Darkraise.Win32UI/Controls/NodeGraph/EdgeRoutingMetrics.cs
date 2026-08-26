namespace Darkraise.Win32UI.Controls;

/// <summary>
/// What the obstacle-avoiding router did on its last build: <see cref="Routed"/> eligible edges,
/// of which <see cref="Searched"/> needed the corridor search because the plain path ran under a
/// card and <see cref="Occluded"/> had no route at all and kept the plain path;
/// <see cref="Crossings"/> between the routed polylines, <see cref="Bends"/> over all of them,
/// and the build time.
/// </summary>
public sealed record EdgeRoutingMetrics(int Routed, int Searched, int Occluded, int Crossings, int Bends, long ElapsedMs);
