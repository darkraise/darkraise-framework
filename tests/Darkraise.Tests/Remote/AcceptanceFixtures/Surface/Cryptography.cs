using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Tests.Remote.Acceptance.Surface.Cryptography;

[Experimental("DRREMOTE001")]
public sealed class PublicMarked;

public sealed class PublicUnmarked;

internal sealed class InternalUnmarked;

[Experimental("DRREMOTE001")]
internal sealed class InternalMarked;
