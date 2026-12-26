using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Tests.Remote.Guards.Fixtures.Surface.Cryptography;

// A namespace that holds no public type: a public one is reported whether or not it carries a mark.
[Experimental("FIXTURE001")]
public sealed class PublicMarked;

public sealed class PublicUnmarked;

internal sealed class Kernel;
