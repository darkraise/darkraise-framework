using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Tests.Remote.Acceptance.Surface.Cryptography;

[Experimental("FIXTURE001")]
public sealed class PublicMarked;

public sealed class PublicUnmarked;

internal sealed class InternalUnmarked;

[Experimental("FIXTURE001")]
internal sealed class InternalMarked;
