using Xunit;

namespace Darkraise.Imaging.Tests;

// CA1711: "Collection" is xUnit's CollectionDefinition naming idiom (mirrors the
// [Collection("...")] key on consuming test classes); this marker type is intentionally empty.
#pragma warning disable CA1711
[CollectionDefinition("VerificationHooks")]
public sealed class VerificationHooksCollection { }
#pragma warning restore CA1711
